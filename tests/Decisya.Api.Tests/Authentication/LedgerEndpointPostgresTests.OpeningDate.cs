using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #393, G5 (the same class as the #341 tests, so it shares their real host, database and helpers): G1 Stories 1, 2, 3
/// and 7 and NFR-90 to NFR-92 over the real <c>Decisya.Api</c> host (Production environment, real JWT validation, real
/// tenancy, entitlement and owner gates, the real endpoints, handlers and audit writer) and a real, fully migrated Postgres
/// database, with a fixed NodaTime clock (2026-12-07 12:00 UTC) injected as <c>IClock</c>. The configured limit, the start-up
/// validation of the setting (fails closed, never quotes the value), the refusal body, the warning member, the correction, the
/// deletion with its 204 and audit record, the owner-only rule with a 403 before any query, the generic 404 for another
/// tenant's id, two-tenant isolation, the D9 rule for a restated date, the races (ordered and unordered, one round) and the
/// extreme stored dates (S393-03) and <c>{}</c> bodies (S393-04). "Has transactions" cannot be reached over HTTP before EP-04
/// (G1 A6): the seam <c>IAccountActivity</c> is internal to the Ledger, so its 409 is proved at the handler level in
/// <c>Decisya.Modules.Ledger.Tests</c>. The antiforgery refusal lives at the BFF. Test names follow the Gherkin scenario titles.
/// </summary>
public sealed partial class LedgerEndpointPostgresTests
{
    private const string LimitKey = "Ledger:OpeningDateMaxDaysAhead";
    private const string DateCanary = "2027-03-17";
    private static readonly Instant ServerNow = Instant.FromUtc(2026, 12, 7, 12, 0);
    private static readonly LocalDate ServerToday = new(2026, 12, 7);

    private static string Iso(LocalDate date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Ahead(int days) => Iso(ServerToday.PlusDays(days));

    private static string OpeningCreate(string name, string currency, long minor, string date) =>
        $$"""{"name":"{{name}}","currency":"{{currency}}","openingBalance":{"amountMinor":{{minor}},"currency":"{{currency}}"},"openingDate":"{{date}}"}""";

    private static string Correction(long minor, string currency, string date) =>
        $$"""{"openingBalance":{"amountMinor":{{minor}},"currency":"{{currency}}"},"openingDate":"{{date}}"}""";

    private const string ClearCorrection = """{"openingBalance":null,"openingDate":null}""";

    private static int? DaysAheadOf(JsonElement account)
    {
        var member = account.GetProperty("openingDateDaysAhead");
        return member.ValueKind == JsonValueKind.Null ? null : member.GetInt32();
    }

    private Task<Stack> StartAtAsync(
        FixedClock clock,
        IEnumerable<KeyValuePair<string, string?>>? configuration = null,
        Action<IServiceCollection>? services = null,
        Action<ILoggingBuilder>? logging = null) =>
        StartAsync(
            logging,
            s =>
            {
                s.RemoveAll<IClock>();
                s.AddSingleton<IClock>(clock);
                services?.Invoke(s);
            },
            configuration);

    private static async Task AssertTooFarAsync(HttpResponseMessage response, int maxDaysAhead)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("code").GetString().Should().Be("ledger.opening_date_too_far_ahead");
        body.RootElement.GetProperty("maxDaysAhead").GetInt32().Should().Be(maxDaysAhead);
        body.RootElement.GetProperty("detail").GetString().Should().Be($"The opening date can be at most {maxDaysAhead} days in the future.");
        body.RootElement.EnumerateObject().Select(p => p.Name)
            .Should().BeSubsetOf(["type", "title", "status", "traceId", "code", "detail", "maxDaysAhead"]);
    }

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        using var body = await JsonAsync(response);
        body.RootElement.GetProperty("code").GetString().Should().Be(code);
        body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"]);
    }

    // ---- Story 1: a future opening date within the limit, with a warning (NFR-90) ----

    [Theory]
    [InlineData("2026-12-08", 1)]
    [InlineData("2027-01-06", 30)]
    [InlineData("2027-06-05", 180)]
    public async Task A_future_opening_date_inside_the_limit_is_accepted_with_a_day_count(string date, int days)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.SeedMemberAsync(space);

        using var response = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Everyday", "EUR", 125000, date));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        DaysAheadOf(body.RootElement).Should().Be(days);
        var id = body.RootElement.GetProperty("id").GetGuid();

        using var read = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{id}", space.Member, space.Tenant);
        using var readBody = await JsonAsync(read);
        DaysAheadOf(readBody.RootElement).Should().Be(days, "a read states it too, for a member as well");
    }

    [Theory]
    [InlineData("2026-12-07")]
    [InlineData("2026-12-01")]
    [InlineData("2020-01-31")]
    public async Task A_date_of_today_or_earlier_carries_no_warning(string date)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();

        using var response = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Everyday", "EUR", 125000, date));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        body.RootElement.TryGetProperty("openingDateDaysAhead", out var member).Should().BeTrue("the member is always present");
        member.ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task An_account_with_no_opening_date_carries_a_null_day_count_in_the_list()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await CreateAsync(stack, space, "Savings");

        using var list = await stack.SendAsync(HttpMethod.Get, Accounts, space.Owner, space.Tenant);

        using var body = await JsonAsync(list);
        DaysAheadOf(body.RootElement.GetProperty("accounts").EnumerateArray().Single()).Should().BeNull();
    }

    [Theory]
    [InlineData("2027-06-06")]
    [InlineData("2027-12-07")]
    [InlineData("2037-01-01")]
    public async Task A_date_beyond_the_limit_is_refused_and_nothing_is_stored(string date)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.ProvisionAsync(space);

        using var response = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Everyday", "EUR", 125000, date));

        await AssertTooFarAsync(response, 180);
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(0);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(0);
    }

    [Fact]
    public async Task The_server_decides_today()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var clientDate = new Dictionary<string, string>
        {
            ["Date"] = "Sun, 20 Dec 2026 12:00:00 GMT",
            ["X-Client-Date"] = "2026-12-20",
            ["X-Today"] = "2026-12-20",
        };

        // The client says it is 2026-12-20; the server's date is 2026-12-07, so 2026-12-19 is 12 days ahead.
        using var response = await stack.SendAsync(
            HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Everyday", "EUR", 125000, "2026-12-19"), headers: clientDate);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        DaysAheadOf(body.RootElement).Should().Be(12);

        // A request field that tries to set today is a body the schema refuses, and nothing is stored from it.
        using var field = await stack.SendAsync(
            HttpMethod.Post, Accounts, space.Owner, space.Tenant,
            """{"name":"Other","currency":"EUR","today":"2026-12-20","openingBalance":{"amountMinor":1,"currency":"EUR"},"openingDate":"2026-12-19"}""");
        await AssertProblemCodeAsync(field, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(1);
    }

    [Fact]
    public async Task The_boundary_follows_the_servers_date_at_midnight()
    {
        var clock = new FixedClock(Instant.FromUtc(2026, 12, 7, 23, 59, 59));
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();

        using (var accepted = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Edge", "EUR", 100, "2027-06-05")))
        {
            accepted.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        using (var refused = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Beyond", "EUR", 100, "2027-06-06")))
        {
            await AssertTooFarAsync(refused, 180);
        }

        clock.Now = Instant.FromUtc(2026, 12, 8, 0, 0, 0);

        using var later = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Beyond", "EUR", 100, "2027-06-06"));
        later.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(later);
        DaysAheadOf(body.RootElement).Should().Be(180);
    }

    [Fact]
    public async Task A_date_with_no_opening_balance_is_still_refused_as_in_341()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.ProvisionAsync(space);

        using var response = await stack.SendAsync(
            HttpMethod.Post, Accounts, space.Owner, space.Tenant, """{"name":"Everyday","currency":"EUR","openingDate":"2027-01-06"}""");

        await AssertProblemCodeAsync(response, HttpStatusCode.BadRequest, "ledger.opening_pair_invalid");
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(0);
    }

    [Fact]
    public async Task The_limit_is_a_setting_of_the_server_with_a_default_of_180_days()
    {
        // The default is the 180 of the theory above. Here the host sets 30, and nothing in the request changes it.
        await using var stack = await StartAtAsync(new FixedClock(ServerNow), configuration: [new(LimitKey, "30")]);
        var space = Space.New();
        await stack.ProvisionAsync(space);
        var tricks = new Dictionary<string, string>
        {
            ["X-Ledger-Opening-Date-Max-Days-Ahead"] = "400",
            ["X-Opening-Date-Max-Days-Ahead"] = "400",
            ["Ledger__OpeningDateMaxDaysAhead"] = "400",
        };

        using (var accepted = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Edge", "EUR", 100, Ahead(30))))
        {
            accepted.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        using (var refused = await stack.SendAsync(
            HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Beyond", "EUR", 100, Ahead(31)), headers: tricks))
        {
            await AssertTooFarAsync(refused, 30);
        }

        using (var field = await stack.SendAsync(
            HttpMethod.Post, Accounts, space.Owner, space.Tenant,
            $$"""{"name":"Beyond","currency":"EUR","maxDaysAhead":400,"openingBalance":{"amountMinor":1,"currency":"EUR"},"openingDate":"{{Ahead(31)}}"}"""))
        {
            await AssertProblemCodeAsync(field, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        // A Pro trial and an admin override change nothing either.
        using (var trial = await stack.AdminAsync(HttpMethod.Post, $"/api/admin/tenants/{space.Tenant}/trial"))
        {
            trial.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using var afterTrial = await stack.SendAsync(
            HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Beyond", "EUR", 100, Ahead(31)));
        await AssertTooFarAsync(afterTrial, 30);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("366")]
    [InlineData("0180")]
    public async Task A_valid_setting_at_the_bounds_starts_the_server_and_the_boundary_follows_it(string setting)
    {
        var days = int.Parse(setting, CultureInfo.InvariantCulture);
        await using var stack = await StartAtAsync(new FixedClock(ServerNow), configuration: [new(LimitKey, setting)]);
        var space = Space.New();
        await stack.ProvisionAsync(space);

        using (var accepted = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Edge", "EUR", 100, Ahead(days))))
        {
            accepted.StatusCode.Should().Be(HttpStatusCode.Created);
            using var body = await JsonAsync(accepted);
            DaysAheadOf(body.RootElement).Should().Be(days);
        }

        using var refused = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, OpeningCreate("Beyond", "EUR", 100, Ahead(days + 1)));
        await AssertTooFarAsync(refused, days);
    }

    public static TheoryData<string> BadSettings => new()
    {
        string.Empty,
        "   ",
        "abc",
        "12.5",
        "+30",
        "-5",
        "0",
        "367",
        "100000",
        "99999999999",
        " 30",
        "30 ",
        "1e2",
        "0x1E",
        "1,0",
        "３０",
    };

    [Theory]
    [MemberData(nameof(BadSettings))]
    public async Task A_bad_setting_stops_the_server_from_starting(string value)
    {
        await using var factory = ApiTestFactory.Create(
            _issuer, environmentName: "Production", extraConfiguration: [new(LimitKey, value)]);

        var act = () =>
        {
            using var client = factory.CreateClient();
        };

        var failure = act.Should().Throw<Exception>("the host refuses to start, never falls back to a default or to no limit").Which;
        FlattenMessages(failure).Should().Contain(LimitKey, "the message names the setting");
        if (value.Trim().Length >= 3)
        {
            FlattenMessages(failure).Should().NotContain(value, "the message never quotes the value");
        }
    }

    [Fact]
    public async Task A_bad_settings_value_is_quoted_in_no_exception_and_no_log_record()
    {
        const string distinctive = "98765x";
        var logs = new ScopeAwareLogCapture();
        await using var factory = ApiTestFactory.Create(
            _issuer,
            environmentName: "Production",
            extraConfiguration: [new(LimitKey, distinctive)],
            configureLogging: logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddFilter<ScopeAwareLogCapture>(null, LogLevel.Trace);
                logging.AddProvider(logs);
            });

        var act = () =>
        {
            using var client = factory.CreateClient();
        };

        var failure = act.Should().Throw<Exception>().Which;
        var text = FlattenMessages(failure);
        text.Should().Contain(LimitKey);
        text.Should().NotContain(distinctive);
        failure.ToString().Should().NotContain(distinctive, "not even the stack trace or an inner exception quotes it");
        logs.Records.Should().NotContain(r => r.Contains(distinctive), "no log record quotes the value");
    }

    private static string FlattenMessages(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
            if (current is AggregateException aggregate)
            {
                messages.AddRange(aggregate.InnerExceptions.Select(e => e.Message));
            }
        }

        return string.Join(" | ", messages);
    }

    [Fact]
    public async Task A_stored_date_beyond_the_limit_is_never_rechecked_by_a_rename_or_a_read()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Old", OpeningCreate("Old", "EUR", 125000, "2026-12-01"));
        await stack.QueryAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'");
        var expected = Period.Between(ServerToday, new LocalDate(2028, 1, 1), PeriodUnits.Days).Days;

        using (var renamed = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{id}/name", space.Owner, space.Tenant, """{"name":"Renamed"}"""))
        {
            renamed.StatusCode.Should().Be(HttpStatusCode.OK);
            using var body = await JsonAsync(renamed);
            body.RootElement.GetProperty("openingDate").GetString().Should().Be("2028-01-01");
            DaysAheadOf(body.RootElement).Should().Be(expected, "nothing caps the real count");
        }

        using var read = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{id}", space.Owner, space.Tenant);
        read.StatusCode.Should().Be(HttpStatusCode.OK);
        using var list = await stack.SendAsync(HttpMethod.Get, Accounts, space.Owner, space.Tenant);
        list.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_stored_date_of_9999_12_31_gives_a_real_day_count_and_no_5xx_on_a_list_a_read_and_a_rename()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.SeedMemberAsync(space);
        var id = await CreateAsync(stack, space, "Far", OpeningCreate("Far", "EUR", 125000, "2026-12-01"));
        await stack.QueryAsync("UPDATE ledger.accounts SET opening_date = DATE '9999-12-31'");
        var expected = Period.Between(ServerToday, new LocalDate(9999, 12, 31), PeriodUnits.Days).Days;

        foreach (var caller in new[] { space.Owner, space.Member })
        {
            using var list = await stack.SendAsync(HttpMethod.Get, Accounts, caller, space.Tenant);
            list.StatusCode.Should().Be(HttpStatusCode.OK);
            using var listBody = await JsonAsync(list);
            DaysAheadOf(listBody.RootElement.GetProperty("accounts").EnumerateArray().Single()).Should().Be(expected);

            using var read = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{id}", caller, space.Tenant);
            read.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using var renamed = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{id}/name", space.Owner, space.Tenant, """{"name":"Still far"}""");
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- G2 D9 (Q2 A): a restated date on the currency change and on the correction ----

    [Fact]
    public async Task A_currency_change_that_restates_a_date_beyond_the_limit_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/currency", space.Owner, space.Tenant,
            """{"currency":"JPY","openingBalance":{"amountMinor":5000,"currency":"JPY"},"openingDate":"2027-06-06"}""");

        await AssertTooFarAsync(response, 180);
        (await stack.ScalarAsync("SELECT currency || '/' || opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts"))
            .Should().Be("EUR/125000/2026-12-01");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Fact]
    public async Task A_currency_change_that_restates_the_unchanged_stored_date_is_accepted_even_beyond_the_limit()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        await stack.QueryAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'");
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/currency", space.Owner, space.Tenant,
            """{"currency":"JPY","openingBalance":{"amountMinor":5000,"currency":"JPY"},"openingDate":"2028-01-01"}""");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await stack.ScalarAsync("SELECT currency || '/' || opening_date::text FROM ledger.accounts")).Should().Be("JPY/2028-01-01");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore + 1);
    }

    [Fact]
    public async Task A_currency_change_that_restates_a_different_date_inside_the_limit_is_accepted()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/currency", space.Owner, space.Tenant,
            """{"currency":"JPY","openingBalance":{"amountMinor":5000,"currency":"JPY"},"openingDate":"2027-01-06"}""");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        DaysAheadOf(body.RootElement).Should().Be(30);
    }

    [Fact]
    public async Task A_correction_that_restates_the_unchanged_stored_date_beyond_the_limit_is_accepted()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        await stack.QueryAsync("UPDATE ledger.accounts SET opening_date = DATE '2028-01-01'");

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(98000, "EUR", "2028-01-01"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await stack.ScalarAsync("SELECT opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts")).Should().Be("98000/2028-01-01");
    }

    // ---- Story 2: correct the opening balance and date ----

    [Fact]
    public async Task The_owner_corrects_the_opening_balance_and_date()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(98000, "EUR", "2026-11-15"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var body = await JsonAsync(response);
        var root = body.RootElement;
        root.GetProperty("openingBalance").GetProperty("amountMinor").GetInt64().Should().Be(98000);
        root.GetProperty("openingBalance").GetProperty("currency").GetString().Should().Be("EUR");
        root.GetProperty("openingDate").GetString().Should().Be("2026-11-15");
        root.GetProperty("balance").GetProperty("amountMinor").GetInt64().Should().Be(98000);
        root.GetProperty("name").GetString().Should().Be("Everyday");
        root.GetProperty("currency").GetString().Should().Be("EUR");
        (await stack.ScalarAsync("SELECT opening_balance_minor::text || '/' || currency || '/' || opening_date::text FROM ledger.accounts"))
            .Should().Be("98000/EUR/2026-11-15");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore + 1, "exactly one audit record");
        (await stack.ScalarAsync("SELECT action FROM audit.audit_records ORDER BY id DESC LIMIT 1")).Should().Be("ledger.account.opening_balance_correct");
    }

    [Fact]
    public async Task The_corrected_date_follows_the_future_date_rule()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));

        using (var inside = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(125000, "EUR", "2027-01-06")))
        {
            inside.StatusCode.Should().Be(HttpStatusCode.OK);
            using var body = await JsonAsync(inside);
            DaysAheadOf(body.RootElement).Should().Be(30);
        }

        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var beyond = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(125000, "EUR", "2027-06-06"));

        await AssertTooFarAsync(beyond, 180);
        (await stack.ScalarAsync("SELECT opening_date::text FROM ledger.accounts")).Should().Be("2027-01-06");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Fact]
    public async Task A_negative_opening_balance_is_allowed_in_a_correction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(-4550, "EUR", "2026-12-01"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await stack.ScalarAsync("SELECT opening_balance_minor::text FROM ledger.accounts")).Should().Be("-4550");
    }

    [Fact]
    public async Task Both_or_neither_in_a_correction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        foreach (var onlyOne in new[]
        {
            """{"openingBalance":{"amountMinor":98000,"currency":"EUR"},"openingDate":null}""",
            """{"openingBalance":null,"openingDate":"2026-11-15"}""",
        })
        {
            using var refused = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, onlyOne);
            await AssertProblemCodeAsync(refused, HttpStatusCode.BadRequest, "ledger.opening_pair_invalid");
        }

        (await stack.ScalarAsync("SELECT opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts")).Should().Be("125000/2026-12-01");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);

        using var cleared = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, ClearCorrection);

        cleared.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(cleared);
        body.RootElement.GetProperty("openingBalance").GetProperty("amountMinor").GetInt64().Should().Be(0);
        body.RootElement.GetProperty("openingDate").ValueKind.Should().Be(JsonValueKind.Null);
        DaysAheadOf(body.RootElement).Should().BeNull();
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore + 1);
    }

    public static TheoryData<string, string> InvalidCorrections => new()
    {
        { """{"openingBalance":{"amountMinor":9007199254740992,"currency":"EUR"},"openingDate":"2026-12-01"}""", "ledger.amount_invalid" },
        { """{"openingBalance":{"amountMinor":-9007199254740992,"currency":"EUR"},"openingDate":"2026-12-01"}""", "ledger.amount_invalid" },
        { """{"openingBalance":{"amountMinor":12.5,"currency":"EUR"},"openingDate":"2026-12-01"}""", "ledger.body_invalid" },
        { """{"openingBalance":{"amountMinor":"1","currency":"EUR"},"openingDate":"2026-12-01"}""", "ledger.body_invalid" },
        { """{"openingBalance":{"amountMinor":1,"currency":"JPY"},"openingDate":"2026-12-01"}""", "ledger.currency_mismatch" },
        { """{"openingBalance":{"amountMinor":1,"currency":"eur"},"openingDate":"2026-12-01"}""", "ledger.currency_invalid" },
        { """{"openingBalance":{"amountMinor":1,"currency":"EUR"},"openingDate":"2026-02-30"}""", "ledger.opening_date_invalid" },
        { """{"openingBalance":{"amountMinor":1,"currency":"EUR"},"openingDate":"26-12-01"}""", "ledger.opening_date_invalid" },
        { """{"openingBalance":{"amountMinor":1,"currency":"EUR"},"openingDate":"2026-12-01","iban":"DE89370400440532013000"}""", "ledger.body_invalid" },
        { """{"openingBalance":{"amountMinor":1,"currency":"EUR"},"openingDate":"2026-12-01","OpeningDate":"2026-12-02"}""", "ledger.body_invalid" },
        { """not json""", "ledger.body_invalid" },
    };

    [Theory]
    [MemberData(nameof(InvalidCorrections))]
    public async Task Invalid_input_to_a_correction_is_refused_with_a_generic_validation_error_and_the_account_is_unchanged(string request, string expectedCode)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var response = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("code").GetString().Should().Be(expectedCode);
        body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"]);
        text.Should().NotContain("DE89370400440532013000", "a refused value is never echoed");
        (await stack.ScalarAsync("SELECT opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts")).Should().Be("125000/2026-12-01");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"openingBalance":{"amountMinor":98000,"currency":"EUR"}}""")]
    [InlineData("""{"openingDate":"2026-11-15"}""")]
    [InlineData("""{"openingBalance":null}""")]
    [InlineData("""{"openingDate":null}""")]
    public async Task A_correction_body_with_a_member_missing_is_refused_and_never_clears_the_balance(string request)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var response = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, request);

        await AssertProblemCodeAsync(response, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await stack.ScalarAsync("SELECT opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts")).Should().Be("125000/2026-12-01");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Fact]
    public async Task A_correction_that_changes_nothing_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(125000, "EUR", "2026-12-01"));

        await AssertProblemCodeAsync(response, HttpStatusCode.BadRequest, "ledger.opening_balance_unchanged");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Fact]
    public async Task A_member_cannot_correct_and_the_refusal_runs_before_any_ledger_query()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow), services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        await stack.SeedMemberAsync(space);
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");
        commands.Texts.Should().NotBeEmpty("the capture is not vacuous: it saw the owner's own create");
        commands.Clear();

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Member, space.Tenant, Correction(98000, "EUR", "2026-11-15"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        commands.Texts.Should().BeEmpty("the owner policy refuses before the handler or any ledger query runs");
        (await stack.ScalarAsync("SELECT opening_balance_minor::text FROM ledger.accounts")).Should().Be("125000");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Theory]
    [InlineData("application/json; charset=utf-16")]
    [InlineData("application/json; charset=iso-8859-1")]
    [InlineData("text/plain")]
    public async Task A_correction_with_a_wrong_content_type_or_charset_is_refused_and_nothing_is_stored(string contentType)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));

        using var response = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(98000, "EUR", "2026-11-15"), contentType);

        await AssertProblemCodeAsync(response, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await stack.ScalarAsync("SELECT opening_balance_minor::text FROM ledger.accounts")).Should().Be("125000");
    }

    // ---- Story 3: delete an account that holds no transaction (NFR-91) ----

    [Fact]
    public async Task The_owner_deletes_an_account_with_no_transaction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.SeedMemberAsync(space);
        var doomed = await CreateAsync(stack, space, "Travel");
        var kept = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var response = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{doomed}", space.Owner, space.Tenant);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().BeEmpty("a 204 has no body");

        using (var read = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{doomed}", space.Owner, space.Tenant))
        {
            read.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using var list = await stack.SendAsync(HttpMethod.Get, Accounts, space.Member, space.Tenant);
        using var body = await JsonAsync(list);
        body.RootElement.GetProperty("accounts").EnumerateArray().Select(a => a.GetProperty("id").GetGuid().ToString("D")).Should().Equal(kept);
        body.RootElement.GetProperty("usage").GetProperty("used").GetInt32().Should().Be(1);
        body.RootElement.GetProperty("usage").GetProperty("limit").GetInt32().Should().Be(2);

        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore + 1, "exactly one audit record");
        (await stack.ScalarAsync("SELECT action FROM audit.audit_records ORDER BY id DESC LIMIT 1")).Should().Be("ledger.account.delete");
        (await stack.CountAsync($"SELECT count(*) FROM audit.audit_records WHERE subject_id = '{doomed}' AND tenant_id = '{space.Tenant}' AND action = 'ledger.account.delete'"))
            .Should().Be(1);
    }

    [Fact]
    public async Task The_freed_place_can_be_used_at_once()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var first = await CreateAsync(stack, space, "One");
        await CreateAsync(stack, space, "Two");
        using (var third = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, EuroBody))
        {
            await AssertLimitRefusalAsync(third);
        }

        using (var deleted = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{first}", space.Owner, space.Tenant))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using var created = await stack.SendAsync(HttpMethod.Post, Accounts, space.Owner, space.Tenant, EuroBody);

        created.StatusCode.Should().Be(HttpStatusCode.Created);
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(2);
    }

    [Fact]
    public async Task A_deletion_is_not_repeatable()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Once");
        using (var first = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{id}", space.Owner, space.Tenant))
        {
            first.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var auditAfterFirst = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        using var again = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{id}", space.Owner, space.Tenant);

        again.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditAfterFirst, "no second audit record");
    }

    [Fact]
    public async Task A_member_cannot_delete_and_the_refusal_runs_before_any_ledger_query()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow), services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday");
        await stack.SeedMemberAsync(space);
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");
        commands.Texts.Should().NotBeEmpty("the capture is not vacuous: it saw the owner's own create");
        commands.Clear();

        using var response = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{id}", space.Member, space.Tenant);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        commands.Texts.Should().BeEmpty("the owner policy refuses before the handler or any ledger query runs");
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(1);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Fact]
    public async Task A_caller_with_no_tenant_or_no_membership_cannot_correct_or_delete()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));

        foreach (var (method, path, body) in new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Put, $"{Accounts}/{id}/opening-balance", Correction(98000, "EUR", "2026-11-15")),
            (HttpMethod.Delete, $"{Accounts}/{id}", null),
        })
        {
            using var noTenant = await stack.SendAsync(method, path, Canaries.Unique("nobody"), null, body);
            noTenant.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);

            using var stranger = await stack.SendAsync(method, path, Canaries.Unique("stranger"), space.Tenant, body);
            stranger.StatusCode.Should().Be(HttpStatusCode.Forbidden);

            using var anonymousRequest = new HttpRequestMessage(method, path);
            using var anonymous = await stack.Client.SendAsync(anonymousRequest, TestContext.Current.CancellationToken);
            anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        (await stack.ScalarAsync("SELECT opening_balance_minor::text FROM ledger.accounts")).Should().Be("125000");
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(1);
    }

    // ---- Story 7: isolation, BOLA, the generic 404 (NFR-80, NFR-91, M393-01 (b)) ----

    [Fact]
    public async Task Another_spaces_account_cannot_be_corrected_or_deleted_and_the_answer_is_the_generic_404_for_a_missing_id()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var idOfA = await CreateAsync(stack, spaceA, "A's account", OpeningCreate("A's account", "EUR", 125000, "2026-12-01"));
        await stack.ProvisionAsync(spaceB);
        var missing = Guid.CreateVersion7().ToString("D");
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        // Each body would be a different refusal on A's own account (a mismatch, a date too far ahead, an unchanged pair), and a
        // foreign or a missing id must answer identically for all of them: the business refusals come after the tenant-filtered load.
        var bodies = new[]
        {
            Correction(1, "JPY", "2026-12-01"),
            Correction(1, "EUR", "2037-01-01"),
            Correction(125000, "EUR", "2026-12-01"),
            Correction(98000, "EUR", "2026-11-15"),
            ClearCorrection,
        };
        foreach (var body in bodies)
        {
            using var foreign = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{idOfA}/opening-balance", spaceB.Owner, spaceB.Tenant, body);
            using var absent = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{missing}/opening-balance", spaceB.Owner, spaceB.Tenant, body);

            foreign.StatusCode.Should().Be(HttpStatusCode.NotFound, body);
            absent.StatusCode.Should().Be(HttpStatusCode.NotFound, body);
            (await ShapeAsync(foreign)).Should().Be(await ShapeAsync(absent), "the two answers carry the same members and values");
        }

        using (var foreignDelete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{idOfA}", spaceB.Owner, spaceB.Tenant))
        using (var absentDelete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{missing}", spaceB.Owner, spaceB.Tenant))
        {
            foreignDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
            absentDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await ShapeAsync(foreignDelete)).Should().Be(await ShapeAsync(absentDelete));
        }

        // A malformed id is the same generic 404 on both routes.
        using (var malformedCorrection = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/not-an-id/opening-balance", spaceB.Owner, spaceB.Tenant, ClearCorrection))
        using (var malformedDelete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/not-an-id", spaceB.Owner, spaceB.Tenant))
        {
            malformedCorrection.StatusCode.Should().Be(HttpStatusCode.NotFound);
            malformedDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await stack.ScalarAsync("SELECT opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts")).Should().Be("125000/2026-12-01");
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(1);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore, "no audit record for any of the refusals");
    }

    [Fact]
    public async Task A_deletion_in_one_space_leaves_another_spaces_count_and_lock_row_alone()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var a1 = await CreateAsync(stack, spaceA, "A one");
        await CreateAsync(stack, spaceA, "A two");
        await CreateAsync(stack, spaceB, "B one");
        await CreateAsync(stack, spaceB, "B two");
        var lockB = await stack.ScalarAsync($"SELECT lock_version::text FROM ledger.account_books WHERE tenant_id = '{spaceB.Tenant}'");
        var lockA = long.Parse(
            await stack.ScalarAsync($"SELECT lock_version::text FROM ledger.account_books WHERE tenant_id = '{spaceA.Tenant}'"), CultureInfo.InvariantCulture);

        using (var deleted = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{a1}", spaceA.Owner, spaceA.Tenant))
        {
            deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        foreach (var (space, used) in new[] { (spaceA, 1), (spaceB, 2) })
        {
            using var list = await stack.SendAsync(HttpMethod.Get, Accounts, space.Owner, space.Tenant);
            using var body = await JsonAsync(list);
            body.RootElement.GetProperty("usage").GetProperty("used").GetInt32().Should().Be(used);
            body.RootElement.GetProperty("usage").GetProperty("limit").GetInt32().Should().Be(2);
        }

        (await stack.ScalarAsync($"SELECT lock_version::text FROM ledger.account_books WHERE tenant_id = '{spaceB.Tenant}'"))
            .Should().Be(lockB, "only space A's lock row is taken");
        (await stack.ScalarAsync($"SELECT lock_version::text FROM ledger.account_books WHERE tenant_id = '{spaceA.Tenant}'"))
            .Should().Be((lockA + 1).ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Both_spaces_correct_and_delete_their_own_accounts_and_never_each_others()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var a = await CreateAsync(stack, spaceA, "A one", OpeningCreate("A one", "EUR", 100, "2026-12-01"));
        var b = await CreateAsync(stack, spaceB, "B one", OpeningCreate("B one", "EUR", 200, "2026-12-01"));

        using (var correctA = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{a}/opening-balance", spaceA.Owner, spaceA.Tenant, Correction(111, "EUR", "2026-11-02")))
        using (var correctB = await stack.SendAsync(HttpMethod.Put, $"{Accounts}/{b}/opening-balance", spaceB.Owner, spaceB.Tenant, Correction(222, "EUR", "2026-11-03")))
        {
            correctA.StatusCode.Should().Be(HttpStatusCode.OK);
            correctB.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await stack.ScalarAsync($"SELECT opening_balance_minor::text FROM ledger.accounts WHERE id = '{a}'")).Should().Be("111");
        (await stack.ScalarAsync($"SELECT opening_balance_minor::text FROM ledger.accounts WHERE id = '{b}'")).Should().Be("222");

        // B's owner cannot delete A's account, A's owner can; B's account survives A's deletion.
        using (var crossDelete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{a}", spaceB.Owner, spaceB.Tenant))
        {
            crossDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using (var ownDelete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{a}", spaceA.Owner, spaceA.Tenant))
        {
            ownDelete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await stack.CountAsync($"SELECT count(*) FROM ledger.accounts WHERE id = '{b}'")).Should().Be(1);
        (await stack.QueryAsync($"SELECT action FROM audit.audit_records WHERE tenant_id = '{spaceB.Tenant}' ORDER BY id"))
            .Should().Equal("ledger.account.create", "ledger.account.opening_balance_correct");
    }

    // ---- Story 7: one audit record, written with the change, holding no name, amount or date ----

    [Fact]
    public async Task Each_correction_and_deletion_leaves_one_audit_record_with_the_account_id_and_no_name_amount_or_date()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var name = "Canary-" + Guid.NewGuid().ToString("N")[..8];
        var id = await CreateAsync(stack, space, name, OpeningCreate(name, "EUR", 111222333, "2026-12-01"));
        using (await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(918273645, "EUR", DateCanary))) { }
        using (await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{id}", space.Owner, space.Tenant)) { }

        (await stack.QueryAsync("SELECT action FROM audit.audit_records ORDER BY id"))
            .Should().Equal("ledger.account.create", "ledger.account.opening_balance_correct", "ledger.account.delete");
        (await stack.CountAsync($"SELECT count(*) FROM audit.audit_records WHERE subject_id = '{id}' AND tenant_id = '{space.Tenant}'")).Should().Be(3);
        (await stack.QueryAsync("SELECT t::text FROM audit.audit_records t")).Should().NotContain(
            t => t.Contains(name, StringComparison.Ordinal)
                || t.Contains("918273645", StringComparison.Ordinal)
                || t.Contains("111222333", StringComparison.Ordinal)
                || t.Contains(DateCanary, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_audit_write_rolls_a_correction_and_a_deletion_back_and_the_request_does_not_report_success()
    {
        var faults = new AuditFaultSwitch();
        await using var stack = await StartAtAsync(new FixedClock(ServerNow), services: ArmableAudit(faults));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");
        faults.Armed = true;

        using (var correction = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(98000, "EUR", "2026-11-15")))
        {
            correction.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }

        using (var deletion = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{id}", space.Owner, space.Tenant))
        {
            deletion.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }

        faults.Armed = false;
        (await stack.ScalarAsync("SELECT opening_balance_minor::text || '/' || opening_date::text FROM ledger.accounts")).Should().Be("125000/2026-12-01");
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(1, "the account still exists");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore, "the real appends were rolled back with their transactions");
    }

    [Fact]
    public async Task A_failed_account_write_leaves_no_audit_record_for_a_correction_or_a_deletion()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var id = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 125000, "2026-12-01"));
        var auditBefore = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

        // The owner of the database adds a check that no longer accepts the corrected row, and a trigger that refuses every delete.
        await stack.QueryAsync("ALTER TABLE ledger.accounts ADD CONSTRAINT ck_fault_balance CHECK (opening_balance_minor <> 98000) NOT VALID");
        await stack.QueryAsync(
            "CREATE FUNCTION ledger.fault_no_delete() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'injected'; END $$");
        await stack.QueryAsync("CREATE TRIGGER fault_no_delete BEFORE DELETE ON ledger.accounts FOR EACH ROW EXECUTE FUNCTION ledger.fault_no_delete()");

        using (var correction = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{id}/opening-balance", space.Owner, space.Tenant, Correction(98000, "EUR", "2026-11-15")))
        {
            correction.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }

        using (var deletion = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{id}", space.Owner, space.Tenant))
        {
            deletion.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }

        (await stack.ScalarAsync("SELECT opening_balance_minor::text FROM ledger.accounts")).Should().Be("125000");
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records")).Should().Be(auditBefore);
    }

    [Fact]
    public async Task The_name_the_amount_and_the_date_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body_on_the_correction_and_deletion_paths()
    {
        var logs = new ScopeAwareLogCapture();
        var faults = new AuditFaultSwitch();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow),
            services: ArmableAudit(faults),
            logging: logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddFilter<ScopeAwareLogCapture>(null, LogLevel.Trace);
                logging.AddProvider(logs);
            });
        using var telemetry = new Telemetry();
        var space = Space.New();
        var problems = new List<string>();

        async Task<HttpStatusCode> SendAsync(HttpMethod method, string path, string? body = null)
        {
            using var response = await stack.SendAsync(method, path, space.Owner, space.Tenant, body);
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            problems.AddRange(response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));
            if ((int)response.StatusCode >= 400)
            {
                problems.Add(text);
            }

            return response.StatusCode;
        }

        var id = await CreateAsync(stack, space, $"{NameCanary} one", OpeningCreate($"{NameCanary} one", "EUR", 111222333, "2026-12-01"));
        var other = await CreateAsync(stack, space, $"{NameCanary} two", OpeningCreate($"{NameCanary} two", "EUR", 100, "2026-12-01"));

        // Success, then the refusals: too far, unchanged, a mismatch, a missing id, the unchanged correction of a missing account.
        (await SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", Correction(long.Parse(AmountCanary, CultureInfo.InvariantCulture), "EUR", DateCanary)))
            .Should().Be(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", Correction(1, "EUR", "2037-01-01"))).Should().Be(HttpStatusCode.BadRequest);
        (await SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", Correction(long.Parse(AmountCanary, CultureInfo.InvariantCulture), "EUR", DateCanary)))
            .Should().Be(HttpStatusCode.BadRequest);
        (await SendAsync(HttpMethod.Put, $"{Accounts}/{id}/opening-balance", Correction(1, "JPY", DateCanary))).Should().Be(HttpStatusCode.BadRequest);
        (await SendAsync(HttpMethod.Put, $"{Accounts}/{Guid.CreateVersion7():D}/opening-balance", Correction(long.Parse(AmountCanary, CultureInfo.InvariantCulture), "EUR", DateCanary)))
            .Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Delete, $"{Accounts}/{Guid.CreateVersion7():D}")).Should().Be(HttpStatusCode.NotFound);

        // The failure paths: the audit append fails after the real append, on a correction and on a deletion.
        faults.Armed = true;
        (await SendAsync(HttpMethod.Put, $"{Accounts}/{other}/opening-balance", Correction(long.Parse(AmountCanary, CultureInfo.InvariantCulture), "EUR", DateCanary)))
            .Should().Be(HttpStatusCode.InternalServerError);
        (await SendAsync(HttpMethod.Delete, $"{Accounts}/{other}")).Should().Be(HttpStatusCode.InternalServerError);
        faults.Armed = false;

        (await SendAsync(HttpMethod.Delete, $"{Accounts}/{id}")).Should().Be(HttpStatusCode.NoContent);

        // The scan is not vacuous: the paths ran and the capture saw them.
        logs.Records.Should().Contain(r => r.Category.Contains("Ledger", StringComparison.Ordinal), "the Ledger's own log lines were captured");
        logs.Records.Should().Contain(r => r.ExceptionText != null, "the exception handler's log of a 500 was captured");
        telemetry.Values.Should().Contain("decisya.ledger.operation=opening_balance_correct");
        telemetry.Values.Should().Contain("decisya.ledger.operation=delete");
        telemetry.Values.Should().Contain("decisya.ledger.reason=opening_date_too_far");
        telemetry.Values.Should().Contain("decisya.ledger.reason=opening_balance_unchanged");

        foreach (var canary in new[] { NameCanary, AmountCanary, DateCanary, "2037-01-01" })
        {
            problems.Should().NotContain(s => s.Contains(canary, StringComparison.Ordinal), $"no refusal or failure body, and no header, may contain {canary}");
            logs.Records.Should().NotContain(r => r.Contains(canary), $"no log record (message, state, scopes, exception) may contain {canary}");
            telemetry.Values.Should().NotContain(v => v.Contains(canary, StringComparison.Ordinal), $"no span name, tag or event and no metric tag may contain {canary}");
        }

        telemetry.MetricPoints.SelectMany(p => p.Tags.Values).Should()
            .NotContain(v => v.Contains(id, StringComparison.OrdinalIgnoreCase) || v.Contains(space.Tenant, StringComparison.OrdinalIgnoreCase),
                "no metric tag of any meter carries the account id or the tenant id");
    }

    // ---- NFR-92: a deletion and creates at the limit, through the real host (one round; 20 rounds are in the Ledger tests) ----

    [Fact]
    public async Task A_deletion_that_holds_the_lock_first_lets_exactly_one_of_16_creates_succeed_through_the_real_host()
    {
        const int parallel = 16;
        var gate = new HttpCommitGate();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow), services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(gate)));
        var space = Space.New();
        await stack.ProvisionAsync(space);
        var first = await CreateAsync(stack, space, "One");
        await CreateAsync(stack, space, "Two");
        gate.Arm();

        var delete = stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{first}", space.Owner, space.Tenant);
        await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var creates = Enumerable.Range(0, parallel).Select(i => CreateAfterAsync(stack, space, go.Task, i)).ToList();
        go.SetResult();
        await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
        gate.Release.SetResult();

        using var deleted = await delete;
        var results = await Task.WhenAll(creates);

        var unexpected = string.Join("; ", results.Where(r => r.Status != HttpStatusCode.Created && !(r.Status == HttpStatusCode.Conflict && r.Code == "ledger.account_limit_reached"))
            .Select(r => $"{(int)r.Status} {r.Code}"));
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        results.Where(r => (int)r.Status >= 500).Should().BeEmpty("no request ends in a 5xx; unexpected responses: [{0}]", unexpected);
        results.Count(r => r.Status == HttpStatusCode.Created).Should().Be(1, "exactly one create fits the freed place; unexpected: [{0}]", unexpected);
        results.Count(r => r.Status == HttpStatusCode.Conflict && r.Code == "ledger.account_limit_reached").Should().Be(parallel - 1, "unexpected: [{0}]", unexpected);
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(2);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records WHERE action = 'ledger.account.delete'")).Should().Be(1);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records WHERE action = 'ledger.account.create'")).Should().Be(3);
    }

    [Fact]
    public async Task A_deletion_and_16_creates_at_the_limit_never_pass_it_in_any_order_through_the_real_host()
    {
        const int parallel = 16;
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        await stack.ProvisionAsync(space);
        var first = await CreateAsync(stack, space, "One");
        await CreateAsync(stack, space, "Two");

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delete = Task.Run(async () =>
        {
            await go.Task;
            return await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{first}", space.Owner, space.Tenant);
        });
        var creates = Enumerable.Range(0, parallel).Select(i => CreateAfterAsync(stack, space, go.Task, i)).ToList();
        go.SetResult();
        using var deleted = await delete;
        var results = await Task.WhenAll(creates);

        var unexpected = string.Join("; ", results.Where(r => r.Status != HttpStatusCode.Created && !(r.Status == HttpStatusCode.Conflict && r.Code == "ledger.account_limit_reached"))
            .Select(r => $"{(int)r.Status} {r.Code}"));
        var succeeded = results.Count(r => r.Status == HttpStatusCode.Created);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        results.Where(r => (int)r.Status >= 500).Should().BeEmpty("no request ends in a 5xx; unexpected: [{0}]", unexpected);
        succeeded.Should().BeInRange(0, 1, "a create succeeds only if it ran after the delete; unexpected: [{0}]", unexpected);
        results.Count(r => r.Status == HttpStatusCode.Conflict && r.Code == "ledger.account_limit_reached").Should().Be(parallel - succeeded);
        (await stack.CountAsync("SELECT count(*) FROM ledger.accounts")).Should().Be(1 + succeeded).And.BeLessThanOrEqualTo(2);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records WHERE action = 'ledger.account.delete'")).Should().Be(1);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records WHERE action = 'ledger.account.create'")).Should().Be(2 + succeeded);
    }

    private static Action<IServiceCollection> ArmableAudit(AuditFaultSwitch faults) => services =>
    {
        var original = services.Single(d => d.ServiceType == typeof(IAuditWriter));
        var implementation = original.ImplementationType
            ?? throw new InvalidOperationException("The audit writer registration has no implementation type.");
        services.Remove(original);
        services.AddScoped<IAuditWriter>(sp => new ArmableAuditWriter((IAuditWriter)ActivatorUtilities.CreateInstance(sp, implementation), faults));
    };

    private static async Task<(HttpStatusCode Status, string? Code)> CreateAfterAsync(Stack stack, Space space, Task gate, int index)
    {
        await gate;
        using var response = await stack.SendAsync(
            HttpMethod.Post, Accounts, space.Owner, space.Tenant, $$"""{"name":"Parallel {{index}}","currency":"EUR"}""");
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        string? code = null;
        if (response.StatusCode != HttpStatusCode.Created)
        {
            try
            {
                using var problem = JsonDocument.Parse(text);
                code = problem.RootElement.TryGetProperty("code", out var element) ? element.GetString() : "(no code)";
            }
            catch (JsonException)
            {
                code = "(not JSON)";
            }
        }

        return (response.StatusCode, code);
    }

    /// <summary>A NodaTime clock the test can move; the server reads "today" from it and from nothing else.</summary>
    private sealed class FixedClock(Instant start) : IClock
    {
        private long _ticks = start.ToUnixTimeTicks();

        public Instant Now
        {
            get => Instant.FromUnixTimeTicks(Volatile.Read(ref _ticks));
            set => Volatile.Write(ref _ticks, value.ToUnixTimeTicks());
        }

        public Instant GetCurrentInstant() => Now;
    }

    /// <summary>Keeps the text of every command the ledger context sends: empty proves "no ledger query ran".</summary>
    private sealed class LedgerCommandLog : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<string> _texts = new();

        public IReadOnlyList<string> Texts => [.. _texts];

        public void Clear() => _texts.Clear();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            _texts.Enqueue(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _texts.Enqueue(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            _texts.Enqueue(command.CommandText);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>
    /// Holds the commit of the next ledger transaction after <see cref="Arm"/> (and so its locks): signals <see cref="Reached"/>,
    /// then waits for <see cref="Release"/>. The test arms it just before the deletion, and no other ledger commit comes between.
    /// </summary>
    private sealed class HttpCommitGate : DbTransactionInterceptor
    {
        private int _armed;

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm() => Volatile.Write(ref _armed, 1);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Reached.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            }

            return await base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
        }
    }
}
