using System.Globalization;
using System.Net;
using System.Text.Json;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #394, G5 (the same class as the #341, #393 and #413 tests, so it shares their real host, database and helpers): the HTTP-level Gherkin
/// scenarios of Stories 3 and 5 of <c>docs/requirements/394-set-balance.md</c> and the G3 MUSTs M394-01 to M394-04 over the real <c>Decisya.Api</c>
/// host (Production environment, real JWT validation, real tenancy, entitlement and membership gates, the real endpoints, handlers and audit writer)
/// and a real, fully migrated Postgres database, with a fixed NodaTime clock (2026-12-07 12:00 UTC) injected as <c>IClock</c>: the set-balance write
/// <c>POST /api/ledger/accounts/{id}/balance-adjustments</c> and the adjustment edit <c>PUT /api/ledger/transactions/{id}/balance-adjustment</c>,
/// their four new outcomes and codes, the 4 KiB body limit, A17 (no request changes the kind; each edit route refuses the other kind), the two-tenant
/// matrix, the audit records, and the content canaries. The antiforgery refusal lives at the BFF (<c>Decisya.Bff.Tests.LedgerApiAntiforgeryTests</c>);
/// the entitlement requirement of both routes is the group policy pinned by <c>EntitlementMarkerTests</c>. Test names follow the Gherkin scenario titles.
/// </summary>
public sealed partial class LedgerEndpointPostgresTests
{
    private const long AdjMax = 9_007_199_254_740_991;

    // ---- helpers ----

    private static string Inv(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string AdjBody(long newMinor, long expectedMinor, string newCurrency = "EUR", string? expectedCurrency = null) =>
        "{\"newBalance\":{\"amountMinor\":" + Inv(newMinor) + ",\"currency\":\"" + newCurrency
        + "\"},\"expectedBalance\":{\"amountMinor\":" + Inv(expectedMinor) + ",\"currency\":\"" + (expectedCurrency ?? newCurrency) + "\"}}";

    private static string AdjEditBody(string version, string accountId, string date, string direction, long minor, string currency) =>
        JsonSerializer.Serialize(new { version, accountId, date, direction, amount = new { amountMinor = minor, currency } });

    private static Task<HttpResponseMessage> AdjPostAsync(Stack stack, Space space, string accountId, string body, string? subject = null) =>
        stack.SendAsync(HttpMethod.Post, $"{Accounts}/{accountId}/balance-adjustments", subject ?? space.Owner, space.Tenant, body);

    private static Task<HttpResponseMessage> AdjPutAsync(Stack stack, Space space, string transactionId, string body, string? subject = null) =>
        stack.SendAsync(HttpMethod.Put, $"{Txs}/{transactionId}/balance-adjustment", subject ?? space.Owner, space.Tenant, body);

    /// <summary>A set-balance write that must succeed; returns the adjustment's id and version.</summary>
    private static async Task<(string Id, string Version)> AdjSetAsync(
        Stack stack, Space space, string accountId, long newMinor, long expectedMinor, string? subject = null)
    {
        using var response = await AdjPostAsync(stack, space, accountId, AdjBody(newMinor, expectedMinor), subject);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        var transaction = body.RootElement.GetProperty("transaction");
        return (transaction.GetProperty("id").GetGuid().ToString("D"), transaction.GetProperty("version").GetString()!);
    }

    /// <summary>The rows of one space's transactions, the payee count and the audit count, as one text: a refusal must leave it as it was.</summary>
    private static async Task<string> AdjStateAsync(Stack stack, string tenant)
    {
        var rows = await TxRowsOfAsync(stack, tenant);
        var payees = await stack.CountAsync("SELECT count(*) FROM ledger.payees");
        var audit = await stack.CountAsync("SELECT count(*) FROM audit.audit_records");
        return $"{string.Join(",", rows)}#{payees}#{audit}";
    }

    // ---- Story 3: method 1, add an adjustment for the difference ----

    // Story 3 "The balance rises by an income adjustment", "Owner and member both can adjust", Story 5 "The server computes the difference" and "An adjustment
    // creates no payee" (A5, A16; M394-02 (c)): the answer is the transaction as stored and the balance after it, which equals the new balance.
    [Theory]
    [InlineData("owner")]
    [InlineData("member")]
    public async Task An_owner_or_a_member_sets_the_balance_by_an_adjustment(string role)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        await stack.SeedMemberAsync(space);
        var who = role == "owner" ? space.Owner : space.Member;
        var auditBefore = await TxAuditCountAsync(stack);

        using var response = await AdjPostAsync(stack, space, accountId, AdjBody(120000, 100000), who);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var body = await JsonAsync(response);
        var root = body.RootElement;
        root.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["transaction", "balance"]);
        var transaction = root.GetProperty("transaction");
        var id = transaction.GetProperty("id").GetGuid();
        response.Headers.Location!.OriginalString.Should().Be($"/api/ledger/transactions/{id:D}");
        transaction.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            ["id", "accountId", "date", "direction", "kind", "amount", "payee", "note", "createdBy", "lastEditedBy", "version",
             "categoryId", "subcategoryId"]);
        transaction.GetProperty("accountId").GetGuid().ToString("D").Should().Be(accountId);
        transaction.GetProperty("date").GetString().Should().Be("2026-12-07", "the server's date");
        transaction.GetProperty("direction").GetString().Should().Be("income");
        transaction.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
        TxAssertMoney(transaction.GetProperty("amount"), 20000, "EUR");
        transaction.GetProperty("payee").ValueKind.Should().Be(JsonValueKind.Null, "absent explicitly, never omitted");
        transaction.GetProperty("note").ValueKind.Should().Be(JsonValueKind.Null);
        transaction.GetProperty("createdBy").GetString().Should().Be("you");
        transaction.GetProperty("lastEditedBy").GetString().Should().Be("you");
        transaction.GetProperty("version").GetString().Should().Be("1");
        TxAssertMoney(root.GetProperty("balance"), 120000, "EUR");

        (await stack.ScalarAsync(
            $"SELECT kind || '|' || coalesce(payee_id::text, '-') || '|' || coalesce(note, '-') || '|' || amount_minor::text FROM ledger.transactions WHERE id = '{id:D}'"))
            .Should().Be("balance_adjustment|-|-|20000");
        (await stack.CountAsync("SELECT count(*) FROM ledger.payees")).Should().Be(0, "an adjustment creates no payee");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(120000);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1, "exactly one audit record");
        (await stack.ScalarAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id DESC LIMIT 1"))
            .Should().Be($"ledger.transaction.balance_adjustment_create|{id:D}");

        using var read = await TxGetAsync(stack, space, id.ToString("D"));
        read.RootElement.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
        using var list = await TxListAsync(stack, space, accountId);
        var line = list.RootElement.GetProperty("items").EnumerateArray().Single();
        line.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
        line.GetProperty("payee").ValueKind.Should().Be(JsonValueKind.Null);
        TxAssertMoney(line.GetProperty("balanceAfter"), 120000, "EUR");
        TxAssertMoney(list.RootElement.GetProperty("balance"), 120000, "EUR");
    }

    // Story 3 "The balance falls by a spending adjustment", "A negative new balance is allowed".
    [Fact]
    public async Task The_balance_falls_by_a_spending_adjustment_and_may_go_negative()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 95450, "2026-12-01"));

        using var spending = await AdjPostAsync(stack, space, accountId, AdjBody(50000, 95450));
        using var negative = await AdjPostAsync(stack, space, accountId, AdjBody(-4550, 50000));

        spending.StatusCode.Should().Be(HttpStatusCode.Created);
        using var first = await JsonAsync(spending);
        first.RootElement.GetProperty("transaction").GetProperty("direction").GetString().Should().Be("spending");
        TxAssertMoney(first.RootElement.GetProperty("transaction").GetProperty("amount"), 45450, "EUR");
        negative.StatusCode.Should().Be(HttpStatusCode.Created);
        using var second = await JsonAsync(negative);
        TxAssertMoney(second.RootElement.GetProperty("balance"), -4550, "EUR");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(-4550);
    }

    // Story 3 "The adjustment counts toward the balance whatever the opening date" (A6, M394-02 (d)) and "An account with no opening date".
    [Theory]
    [InlineData("2027-01-06", "2027-01-06", 100000, 150000)]
    [InlineData("2026-12-01", "2026-12-07", 100000, 150000)]
    [InlineData(null, "2026-12-07", 0, 25000)]
    public async Task The_server_dates_the_adjustment_by_its_date_or_the_opening_date_when_that_is_later(
        string? openingDate, string expectedDate, long before, long next)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(
            stack, space, "Everyday", openingDate is null ? EuroBody : OpeningCreate("Everyday", "EUR", before, openingDate));
        var clientDate = new Dictionary<string, string>
        {
            ["Date"] = "Sun, 20 Dec 2030 12:00:00 GMT",
            ["X-Client-Date"] = "2030-12-20",
            ["X-Today"] = "2030-12-20",
        };

        using var response = await stack.SendAsync(
            HttpMethod.Post, $"{Accounts}/{accountId}/balance-adjustments", space.Owner, space.Tenant, AdjBody(next, before), headers: clientDate);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        body.RootElement.GetProperty("transaction").GetProperty("date").GetString().Should().Be(expectedDate, "the date is the server's, never a header's");
        TxAssertMoney(body.RootElement.GetProperty("balance"), next, "EUR");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(next, "the adjustment counts toward the balance, it is not history");
    }

    // Story 3 "Setting a balance locks the account like any transaction".
    [Fact]
    public async Task Setting_a_balance_locks_the_account_like_any_transaction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        (await TxCurrencyLockedAsync(stack, space, accountId)).Should().BeFalse();

        await AdjSetAsync(stack, space, accountId, 120000, 100000);

        (await TxCurrencyLockedAsync(stack, space, accountId)).Should().BeTrue();
        using var correction = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{accountId}/opening-balance", space.Owner, space.Tenant, Correction(90000, "EUR", "2026-12-01"));
        await AssertProblemCodeAsync(correction, HttpStatusCode.Conflict, "ledger.account_has_transactions");
    }

    // ---- Story 5: the refusals, with their codes, store nothing ----

    // Story 5 "A stale expected balance is refused", "The new balance equals the current one", the invalid-input outline and G3 M394-02 (e): each refusal has its
    // status and its stable code, the body carries only the problem members (no balance, amount or echo), and nothing is stored, no payee, no audit record.
    [Fact]
    public async Task Each_refusal_has_its_status_and_stable_code_and_stores_nothing()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var before = await AdjStateAsync(stack, space.Tenant);

        const string Eur120 = """{"amountMinor":120000,"currency":"EUR"}""";
        const string Eur100 = """{"amountMinor":100000,"currency":"EUR"}""";
        static string Raw(string newBalance, string expectedBalance, string extra = "") =>
            "{\"newBalance\":" + newBalance + ",\"expectedBalance\":" + expectedBalance + extra + "}";

        var cases = new List<(string Name, string Body, HttpStatusCode Status, string Code)>
        {
            ("a stale expected balance", AdjBody(120000, 99999), HttpStatusCode.Conflict, "ledger.balance_changed"),
            ("a stale expected balance although the new balance equals the current one", AdjBody(100000, 99999), HttpStatusCode.Conflict, "ledger.balance_changed"),
            ("the new balance equal to the current one", AdjBody(100000, 100000), HttpStatusCode.Conflict, "ledger.balance_unchanged"),
            ("a currency that is not the account's", AdjBody(120000, 100000, "USD"), HttpStatusCode.BadRequest, "ledger.currency_mismatch"),
            ("two different currencies", AdjBody(120000, 100000, "EUR", "USD"), HttpStatusCode.BadRequest, "ledger.currency_mismatch"),
            ("a currency that is not a code", AdjBody(120000, 100000, "eur"), HttpStatusCode.BadRequest, "ledger.currency_invalid"),
            ("a new balance beyond the range", AdjBody(AdjMax + 1, 100000), HttpStatusCode.BadRequest, "ledger.amount_invalid"),
            ("an expected balance beyond the range", AdjBody(120000, -AdjMax - 1), HttpStatusCode.BadRequest, "ledger.amount_invalid"),
            ("an amount sent as a string", Raw("""{"amountMinor":"120000","currency":"EUR"}""", Eur100), HttpStatusCode.BadRequest, "ledger.body_invalid"),
            ("an amount sent as a fraction", Raw("""{"amountMinor":12.5,"currency":"EUR"}""", Eur100), HttpStatusCode.BadRequest, "ledger.body_invalid"),
            ("an amount sent with an exponent", Raw("""{"amountMinor":1e3,"currency":"EUR"}""", Eur100), HttpStatusCode.BadRequest, "ledger.body_invalid"),
            ("a null new balance", Raw("null", Eur100), HttpStatusCode.BadRequest, "ledger.body_invalid"),
            ("a missing expected balance", "{\"newBalance\":" + Eur120 + "}", HttpStatusCode.BadRequest, "ledger.body_invalid"),
            ("a duplicate member", "{\"newBalance\":" + Eur120 + ",\"newBalance\":" + Eur120 + ",\"expectedBalance\":" + Eur100 + "}", HttpStatusCode.BadRequest, "ledger.body_invalid"),
            ("an array", "[]", HttpStatusCode.BadRequest, "ledger.body_invalid"),
            ("an empty object", "{}", HttpStatusCode.BadRequest, "ledger.body_invalid"),
        };
        foreach (var member in new[] { "direction", "payee", "note", "date", "kind", "creator", "tenantId", "amount" })
        {
            cases.Add(($"a {member} member that is not in the schema", Raw(Eur120, Eur100, $",\"{member}\":\"x\""), HttpStatusCode.BadRequest, "ledger.body_invalid"));
        }

        var texts = new List<string>();
        foreach (var (name, body, status, code) in cases)
        {
            using var response = await AdjPostAsync(stack, space, accountId, body);
            var text = await TxTextAsync(response);
            response.StatusCode.Should().Be(status, name);
            using var problem = JsonDocument.Parse(text);
            problem.RootElement.GetProperty("code").GetString().Should().Be(code, name);
            problem.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"], name);
            texts.Add(text);
        }

        texts.Should().NotContain(t => t.Contains("120000", StringComparison.Ordinal) || t.Contains("100000", StringComparison.Ordinal),
            "a refusal never echoes a balance or an amount");
        (await AdjStateAsync(stack, space.Tenant)).Should().Be(before, "nothing is stored, no payee row, no audit record");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(100000);
    }

    // Story 5 "The adjustment would exceed the transaction limit" (Q9), M394-02 (b): 409 adjustment_out_of_range; the same difference one lower is accepted.
    [Fact]
    public async Task A_difference_beyond_one_transaction_is_refused_and_the_largest_one_is_accepted()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var deep = await CreateAsync(
            stack, space, "Deep",
            $$"""{"name":"Deep","currency":"EUR","openingBalance":{"amountMinor":{{Inv(-AdjMax)}},"currency":"EUR"},"openingDate":"2026-12-01"}""");
        var flat = await CreateAsync(stack, space, "Flat", OpeningCreate("Flat", "EUR", 0, "2026-12-01"));
        var before = await AdjStateAsync(stack, space.Tenant);

        using (var refused = await AdjPostAsync(stack, space, deep, AdjBody(AdjMax, -AdjMax)))
        {
            await AssertProblemCodeAsync(refused, HttpStatusCode.Conflict, "ledger.adjustment_out_of_range");
        }

        using (var refusedByOne = await AdjPostAsync(stack, space, deep, AdjBody(AdjMax, -1)))
        {
            await AssertProblemCodeAsync(refusedByOne, HttpStatusCode.Conflict, "ledger.balance_changed");
        }

        (await AdjStateAsync(stack, space.Tenant)).Should().Be(before);

        using var accepted = await AdjPostAsync(stack, space, flat, AdjBody(AdjMax, 0));
        accepted.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(accepted);
        TxAssertMoney(body.RootElement.GetProperty("transaction").GetProperty("amount"), AdjMax, "EUR");
        TxAssertMoney(body.RootElement.GetProperty("balance"), AdjMax, "EUR");
        (await TxBalanceAsync(stack, space, flat)).Should().Be(AdjMax);
    }

    // M394-02 (b): a new balance that pushes a later-dated line's running balance out of range is 409 balance_out_of_range, never a 5xx; nothing is stored.
    [Fact]
    public async Task A_new_balance_that_pushes_a_later_dated_line_out_of_range_is_refused_with_balance_out_of_range()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Edge", OpeningCreate("Edge", "EUR", 0, "2026-12-01"));
        await TxAddAsync(stack, space, accountId, "2026-12-20", "income", 9_000_000_000_000_000);
        await TxAddAsync(stack, space, accountId, "2026-12-21", "spending", 9_000_000_000_000_000);
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(0);
        var before = await AdjStateAsync(stack, space.Tenant);

        using var response = await AdjPostAsync(stack, space, accountId, AdjBody(100_000_000_000_000, 0));

        await AssertProblemCodeAsync(response, HttpStatusCode.Conflict, "ledger.balance_out_of_range");
        (await AdjStateAsync(stack, space.Tenant)).Should().Be(before);
    }

    // Story 5 invalid-input outline, "a body that is not JSON, or above the write's limit (4 KiB for the set-balance write, 8 KiB for the adjustment edit)" (G2 N-5).
    [Fact]
    public async Task A_set_balance_body_that_is_not_JSON_or_has_another_charset_is_refused_and_nothing_is_stored()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var before = await AdjStateAsync(stack, space.Tenant);
        var body = AdjBody(120000, 100000);

        foreach (var contentType in new[] { "text/plain", "application/json; charset=utf-16", "application/json; charset=iso-8859-1" })
        {
            using var response = await stack.SendAsync(
                HttpMethod.Post, $"{Accounts}/{accountId}/balance-adjustments", space.Owner, space.Tenant, body, contentType);
            await AssertProblemCodeAsync(response, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        using var noType = await stack.SendWithoutContentTypeAsync(
            HttpMethod.Post, $"{Accounts}/{accountId}/balance-adjustments", space.Owner, space.Tenant, body);
        await AssertProblemCodeAsync(noType, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await AdjStateAsync(stack, space.Tenant)).Should().Be(before);
    }

    [Fact]
    public async Task The_set_balance_body_limit_is_4_KiB_and_the_adjustment_edits_is_8_KiB()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var before = await AdjStateAsync(stack, space.Tenant);

        // Valid JSON padded with trailing spaces: only its size can refuse it.
        using (var over = await AdjPostAsync(stack, space, accountId, AdjBody(120000, 100000) + new string(' ', 5000)))
        {
            await AssertProblemCodeAsync(over, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        (await AdjStateAsync(stack, space.Tenant)).Should().Be(before, "a body above 4 KiB stores nothing");
        using (var within = await AdjPostAsync(stack, space, accountId, AdjBody(120000, 100000) + new string(' ', 3000)))
        {
            within.StatusCode.Should().Be(HttpStatusCode.Created, "a body below 4 KiB is accepted");
        }

        var adjustment = (await stack.ScalarAsync("SELECT id::text FROM ledger.transactions WHERE kind = 'balance_adjustment'"));
        using var edit = await AdjPutAsync(
            stack, space, adjustment, AdjEditBody("1", accountId, "2026-12-05", "income", 5000, "EUR") + new string(' ', 5000));
        edit.StatusCode.Should().Be(HttpStatusCode.OK, "the adjustment edit's limit is the transactions' 8 KiB");
    }

    // ---- Story 5: authorization, tenancy and isolation (M394-01) ----

    // Story 5 "A caller without a resolved space gets nothing" (M394-01 (d)): refused before any ledger query, on both new routes; no token is 401.
    [Fact]
    public async Task A_caller_with_no_membership_or_no_tenant_is_refused_before_any_ledger_query_on_both_new_routes()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow), services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var (id, version) = await AdjSetAsync(stack, space, accountId, 120000, 100000);
        var before = await AdjStateAsync(stack, space.Tenant);
        commands.Texts.Should().NotBeEmpty("the capture is not vacuous: it saw the owner's own writes");

        var routes = new (HttpMethod Method, string Path, string Body)[]
        {
            (HttpMethod.Post, $"{Accounts}/{accountId}/balance-adjustments", AdjBody(130000, 120000)),
            (HttpMethod.Put, $"{Txs}/{id}/balance-adjustment", AdjEditBody(version, accountId, "2026-12-05", "income", 5000, "EUR")),
        };

        foreach (var (method, path, body) in routes)
        {
            commands.Clear();

            using var stranger = await stack.SendAsync(method, path, Canaries.Unique("stranger"), space.Tenant, body);
            stranger.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");

            using var noTenant = await stack.SendAsync(method, path, Canaries.Unique("nobody"), null, body);
            noTenant.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);

            commands.Texts.Should().BeEmpty($"{method} {path}: refused before any ledger query");

            using var request = new HttpRequestMessage(method, path)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            };
            using var anonymous = await stack.Client.SendAsync(request, TestContext.Current.CancellationToken);
            anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"{method} {path}: no token");
        }

        (await AdjStateAsync(stack, space.Tenant)).Should().Be(before);
    }

    // Story 5 outline "Another space's account is never reachable" (adjustment, opening balance), M394-01 (a) and (c): one generic 404, byte-identical apart
    // from the trace id, even when the body would otherwise give a business refusal; the pending id on the adjustment edit too; the move of B's own adjustment into A's
    // account; the ordinary edit on A's adjustment; A's and B's rows, balances, opening balances and audit are unchanged.
    [Fact]
    public async Task Another_spaces_account_and_adjustment_are_never_reachable_and_every_new_route_answers_the_one_generic_not_found()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var accountA = await CreateAsync(stack, spaceA, "A's account", OpeningCreate("A's account", "EUR", 100000, "2026-12-01"));
        var emptyA = await CreateAsync(stack, spaceA, "A's empty", OpeningCreate("A's empty", "EUR", 50000, "2026-12-01"));
        var accountB = await CreateAsync(stack, spaceB, "B's account", OpeningCreate("B's account", "EUR", 50000, "2026-12-01"));
        var (adjustmentA, versionA) = await AdjSetAsync(stack, spaceA, accountA, 120000, 100000);
        var (adjustmentB, versionB) = await AdjSetAsync(stack, spaceB, accountB, 60000, 50000);
        var (pendingA, pendingVersionA) = await AdjSetAsync(stack, spaceA, accountA, 130000, 120000);
        using (await TxDeleteAsync(stack, spaceA, pendingA))
        {
        }

        var auditBefore = await TxAuditCountAsync(stack);
        var rowsOfABefore = await TxRowsOfAsync(stack, spaceA.Tenant);
        var rowsOfBBefore = await TxRowsOfAsync(stack, spaceB.Tenant);
        var balanceABefore = await TxBalanceAsync(stack, spaceA, accountA);
        var accountsBefore = await stack.QueryAsync(
            "SELECT id::text || '|' || opening_balance_minor::text || '|' || opening_date::text || '|' || lock_version::text FROM ledger.accounts ORDER BY id");

        var cases = new List<(string Label, HttpMethod Method, string ForeignId, Func<string, (string Path, string? Body)> Build)>();

        void Add(string label, HttpMethod method, string foreignId, Func<string, (string Path, string? Body)> build) =>
            cases.Add((label, method, foreignId, build));

        var setPath = (string id) => $"{Accounts}/{id}/balance-adjustments";
        Add("set the balance", HttpMethod.Post, accountA, id => (setPath(id), AdjBody(130000, 120000)));
        Add("set the balance with a stale expected balance", HttpMethod.Post, accountA, id => (setPath(id), AdjBody(130000, 1)));
        Add("set the balance to the current balance", HttpMethod.Post, accountA, id => (setPath(id), AdjBody(120000, 120000)));
        Add("set the balance in another currency", HttpMethod.Post, accountA, id => (setPath(id), AdjBody(130000, 120000, "USD")));
        Add("set the balance beyond one transaction", HttpMethod.Post, accountA, id => (setPath(id), AdjBody(AdjMax, -AdjMax)));
        Add("set the balance of an empty account", HttpMethod.Post, emptyA, id => (setPath(id), AdjBody(60000, 50000)));
        Add("correct the opening balance", HttpMethod.Put, emptyA, id => ($"{Accounts}/{id}/opening-balance", Correction(98000, "EUR", "2026-12-01")));
        foreach (var (label, foreign) in new[] { ("live", adjustmentA), ("pending", pendingA) })
        {
            var version = label == "live" ? versionA : pendingVersionA;
            Add($"read a {label} adjustment", HttpMethod.Get, foreign, id => ($"{Txs}/{id}", null));
            Add($"edit a {label} adjustment", HttpMethod.Put, foreign,
                id => ($"{Txs}/{id}/balance-adjustment", AdjEditBody(version, accountA, "2026-12-05", "income", 5000, "EUR")));
            Add($"edit a {label} adjustment as a move into B's account", HttpMethod.Put, foreign,
                id => ($"{Txs}/{id}/balance-adjustment", AdjEditBody(version, accountB, "2026-12-05", "income", 5000, "EUR")));
            Add($"edit a {label} adjustment with a stale version", HttpMethod.Put, foreign,
                id => ($"{Txs}/{id}/balance-adjustment", AdjEditBody("999", accountA, "2026-12-05", "income", 5000, "EUR")));
            Add($"send the ordinary edit on a {label} adjustment", HttpMethod.Put, foreign,
                id => ($"{Txs}/{id}", TxEditBody(version, accountA, "2026-12-05", "spending", 4550, "EUR", "A-PAYEE-CANARY")));
        }

        foreach (var (label, method, foreignId, build) in cases)
        {
            var (foreignPath, foreignBody) = build(foreignId);
            var (missingPath, missingBody) = build(Guid.CreateVersion7().ToString("D"));

            using var foreign = await stack.SendAsync(method, foreignPath, spaceB.Owner, spaceB.Tenant, foreignBody);
            using var missing = await stack.SendAsync(method, missingPath, spaceB.Owner, spaceB.Tenant, missingBody);

            foreign.StatusCode.Should().Be(HttpStatusCode.NotFound, label);
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound, label);
            var foreignText = await TxTextAsync(foreign);
            foreignText.Should().NotContain("CANARY", label).And.NotContain(accountA).And.NotContain(adjustmentA).And.NotContain("\"code\"", $"{label}: the 404 carries no code");
            (await TxShapeAsync(foreign)).Should().Be(await TxShapeAsync(missing), $"{label}: one generic 404");
        }

        // B moves its own adjustment into A's account: the same generic 404 as for a destination that does not exist.
        using (var intoA = await AdjPutAsync(stack, spaceB, adjustmentB, AdjEditBody(versionB, accountA, "2026-12-05", "income", 5000, "EUR")))
        using (var intoNowhere = await AdjPutAsync(
            stack, spaceB, adjustmentB, AdjEditBody(versionB, Guid.CreateVersion7().ToString("D"), "2026-12-05", "income", 5000, "EUR")))
        {
            intoA.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await TxShapeAsync(intoA)).Should().Be(await TxShapeAsync(intoNowhere));
        }

        (await TxRowsOfAsync(stack, spaceA.Tenant)).Should().Equal(rowsOfABefore, "space A's rows, last editor and versions are unchanged");
        (await TxRowsOfAsync(stack, spaceB.Tenant)).Should().Equal(rowsOfBBefore, "space B's adjustment did not move");
        (await TxBalanceAsync(stack, spaceA, accountA)).Should().Be(balanceABefore);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore, "no audit record is written");
        (await stack.QueryAsync(
            "SELECT id::text || '|' || opening_balance_minor::text || '|' || opening_date::text || '|' || lock_version::text FROM ledger.accounts ORDER BY id"))
            .Should().Equal(accountsBefore, "no opening balance, date or lock counter changed");
    }

    // ---- Story 3, A17, G3 M394-03: the kind is fixed, one edit route per kind, no path assumes a payee ----

    // Story 3 "An adjustment can be edited, deleted and undone, and keeps its kind", A17, A18, M394-03 (a), (b), (d): a kind, payee or note member is body_invalid; the ordinary edit
    // on an adjustment and the adjustment edit on an ordinary transaction are 409 transaction_kind_mismatch with nothing changed; a move keeps the kind; delete, extension, undo and
    // the list answer 2xx with kind balanceAdjustment, payee null, note null; each successful write has one audit record with the transaction id.
    [Fact]
    public async Task An_adjustment_keeps_its_kind_over_the_wire_and_no_request_can_change_it()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var eur = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var jpy = await CreateAsync(stack, space, "Yen", OpeningCreate("Yen", "JPY", 500000, "2026-12-01"));
        var (id, version) = await AdjSetAsync(stack, space, eur, 120000, 100000);
        var (ordinaryId, ordinaryVersion) = await TxAddAsync(stack, space, eur, "2026-12-05", "spending", 4550);

        // A kind, payee or note member is refused by the schema on every edit and add route.
        var valid = AdjEditBody(version, eur, "2026-12-05", "income", 5000, "EUR");
        foreach (var extra in new[] { "\"kind\":\"ordinary\"", "\"payee\":\"Spy\"", "\"note\":\"x\"" })
        {
            using var refused = await AdjPutAsync(stack, space, id, valid[..^1] + "," + extra + "}");
            await AssertProblemCodeAsync(refused, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        using (var addWithKind = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxRaw(eur, extra: "\"kind\":\"balanceAdjustment\"")))
        {
            await AssertProblemCodeAsync(addWithKind, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        using (var editWithKind = await TxPutAsync(stack, space, ordinaryId, TxRaw(eur, TxQuote(ordinaryVersion), extra: "\"kind\":\"balanceAdjustment\"")))
        {
            await AssertProblemCodeAsync(editWithKind, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        // The wrong route for the stored kind is 409, nothing changes, no payee is created, no audit record is written.
        var auditBefore = await TxAuditCountAsync(stack);
        var rowsBefore = await TxRowsOfAsync(stack, space.Tenant);
        var payeesBefore = await stack.CountAsync("SELECT count(*) FROM ledger.payees");
        using (var ordinaryOnAdjustment = await TxPutAsync(
            stack, space, id, TxEditBody(version, eur, "2026-12-05", "spending", 5000, "EUR", "Spy")))
        {
            await AssertProblemCodeAsync(ordinaryOnAdjustment, HttpStatusCode.Conflict, "ledger.transaction_kind_mismatch");
        }

        using (var adjustmentOnOrdinary = await AdjPutAsync(
            stack, space, ordinaryId, AdjEditBody(ordinaryVersion, eur, "2026-12-05", "income", 6000, "EUR")))
        {
            await AssertProblemCodeAsync(adjustmentOnOrdinary, HttpStatusCode.Conflict, "ledger.transaction_kind_mismatch");
        }

        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(rowsBefore);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        (await stack.CountAsync("SELECT count(*) FROM ledger.payees")).Should().Be(payeesBefore, "the payee 'Spy' was not created");
        using (var ordinary = await TxGetAsync(stack, space, ordinaryId))
        {
            ordinary.RootElement.GetProperty("kind").GetString().Should().Be("ordinary");
            ordinary.RootElement.GetProperty("payee").GetString().Should().Be("Albert Heijn");
        }

        // An edit, then a move into the yen account (the amount restated in the destination's currency): the kind stays.
        using (var edited = await AdjPutAsync(stack, space, id, valid))
        {
            edited.StatusCode.Should().Be(HttpStatusCode.OK);
            using var editedBody = await JsonAsync(edited);
            editedBody.RootElement.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
            editedBody.RootElement.GetProperty("payee").ValueKind.Should().Be(JsonValueKind.Null);
            editedBody.RootElement.GetProperty("note").ValueKind.Should().Be(JsonValueKind.Null);
            editedBody.RootElement.GetProperty("version").GetString().Should().Be("2");
            version = editedBody.RootElement.GetProperty("version").GetString()!;
        }

        using (var moved = await AdjPutAsync(stack, space, id, AdjEditBody(version, jpy, "2026-12-05", "income", 3000, "JPY")))
        {
            moved.StatusCode.Should().Be(HttpStatusCode.OK);
            using var movedBody = await JsonAsync(moved);
            movedBody.RootElement.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
            movedBody.RootElement.GetProperty("accountId").GetGuid().ToString("D").Should().Be(jpy);
            TxAssertMoney(movedBody.RootElement.GetProperty("amount"), 3000, "JPY");
        }

        // Delete, extension and undo of an adjustment: no path assumes a payee, so none is a 500.
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        using (var extended = await TxExtendAsync(stack, space, id))
        {
            extended.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var undone = await TxUndoAsync(stack, space, id))
        {
            undone.StatusCode.Should().Be(HttpStatusCode.OK);
            using var undoneBody = await JsonAsync(undone);
            undoneBody.RootElement.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
            undoneBody.RootElement.GetProperty("payee").ValueKind.Should().Be(JsonValueKind.Null);
            undoneBody.RootElement.GetProperty("note").ValueKind.Should().Be(JsonValueKind.Null);
        }

        using (var read = await TxGetAsync(stack, space, id))
        {
            read.RootElement.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
        }

        using (var list = await TxListAsync(stack, space, jpy))
        {
            var line = list.RootElement.GetProperty("items").EnumerateArray().Single();
            line.GetProperty("kind").GetString().Should().Be("balanceAdjustment");
            line.GetProperty("payee").ValueKind.Should().Be(JsonValueKind.Null);
        }

        (await stack.ScalarAsync($"SELECT kind || '|' || coalesce(payee_id::text, '-') FROM ledger.transactions WHERE id = '{id}'"))
            .Should().Be("balance_adjustment|-");

        // One #413 audit record per successful write after the set: update, update (the move), delete, undo_extend, undo; the subject is the transaction id.
        (await stack.QueryAsync(
            $"SELECT action || '|' || subject_id::text FROM audit.audit_records WHERE subject_id = '{id}' ORDER BY id"))
            .Should().Equal(
                $"ledger.transaction.balance_adjustment_create|{id}",
                $"ledger.transaction.update|{id}",
                $"ledger.transaction.update|{id}",
                $"ledger.transaction.delete|{id}",
                $"ledger.transaction.undo_extend|{id}",
                $"ledger.transaction.undo|{id}");
    }

    // ---- Story 5 and NFR-394-a: parallel writes (the HTTP half) ----

    // NFR-394-a, HTTP half (one round): 12 set-balance writes with the balance their caller just read (half stale on purpose) beside 6 adds: no 5xx, every refusal is a
    // stable 409, the balance in every 201 equals the new balance that request sent, and the balance read afterwards is the opening balance plus the live signed sum.
    [Fact]
    public async Task Parallel_set_balances_beside_adds_through_the_real_host_never_return_a_5xx_and_the_answer_balance_is_exact()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var sets = Enumerable.Range(0, 12).Select(async k =>
        {
            await go.Task;
            var seen = await TxBalanceAsync(stack, space, accountId);
            var next = seen + 1000 + k;
            using var response = await AdjPostAsync(stack, space, accountId, AdjBody(next, k % 2 == 0 ? seen : seen - 1));
            var text = await TxTextAsync(response);
            using var document = JsonDocument.Parse(text);
            return (Status: response.StatusCode, Next: next, Text: text,
                Answer: response.StatusCode == HttpStatusCode.Created ? document.RootElement.GetProperty("balance").GetProperty("amountMinor").GetInt64() : (long?)null,
                Code: response.StatusCode == HttpStatusCode.Created ? null : document.RootElement.GetProperty("code").GetString());
        }).ToList();
        var adds = Enumerable.Range(0, 6).Select(async k =>
        {
            await go.Task;
            using var response = await stack.SendAsync(
                HttpMethod.Post, Txs, space.Owner, space.Tenant,
                TxBody(accountId, "2026-12-05", k % 2 == 0 ? "income" : "spending", 700 + k, "EUR", "Race payee"));
            return response.StatusCode;
        }).ToList();
        go.SetResult();
        var setResults = await Task.WhenAll(sets);
        var addResults = await Task.WhenAll(adds);

        addResults.Should().OnlyContain(status => status == HttpStatusCode.Created, "an add is never refused or a 5xx");
        setResults.Should().OnlyContain(r => r.Status == HttpStatusCode.Created || r.Status == HttpStatusCode.Conflict, "no 5xx, no other status");
        setResults.Where(r => r.Status == HttpStatusCode.Conflict).Select(r => r.Code).Should().OnlyContain(
            code => code == "ledger.balance_changed" || code == "ledger.balance_unchanged" || code == "ledger.balance_out_of_range");
        setResults.Where(r => r.Status == HttpStatusCode.Created).Should().OnlyContain(r => r.Answer == r.Next, "the answer's balance equals the new balance that request sent");
        var created = setResults.Count(r => r.Status == HttpStatusCode.Created);
        (await stack.CountAsync("SELECT count(*) FROM ledger.transactions WHERE kind = 'balance_adjustment'")).Should().Be(created);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records WHERE action = 'ledger.transaction.balance_adjustment_create'")).Should().Be(created);
        (await stack.CountAsync("SELECT count(*) FROM audit.audit_records WHERE action = 'ledger.transaction.create'")).Should().Be(6);
        var expected = await stack.CountAsync(
            "SELECT a.opening_balance_minor + COALESCE((SELECT sum(t.amount_minor) FROM ledger.transactions t WHERE t.account_id = a.id " +
            "AND t.deleted_at IS NULL AND t.occurred_on >= a.opening_date), 0) FROM ledger.accounts a");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(expected);
    }

    // ---- NFR-99, G3 M394-04 (e): the content canaries ----

    // The new balance, the expected balance and the difference (distinctive decimal strings) never reach a log record (message, state, scopes, exception text), a span (name,
    // tags, events), a metric tag or a problem body of the set-balance route, on the success path, every refusal and two failure paths: a failing audit append and a forced
    // check-constraint violation (EF Core's own error records, with the error detail forced off).
    [Fact]
    public async Task The_new_balance_the_expected_balance_and_the_difference_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body()
    {
        const string NewCanary = "918273645";
        const string ExpectedCanary = "555444333";
        const string DifferenceCanary = "362829312";
        const string ViolatingDifference = "777000111";
        const string ViolatingNew = "1332444444";
        const string NameCanary = "CANARY-ACCOUNT-8d1f";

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
        var space = Space.New();
        var foreignSpace = Space.New();
        var accountId = await CreateAsync(stack, space, NameCanary, OpeningCreate(NameCanary, "EUR", 555444333, "2026-12-01"));
        await stack.ProvisionAsync(foreignSpace);
        var people = await stack.QueryAsync($"SELECT person_id::text FROM tenancy.memberships WHERE tenant_id = '{space.Tenant}'");
        people.Should().ContainSingle();
        var personIds = new[] { people[0], people[0].Replace("-", string.Empty, StringComparison.Ordinal) };

        // A check constraint (not validated, so it only meets new rows) that refuses the violating difference: Postgres' error detail for it would carry the failing row.
        await stack.QueryAsync($"ALTER TABLE ledger.transactions ADD CONSTRAINT ck_canary_amount CHECK (amount_minor <> {ViolatingDifference}) NOT VALID");
        using var telemetry = new Telemetry();

        var problems = new List<string>();
        var statuses = new List<HttpStatusCode>();

        async Task<string> SendAsync(HttpMethod method, string path, Space who, string? body = null)
        {
            using var response = await stack.SendAsync(method, path, who.Owner, who.Tenant, body);
            var text = await TxTextAsync(response);
            var headerText = string.Join('\n', response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));
            statuses.Add(response.StatusCode);
            problems.Add(headerText);
            if ((int)response.StatusCode >= 400)
            {
                problems.Add(text);
            }

            return text;
        }

        var setPath = $"{Accounts}/{accountId}/balance-adjustments";

        // Failure path 1: the forced check violation (the insert fails, the host answers a generic 500).
        await SendAsync(HttpMethod.Post, setPath, space, AdjBody(1332444444, 555444333));

        // Failure path 2: the audit append fails after the real append.
        faults.Armed = true;
        await SendAsync(HttpMethod.Post, setPath, space, AdjBody(918273645, 555444333));
        faults.Armed = false;

        // The success path, then every refusal with the canaries in the body.
        var created = await SendAsync(HttpMethod.Post, setPath, space, AdjBody(918273645, 555444333));
        using var createdBody = JsonDocument.Parse(created);
        var id = createdBody.RootElement.GetProperty("transaction").GetProperty("id").GetGuid().ToString("D");
        var version = createdBody.RootElement.GetProperty("transaction").GetProperty("version").GetString()!;
        await SendAsync(HttpMethod.Post, setPath, space, AdjBody(918273646, 555444333));
        await SendAsync(HttpMethod.Post, setPath, space, AdjBody(918273645, 918273645));
        await SendAsync(HttpMethod.Post, setPath, space, AdjBody(918273645, 918273645, "USD"));
        await SendAsync(HttpMethod.Post, setPath, space, AdjBody(918273645, 918273645, "eur"));
        await SendAsync(HttpMethod.Post, setPath, space, AdjBody(AdjMax + 1, 555444333));
        await SendAsync(HttpMethod.Post, setPath, foreignSpace, AdjBody(918273645, 555444333));
        await SendAsync(HttpMethod.Put, $"{Txs}/{id}/balance-adjustment", foreignSpace, AdjEditBody(version, accountId, "2026-12-05", "income", 918273645, "EUR"));
        await SendAsync(HttpMethod.Put, $"{Txs}/{id}/balance-adjustment", space, AdjEditBody("999", accountId, "2026-12-05", "income", 918273645, "EUR"));
        await SendAsync(HttpMethod.Put, $"{Txs}/{id}/balance-adjustment", space, AdjEditBody(version, accountId, "2026-12-05", "income", 218273645, "EUR"));

        // The scan is not vacuous: the paths ran and the capture saw them.
        statuses.Should().Contain([
            HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.NotFound, HttpStatusCode.InternalServerError]);
        statuses.Count(s => (int)s >= 500).Should().Be(2, "the forced check violation and the failing audit append");
        logs.Records.Should().Contain(r => r.Category.Contains("Ledger", StringComparison.Ordinal), "the Ledger's own log lines were captured");
        logs.Records.Should().Contain(r => r.ExceptionText != null, "the exception handler's log of a 500 was captured");
        logs.Records.Should().Contain(
            r => r.Category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) && r.ExceptionText != null,
            "EF Core's own error record of the forced check violation was captured");
        telemetry.Values.Should().Contain("decisya.ledger.operation=balance_adjustment_create");
        telemetry.Values.Should().Contain(v => v.StartsWith("Ledger.", StringComparison.Ordinal), "the module's spans were captured");

        foreach (var canary in new[] { NewCanary, ExpectedCanary, DifferenceCanary, ViolatingDifference, ViolatingNew, "918273646", "218273645", NameCanary })
        {
            problems.Should().NotContain(s => s.Contains(canary, StringComparison.Ordinal), $"no refusal or failure body, and no header, may contain {canary}");
            logs.Records.Should().NotContain(r => r.Contains(canary), $"no log record (message, state, scopes, exception) may contain {canary}");
            telemetry.Values.Should().NotContain(v => v.Contains(canary, StringComparison.Ordinal), $"no span name, tag or event and no metric tag may contain {canary}");
        }

        foreach (var person in personIds)
        {
            problems.Should().NotContain(s => s.Contains(person, StringComparison.OrdinalIgnoreCase), "no response header or problem body holds the person id");
            logs.Records.Should().NotContain(r => r.Contains(person.ToLowerInvariant()) || r.Contains(person.ToUpperInvariant()), "no log record holds the person id");
            telemetry.Values.Should().NotContain(v => v.Contains(person, StringComparison.OrdinalIgnoreCase), "no span, event or metric tag holds the person id");
        }

        // The request counter's tags are exactly the three bounded ones, and no metric tag carries an id.
        var requests = telemetry.MetricPoints.Where(p => p.Meter == "Decisya.Ledger" && p.Instrument == "decisya.ledger.requests").ToList();
        requests.Should().Contain(p => p.Tags["decisya.ledger.operation"] == "balance_adjustment_create" && p.Tags["decisya.ledger.reason"] == "balance_changed");
        requests.Should().Contain(p => p.Tags["decisya.ledger.operation"] == "balance_adjustment_create" && p.Tags["decisya.ledger.reason"] == "balance_unchanged");
        requests.Should().Contain(p => p.Tags["decisya.ledger.operation"] == "transaction_update" && p.Tags["decisya.ledger.reason"] == "transaction_changed");
        foreach (var point in requests)
        {
            point.Tags.Keys.Should().BeEquivalentTo(["decisya.ledger.operation", "result", "decisya.ledger.reason"]);
        }

        telemetry.MetricPoints.SelectMany(p => p.Tags.Values).Should().NotContain(
            v => v.Contains(id, StringComparison.OrdinalIgnoreCase) || v.Contains(space.Tenant, StringComparison.OrdinalIgnoreCase) || v.Contains(accountId, StringComparison.OrdinalIgnoreCase),
            "no metric tag of any meter carries a transaction id, an account id or the tenant id");
    }
}
