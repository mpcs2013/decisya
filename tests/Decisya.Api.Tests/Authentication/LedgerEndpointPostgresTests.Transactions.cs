using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #413, G5 pass B2b (the same class as the #341 and #393 tests, so it shares their real host, database and helpers): the
/// HTTP-level Gherkin scenarios of Stories 1 to 7 of <c>docs/requirements/413-ledger-transactions.md</c> and the G3 MUSTs
/// M413-01, M413-04 and M413-05 over the real <c>Decisya.Api</c> host (Production environment, real JWT validation, real tenancy,
/// entitlement and membership gates, the real endpoints, handlers and audit writer) and a real, fully migrated Postgres database,
/// with a fixed NodaTime clock (2026-12-07 12:00 UTC) injected as <c>IClock</c>. The antiforgery refusal lives at the BFF
/// (<c>Decisya.Bff.Tests.LedgerApiAntiforgeryTests</c>). The class runs in a collection that does not run in parallel with other
/// classes: the canary test fires 16 requests at once and every test holds a bounded pool (24), which the shared test server's
/// 100 connections would not stand beside the other Api classes. Test names follow the Gherkin scenario titles.
/// </summary>
[Collection(LedgerHttpHeavyGroup.Name)]
public sealed partial class LedgerEndpointPostgresTests
{
    private const string Txs = "/api/ledger/transactions";
    private const string TxConfirmHeader = "Decisya-Confirm";
    private const string TxOkAmount = """{"amountMinor":100,"currency":"EUR"}""";
    private const string UndoKey = "Ledger:UndoMaxExtensions";

    private static readonly string[] TxActorValues = ["you", "member", "formerMember"];

    private static readonly Dictionary<string, string> TxConfirmed = new() { [TxConfirmHeader] = "delete" };

    // ---- helpers ----

    private static string TxBody(
        string accountId, string date, string direction, long minor, string currency, string payee, string? note = null) =>
        JsonSerializer.Serialize(new { accountId, date, direction, amount = new { amountMinor = minor, currency }, payee, note });

    private static string TxEditBody(
        string version, string accountId, string date, string direction, long minor, string currency, string payee, string? note = null) =>
        JsonSerializer.Serialize(new
        {
            version,
            accountId,
            date,
            direction,
            amount = new { amountMinor = minor, currency },
            payee,
            note,
            categoryId = (string?)null,
            subcategoryId = (string?)null,
        });

    private static string TxQuote(string text) => "\"" + text + "\"";

    /// <summary>
    /// A hand-built request body: every member is a raw JSON fragment, <see langword="null"/> omits the member. A
    /// <paramref name="version"/> makes it an edit (and an absent note then reads <c>null</c>, as an edit needs every member).
    /// </summary>
    private static string TxRaw(
        string accountId,
        string? version = null,
        string? date = "\"2026-12-05\"",
        string? direction = "\"spending\"",
        string? amount = TxOkAmount,
        string? payee = "\"Payee\"",
        string? note = null,
        string? extra = null)
    {
        var parts = new List<string>();
        if (version is not null)
        {
            parts.Add("\"version\":" + version);
        }

        parts.Add("\"accountId\":\"" + accountId + "\"");
        if (date is not null)
        {
            parts.Add("\"date\":" + date);
        }

        if (direction is not null)
        {
            parts.Add("\"direction\":" + direction);
        }

        if (amount is not null)
        {
            parts.Add("\"amount\":" + amount);
        }

        if (payee is not null)
        {
            parts.Add("\"payee\":" + payee);
        }

        if (note is not null)
        {
            parts.Add("\"note\":" + note);
        }
        else if (version is not null)
        {
            parts.Add("\"note\":null");
        }

        // #460 (G2 D9): an edit carries both choice members, null allowed; a create leaves them out.
        if (version is not null && extra?.Contains("categoryId", StringComparison.OrdinalIgnoreCase) != true)
        {
            parts.Add("\"categoryId\":null");
            parts.Add("\"subcategoryId\":null");
        }

        if (extra is not null)
        {
            parts.Add(extra);
        }

        return "{" + string.Join(",", parts) + "}";
    }

    private static async Task<string> TxTextAsync(HttpResponseMessage response) =>
        await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    private static async Task<(string Id, string Version)> TxAddAsync(
        Stack stack,
        Space space,
        string accountId,
        string date,
        string direction,
        long minor,
        string currency = "EUR",
        string payee = "Albert Heijn",
        string? note = null,
        string? subject = null)
    {
        using var response = await stack.SendAsync(
            HttpMethod.Post, Txs, subject ?? space.Owner, space.Tenant, TxBody(accountId, date, direction, minor, currency, payee, note));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        return (body.RootElement.GetProperty("id").GetGuid().ToString("D"), body.RootElement.GetProperty("version").GetString()!);
    }

    private static async Task<JsonDocument> TxGetAsync(Stack stack, Space space, string id, string? subject = null)
    {
        using var response = await stack.SendAsync(HttpMethod.Get, $"{Txs}/{id}", subject ?? space.Owner, space.Tenant);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await JsonAsync(response);
    }

    private static Task<HttpResponseMessage> TxPutAsync(Stack stack, Space space, string id, string body, string? subject = null) =>
        stack.SendAsync(HttpMethod.Put, $"{Txs}/{id}", subject ?? space.Owner, space.Tenant, body);

    /// <summary>An edit that must succeed; returns the new version.</summary>
    private static async Task<string> TxEditOkAsync(
        Stack stack,
        Space space,
        string id,
        string version,
        string accountId,
        string date,
        string direction,
        long minor,
        string currency,
        string payee,
        string? note,
        string? subject = null)
    {
        using var response = await TxPutAsync(
            stack, space, id, TxEditBody(version, accountId, date, direction, minor, currency, payee, note), subject);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        return body.RootElement.GetProperty("version").GetString()!;
    }

    private static async Task<JsonDocument> TxDeleteAsync(Stack stack, Space space, string id, string? subject = null)
    {
        using var response = await stack.SendAsync(
            HttpMethod.Delete, $"{Txs}/{id}", subject ?? space.Owner, space.Tenant, null, headers: TxConfirmed);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await JsonAsync(response);
    }

    private static Task<HttpResponseMessage> TxUndoAsync(Stack stack, Space space, string id) =>
        stack.SendAsync(HttpMethod.Post, $"{Txs}/{id}/undo", space.Owner, space.Tenant);

    private static Task<HttpResponseMessage> TxExtendAsync(Stack stack, Space space, string id) =>
        stack.SendAsync(HttpMethod.Post, $"{Txs}/{id}/undo-extension", space.Owner, space.Tenant);

    private static async Task<JsonDocument> TxListAsync(
        Stack stack, Space space, string accountId, string query = "", string? subject = null)
    {
        using var response = await stack.SendAsync(
            HttpMethod.Get, $"{Accounts}/{accountId}/transactions{query}", subject ?? space.Owner, space.Tenant);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await JsonAsync(response);
    }

    private static async Task<long> TxBalanceAsync(Stack stack, Space space, string accountId)
    {
        using var response = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{accountId}", space.Owner, space.Tenant);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        return body.RootElement.GetProperty("balance").GetProperty("amountMinor").GetInt64();
    }

    private static async Task<bool> TxCurrencyLockedAsync(Stack stack, Space space, string accountId)
    {
        using var response = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{accountId}", space.Owner, space.Tenant);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        return body.RootElement.GetProperty("currencyLocked").GetBoolean();
    }

    private static async Task<long> TxAuditCountAsync(Stack stack) =>
        await stack.CountAsync("SELECT count(*) FROM audit.audit_records");

    private static async Task<long> TxRowCountAsync(Stack stack) =>
        await stack.CountAsync("SELECT count(*) FROM ledger.transactions");

    private static void TxAssertMoney(JsonElement money, long minor, string currency)
    {
        money.GetProperty("amountMinor").GetInt64().Should().Be(minor);
        money.GetProperty("currency").GetString().Should().Be(currency);
    }

    /// <summary>Status, content type, cache header and every member except the per-request trace id, so two refusals can be compared.</summary>
    private static async Task<string> TxShapeAsync(HttpResponseMessage response)
    {
        var text = await TxTextAsync(response);
        using var body = JsonDocument.Parse(text);
        body.RootElement.TryGetProperty("traceId", out _).Should().BeTrue("every problem body carries the trace id");
        var members = body.RootElement.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .Select(p => $"{p.Name}={p.Value.GetRawText()}");
        return $"{(int)response.StatusCode}|{response.Content.Headers.ContentType}|{response.Headers.CacheControl?.NoStore}|{string.Join(",", members)}";
    }

    private static string TxCursor(string date, string ticks, string id) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{date}|{ticks}|{id}"));

    private async Task<HttpResponseMessage> TxSendDeleteAsync(Stack stack, Space space, string id, IReadOnlyList<string>? confirm)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{Txs}/{id}");
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", _issuer.IssueAccessToken(space.Owner, DecisyaTestTokens.Tenant(space.Tenant)));
        if (confirm is not null)
        {
            request.Headers.TryAddWithoutValidation(TxConfirmHeader, confirm);
        }

        return await stack.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<List<string>> TxRowsOfAsync(Stack stack, string tenant) =>
        await stack.QueryAsync(
            "SELECT id::text || '|' || account_id::text || '|' || amount_minor::text || '|' || version::text || '|' || last_edited_by::text"
            + " || '|' || coalesce(deleted_at::text, '-') || '|' || coalesce(undo_until::text, '-') || '|' || undo_extensions::text"
            + $" FROM ledger.transactions WHERE tenant_id = '{tenant}' ORDER BY id");

    // ---- Story 1: add a transaction (AC-04-1) ----

    // Story 1, Scenario Outline "An owner or a member adds a transaction" (R-413-7: transaction writes carry no owner policy).
    [Theory]
    [InlineData("owner")]
    [InlineData("member")]
    public async Task An_owner_or_a_member_adds_a_transaction(string role)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        await stack.SeedMemberAsync(space);
        var who = role == "owner" ? space.Owner : space.Member;
        var auditBefore = await TxAuditCountAsync(stack);

        using var response = await stack.SendAsync(
            HttpMethod.Post, Txs, who, space.Tenant, TxBody(accountId, "2026-12-10", "spending", 4550, "EUR", "Albert Heijn", "weekly shop"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var body = await JsonAsync(response);
        var root = body.RootElement;
        var id = root.GetProperty("id").GetGuid();
        response.Headers.Location!.OriginalString.Should().Be($"/api/ledger/transactions/{id:D}");
        root.GetProperty("accountId").GetGuid().ToString("D").Should().Be(accountId);
        root.GetProperty("date").GetString().Should().Be("2026-12-10");
        root.GetProperty("direction").GetString().Should().Be("spending");
        TxAssertMoney(root.GetProperty("amount"), 4550, "EUR");
        root.GetProperty("payee").GetString().Should().Be("Albert Heijn");
        root.GetProperty("note").GetString().Should().Be("weekly shop");
        root.GetProperty("createdBy").GetString().Should().Be("you");
        root.GetProperty("lastEditedBy").GetString().Should().Be("you");
        root.GetProperty("version").GetString().Should().Be("1");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(95450);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
        (await stack.ScalarAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id DESC LIMIT 1"))
            .Should().Be($"ledger.transaction.create|{id:D}");
    }

    // Story 1, "Income adds and spending subtracts".
    [Fact]
    public async Task Income_adds_and_spending_subtracts()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");

        await TxAddAsync(stack, space, accountId, "2026-12-05", "income", 250000);
        await TxAddAsync(stack, space, accountId, "2026-12-06", "spending", 4550);

        (await TxBalanceAsync(stack, space, accountId)).Should().Be(245450);
    }

    // Story 1, Scenario Outline "The opening anchor decides what moves the balance" (also: a transaction before the anchor counts as one for the lock and the deletion).
    [Theory]
    [InlineData("2026-11-30", 100000L)]
    [InlineData("2026-12-01", 95450L)]
    [InlineData("2026-12-02", 95450L)]
    public async Task The_opening_anchor_decides_what_moves_the_balance(string date, long balance)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));

        await TxAddAsync(stack, space, accountId, date, "spending", 4550);

        (await TxBalanceAsync(stack, space, accountId)).Should().Be(balance);
        (await TxRowCountAsync(stack)).Should().Be(1);
        using var delete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{accountId}", space.Owner, space.Tenant);
        await AssertProblemCodeAsync(delete, HttpStatusCode.Conflict, "ledger.account_has_transactions");
    }

    // Story 1, Scenario Outline "The currency is the account's, in its own exponent" and "A matching currency is accepted".
    [Theory]
    [InlineData("JPY", 5000L)]
    [InlineData("EUR", 1250L)]
    [InlineData("KWD", 12345L)]
    public async Task The_currency_is_the_accounts_in_its_own_exponent(string currency, long minor)
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", $$"""{"name":"Everyday","currency":"{{currency}}"}""");

        using var response = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxBody(accountId, "2026-12-05", "spending", minor, currency, "Payee"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        using var body = await JsonAsync(response);
        TxAssertMoney(body.RootElement.GetProperty("amount"), minor, currency);
        using var list = await TxListAsync(stack, space, accountId);
        TxAssertMoney(list.RootElement.GetProperty("items").EnumerateArray().Single().GetProperty("amount"), minor, currency);
        TxAssertMoney(list.RootElement.GetProperty("balance"), -minor, currency);
    }

    // Story 1, "A currency other than the account's is refused [Q-2 B]" (and a top-level currency member is a schema error).
    [Fact]
    public async Task A_currency_other_than_the_accounts_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var auditBefore = await TxAuditCountAsync(stack);

        using var mismatch = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxBody(accountId, "2026-12-05", "spending", 5000, "JPY", "Payee"));
        using var topLevel = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxRaw(accountId, extra: "\"currency\":\"EUR\""));
        using var accountCurrency = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxRaw(accountId, extra: "\"accountCurrency\":\"EUR\""));

        await AssertProblemCodeAsync(mismatch, HttpStatusCode.BadRequest, "ledger.currency_mismatch");
        await AssertProblemCodeAsync(topLevel, HttpStatusCode.BadRequest, "ledger.body_invalid");
        await AssertProblemCodeAsync(accountCurrency, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await TxRowCountAsync(stack)).Should().Be(0);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    // Story 1, "Adding locks the account's currency" (over HTTP: the lock, the correction and the account deletion).
    [Fact]
    public async Task Adding_locks_the_accounts_currency()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        (await TxCurrencyLockedAsync(stack, space, accountId)).Should().BeFalse();

        await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 100);

        (await TxCurrencyLockedAsync(stack, space, accountId)).Should().BeTrue();
        using var currency = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{accountId}/currency", space.Owner, space.Tenant, """{"currency":"JPY","openingBalance":null,"openingDate":null}""");
        await AssertProblemCodeAsync(currency, HttpStatusCode.Conflict, "ledger.currency_locked");
        using var correction = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{accountId}/opening-balance", space.Owner, space.Tenant, Correction(5, "EUR", "2026-12-01"));
        await AssertProblemCodeAsync(correction, HttpStatusCode.Conflict, "ledger.account_has_transactions");
        using var delete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{accountId}", space.Owner, space.Tenant);
        await AssertProblemCodeAsync(delete, HttpStatusCode.Conflict, "ledger.account_has_transactions");
    }

    // ---- Story 2: the server validates every field (AC-04-2; M413-05 (a)) ----

    /// <summary>The refused inputs of Story 2's outline as (name, body for an account and an optional version fragment, code).</summary>
    private static List<(string Name, Func<string, string?, string> Build, string Code)> TxInvalidCases()
    {
        var cases = new List<(string Name, Func<string, string?, string> Build, string Code)>();

        void Add(string name, string code, Func<string, string?, string> build) => cases.Add((name, build, code));

        Add("an amount of 0", "ledger.amount_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":0,"currency":"EUR"}"""));
        Add("a negative amount", "ledger.amount_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":-5,"currency":"EUR"}"""));
        Add("an amount of 2^53", "ledger.amount_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":9007199254740992,"currency":"EUR"}"""));
        Add("an amount of 12.5", "ledger.body_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":12.5,"currency":"EUR"}"""));
        Add("an amount of 1e3", "ledger.body_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":1e3,"currency":"EUR"}"""));
        Add("an amount of \"4550\"", "ledger.body_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":"4550","currency":"EUR"}"""));
        Add("an amount above the 64-bit range", "ledger.body_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":9223372036854775808,"currency":"EUR"}"""));
        Add("an amount without a currency", "ledger.body_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":100}"""));
        Add("a null amount", "ledger.body_invalid", (a, v) => TxRaw(a, v, amount: "null"));
        Add("a lower-case currency", "ledger.currency_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":100,"currency":"eur"}"""));
        Add("an unknown currency", "ledger.currency_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":100,"currency":"XXX"}"""));
        Add("a malformed currency", "ledger.currency_invalid", (a, v) => TxRaw(a, v, amount: """{"amountMinor":100,"currency":"EURO"}"""));
        Add("an amount currency different from the account's", "ledger.currency_mismatch", (a, v) => TxRaw(a, v, amount: """{"amountMinor":100,"currency":"JPY"}"""));
        Add("a direction other than income or spending", "ledger.direction_invalid", (a, v) => TxRaw(a, v, direction: TxQuote("transfer")));
        Add("a direction that is a number", "ledger.body_invalid", (a, v) => TxRaw(a, v, direction: "5"));
        Add("a null direction", "ledger.body_invalid", (a, v) => TxRaw(a, v, direction: "null"));
        Add("a missing direction", "ledger.body_invalid", (a, v) => TxRaw(a, v, direction: null));
        Add("the date 2026-02-30", "ledger.transaction_date_invalid", (a, v) => TxRaw(a, v, date: TxQuote("2026-02-30")));
        Add("the date 10/12/2026", "ledger.transaction_date_invalid", (a, v) => TxRaw(a, v, date: TxQuote("10/12/2026")));
        Add("a date before 1990-01-01", "ledger.transaction_date_invalid", (a, v) => TxRaw(a, v, date: TxQuote("1989-12-31")));
        Add("a date 366 days after the server's date", "ledger.transaction_date_invalid", (a, v) => TxRaw(a, v, date: TxQuote(Ahead(366))));
        Add("a date that is a number", "ledger.body_invalid", (a, v) => TxRaw(a, v, date: "20261205"));
        Add("a missing date", "ledger.body_invalid", (a, v) => TxRaw(a, v, date: null));
        Add("a missing payee", "ledger.body_invalid", (a, v) => TxRaw(a, v, payee: null));
        Add("a null payee", "ledger.body_invalid", (a, v) => TxRaw(a, v, payee: "null"));
        Add("an empty payee", "ledger.payee_invalid", (a, v) => TxRaw(a, v, payee: TxQuote(string.Empty)));
        Add("a payee of only spaces", "ledger.payee_invalid", (a, v) => TxRaw(a, v, payee: TxQuote("   ")));
        Add("a payee of 81 characters", "ledger.payee_invalid", (a, v) => TxRaw(a, v, payee: TxQuote(new string('p', 81))));
        Add("a payee with a control character", "ledger.payee_invalid", (a, v) => TxRaw(a, v, payee: TxQuote("a\\u0001b")));
        Add("a payee with a lone surrogate", "ledger.body_invalid", (a, v) => TxRaw(a, v, payee: TxQuote("\\ud800")));
        Add("a note of 501 characters", "ledger.note_invalid", (a, v) => TxRaw(a, v, note: TxQuote(new string('n', 501))));
        Add("a note with a control character", "ledger.note_invalid", (a, v) => TxRaw(a, v, note: TxQuote("a\\u0001b")));
        Add("a creator member", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"createdBy\":\"you\""));
        Add("a last-editor member", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"lastEditedBy\":\"you\""));
        Add("a tenant member", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"tenantId\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\""));
        Add("a person id member", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"personId\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\""));
        Add("an email member", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"email\":\"a@example.com\""));
        Add("an id member", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"id\":\"7c9e6679-7425-40de-944b-e07fc1f90ae7\""));
        Add("a top-level currency", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"currency\":\"EUR\""));
        Add("a duplicated member", "ledger.body_invalid", (a, v) => TxRaw(a, v, extra: "\"payee\":\"dup\""));
        Add("an account id that is not a uuid", "ledger.body_invalid", (_, v) => TxRaw("not-a-guid", v));
        Add("the empty uuid as account id", "ledger.body_invalid", (_, v) => TxRaw(Guid.Empty.ToString("D"), v));
        Add("a body that is not JSON", "ledger.body_invalid", (_, _) => "not json");
        Add("a JSON array", "ledger.body_invalid", (_, _) => "[]");
        Add("a JSON null", "ledger.body_invalid", (_, _) => "null");
        Add("a body above 8 KiB", "ledger.body_invalid", (a, v) => TxRaw(a, v, note: TxQuote(new string('n', 9000))));
        return cases;
    }

    // Story 2, Scenario Outline "Invalid input is refused with a generic validation error" and Story 3, "The same schema as Story 2 applies to an edit"
    // (M413-05 (a): every input is bounded before a query; the problem body carries only the code).
    [Fact]
    public async Task Invalid_input_is_refused_with_a_generic_validation_error_for_an_add_and_for_an_edit()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550, payee: "Albert Heijn", note: "weekly shop");
        var auditBefore = await TxAuditCountAsync(stack);
        var before = await TxRowsOfAsync(stack, space.Tenant);
        var texts = new List<string>();

        foreach (var (name, build, code) in TxInvalidCases())
        {
            using var add = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, build(accountId, null));
            var addText = await TxTextAsync(add);
            add.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"add with {name}");
            using var addProblem = JsonDocument.Parse(addText);
            addProblem.RootElement.GetProperty("code").GetString().Should().Be(code, $"add with {name}");
            addProblem.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"], $"add with {name}");
            texts.Add(addText);

            using var edit = await TxPutAsync(stack, space, id, build(accountId, TxQuote(version)));
            var editText = await TxTextAsync(edit);
            edit.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"edit with {name}");
            using var editProblem = JsonDocument.Parse(editText);
            editProblem.RootElement.GetProperty("code").GetString().Should().Be(code, $"edit with {name}");
            editProblem.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"], $"edit with {name}");
            texts.Add(editText);
        }

        // The edit's version member: ^[1-9][0-9]{0,15}$ as text.
        foreach (var badVersion in new[]
        {
            TxQuote("0"), TxQuote("01"), TxQuote("-1"), TxQuote("abc"), TxQuote("1.0"), TxQuote(string.Empty),
            TxQuote("12345678901234567"), "1", "null",
        })
        {
            using var edit = await TxPutAsync(stack, space, id, TxRaw(accountId, badVersion));
            await AssertProblemCodeAsync(edit, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        texts.Should().NotContain(t => t.Contains("Albert Heijn", StringComparison.Ordinal) || t.Contains("weekly shop", StringComparison.Ordinal),
            "a refused value is never echoed");
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before, "the transaction is unchanged by every refused edit");
        (await TxRowCountAsync(stack)).Should().Be(1, "nothing is stored by a refused add");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore, "no audit record is written for a refusal");
    }

    // Story 2, "A request that is not JSON": a wrong content type, none, or a charset other than utf-8 (M413-05 (a), #341's rule).
    [Fact]
    public async Task A_transaction_request_that_is_not_JSON_or_has_another_charset_is_refused_and_nothing_is_stored()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        var before = await TxRowsOfAsync(stack, space.Tenant);
        var add = TxBody(accountId, "2026-12-06", "spending", 100, "EUR", "Payee");
        var edit = TxEditBody(version, accountId, "2026-12-06", "spending", 100, "EUR", "Payee");

        foreach (var contentType in new[] { "text/plain", "application/json; charset=utf-16", "application/json; charset=iso-8859-1" })
        {
            using var added = await stack.SendAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, add, contentType);
            await AssertProblemCodeAsync(added, HttpStatusCode.BadRequest, "ledger.body_invalid");
            using var edited = await stack.SendAsync(HttpMethod.Put, $"{Txs}/{id}", space.Owner, space.Tenant, edit, contentType);
            await AssertProblemCodeAsync(edited, HttpStatusCode.BadRequest, "ledger.body_invalid");
        }

        using var noType = await stack.SendWithoutContentTypeAsync(HttpMethod.Post, Txs, space.Owner, space.Tenant, add);
        await AssertProblemCodeAsync(noType, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await TxRowCountAsync(stack)).Should().Be(1);
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before);
    }

    // Story 2, outline row "a body above 8 KB", with no Content-Length: the limit is set on a writable feature (M413-05 (a), #341's rule).
    [Fact]
    public async Task A_body_over_8_KiB_with_no_Content_Length_is_refused_and_nothing_is_stored()
    {
        var filter = new ReadOnlyBodyLimitStartupFilter(readOnlyFeature: false, kestrelLikeFeature: true);
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow),
            services: services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(filter));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        var before = await TxRowsOfAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);
        var big = new string('n', 9000);

        using var added = await stack.SendChunkedAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxBody(accountId, "2026-12-06", "spending", 100, "EUR", "Payee", big));
        using var edited = await stack.SendChunkedAsync(
            HttpMethod.Put, $"{Txs}/{id}", space.Owner, space.Tenant, TxEditBody(version, accountId, "2026-12-06", "spending", 100, "EUR", "Payee", big));

        var seen = filter.Observed.Where(line => line.Contains("Stripped=True", StringComparison.Ordinal)).ToList();
        seen.Should().HaveCount(2, "the startup filter's middleware ran for both marked requests (observed: [{0}])", string.Join(" ; ", filter.Observed));
        seen.Should().OnlyContain(line => line.Contains("ContentLength=null", StringComparison.Ordinal));
        filter.WritableFeature!.MaxRequestBodySize.Should().Be(8192, "the transaction endpoints set the 8 KiB limit");
        await AssertProblemCodeAsync(added, HttpStatusCode.BadRequest, "ledger.body_invalid");
        await AssertProblemCodeAsync(edited, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    // M413-05 (a): when the host cannot enforce the limit (a read-only feature) a body with no Content-Length is refused, even a small one.
    [Fact]
    public async Task A_small_transaction_body_with_no_Content_Length_is_refused_when_the_host_cannot_enforce_the_limit()
    {
        var filter = new ReadOnlyBodyLimitStartupFilter();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow),
            services: services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(filter));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");

        using var response = await stack.SendChunkedAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxBody(accountId, "2026-12-06", "spending", 100, "EUR", "Payee"));

        filter.Observed.Where(line => line.Contains("Stripped=True", StringComparison.Ordinal)).Should().ContainSingle()
            .Which.Should().Contain("ReadOnly=True");
        await AssertProblemCodeAsync(response, HttpStatusCode.BadRequest, "ledger.body_invalid");
        (await TxRowCountAsync(stack)).Should().Be(0);
    }

    // Story 2, Scenario Outline "The limits themselves are accepted".
    [Fact]
    public async Task The_limits_themselves_are_accepted()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var otherId = await CreateAsync(stack, space, "Savings");

        (await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 100, payee: new string('p', 80), note: new string('n', 500))).Id.Should().NotBeEmpty();
        (await TxAddAsync(stack, space, accountId, "1990-01-01", "spending", 100)).Id.Should().NotBeEmpty();
        (await TxAddAsync(stack, space, accountId, Ahead(365), "spending", 100)).Id.Should().NotBeEmpty();
        var (lineBreak, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 100, note: "first\nsecond");
        (await TxAddAsync(stack, space, otherId, "2026-12-05", "income", 9007199254740991)).Id.Should().NotBeEmpty();

        using var read = await TxGetAsync(stack, space, lineBreak);
        read.RootElement.GetProperty("note").GetString().Should().Be("first\nsecond", "a line break in a note is allowed");
        (await TxBalanceAsync(stack, space, otherId)).Should().Be(9007199254740991);
    }

    // Story 2, "Text is returned exactly as typed and never run as markup".
    [Fact]
    public async Task Text_is_returned_exactly_as_typed_and_never_run_as_markup()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        const string payee = "<script>alert(1)</script> & Co";

        using var response = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxBody(accountId, "2026-12-05", "spending", 100, "EUR", payee, "  a  b  "));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        using var body = await JsonAsync(response);
        body.RootElement.GetProperty("payee").GetString().Should().Be(payee);
        body.RootElement.GetProperty("note").GetString().Should().Be("a  b", "only the outer spaces are trimmed");
        using var read = await TxGetAsync(stack, space, body.RootElement.GetProperty("id").GetGuid().ToString("D"));
        read.RootElement.GetProperty("payee").GetString().Should().Be(payee);
        read.RootElement.GetProperty("note").GetString().Should().Be("a  b");
    }

    // Story 2, "A write that would leave the balance range is refused".
    [Fact]
    public async Task A_write_that_would_leave_the_balance_range_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 9007199254740000, "2026-12-01"));
        var auditBefore = await TxAuditCountAsync(stack);

        using var response = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxBody(accountId, "2026-12-05", "income", 2000, "EUR", "Payee"));

        await AssertProblemCodeAsync(response, HttpStatusCode.Conflict, "ledger.balance_out_of_range");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(9007199254740000);
        (await TxRowCountAsync(stack)).Should().Be(0);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    // Story 2, "The amount sums without floating point".
    [Fact]
    public async Task The_amount_sums_without_floating_point()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");

        for (var i = 0; i < 10; i++)
        {
            await TxAddAsync(stack, space, accountId, "2026-12-05", "income", 1);
        }

        await TxAddAsync(stack, space, accountId, "2026-12-05", "income", 99);

        (await TxBalanceAsync(stack, space, accountId)).Should().Be(109);
    }

    // ---- Story 3: edit (AC-04-3) ----

    // Story 3, "An edit changes the transaction and the balance in one step".
    [Fact]
    public async Task An_edit_changes_the_transaction_and_the_balance_in_one_step()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-10", "spending", 4550);
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(95450);
        var auditBefore = await TxAuditCountAsync(stack);

        using var response = await TxPutAsync(
            stack, space, id, TxEditBody(version, accountId, "2026-12-10", "spending", 5000, "EUR", "Albert Heijn"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        TxAssertMoney(body.RootElement.GetProperty("amount"), 5000, "EUR");
        body.RootElement.GetProperty("createdBy").GetString().Should().Be("you");
        body.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("you");
        body.RootElement.GetProperty("version").GetString().Should().NotBe(version);
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(95000);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
        (await stack.ScalarAsync("SELECT action FROM audit.audit_records ORDER BY id DESC LIMIT 1")).Should().Be("ledger.transaction.update");
    }

    // Story 3, Scenario Outline "An edit may change each field, and direction".
    [Fact]
    public async Task An_edit_may_change_each_field_and_direction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-10", "spending", 4550, payee: "Albert Heijn", note: "weekly shop");

        version = await TxEditOkAsync(stack, space, id, version, accountId, "2026-12-10", "spending", 6000, "EUR", "Albert Heijn", "weekly shop");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(94000, "the amount");

        version = await TxEditOkAsync(stack, space, id, version, accountId, "2026-12-10", "income", 6000, "EUR", "Albert Heijn", "weekly shop");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(106000, "the direction, spending to income");

        version = await TxEditOkAsync(stack, space, id, version, accountId, "2026-11-20", "income", 6000, "EUR", "Albert Heijn", "weekly shop");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(100000, "the date, moved before the anchor");

        version = await TxEditOkAsync(stack, space, id, version, accountId, "2026-11-20", "income", 6000, "EUR", "Jumbo", "weekly shop");
        using (var read = await TxGetAsync(stack, space, id))
        {
            read.RootElement.GetProperty("payee").GetString().Should().Be("Jumbo", "the payee");
        }

        await TxEditOkAsync(stack, space, id, version, accountId, "2026-11-20", "income", 6000, "EUR", "Jumbo", null);
        using var removed = await TxGetAsync(stack, space, id);
        removed.RootElement.GetProperty("note").ValueKind.Should().Be(JsonValueKind.Null, "the note, removed");
        (await stack.CountAsync("SELECT count(*) FROM ledger.payees")).Should().Be(2);
    }

    // Story 3, "An edit that changes nothing is refused" (also the move to the transaction's own account).
    [Fact]
    public async Task An_edit_that_changes_nothing_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550, payee: "Albert Heijn", note: "weekly shop");
        var auditBefore = await TxAuditCountAsync(stack);
        var before = await TxRowsOfAsync(stack, space.Tenant);

        using var response = await TxPutAsync(
            stack, space, id, TxEditBody(version, accountId, "2026-12-05", "spending", 4550, "EUR", "Albert Heijn", "weekly shop"));

        await AssertProblemCodeAsync(response, HttpStatusCode.Conflict, "ledger.transaction_unchanged");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before, "the version and the last editor are unchanged");
    }

    // Story 3, "A stale version is refused" (and "An edit that would leave the balance range is refused").
    [Fact]
    public async Task A_stale_version_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);

        using var first = await TxPutAsync(stack, space, id, TxEditBody(version, accountId, "2026-12-05", "spending", 5000, "EUR", "Albert Heijn"));
        var auditAfterFirst = await TxAuditCountAsync(stack);
        using var second = await TxPutAsync(stack, space, id, TxEditBody(version, accountId, "2026-12-05", "spending", 7000, "EUR", "Albert Heijn"));

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertProblemCodeAsync(second, HttpStatusCode.Conflict, "ledger.transaction_changed");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(-5000, "the balance reflects the first edit only");
        (await TxAuditCountAsync(stack)).Should().Be(auditAfterFirst);
    }

    [Fact]
    public async Task An_edit_that_would_leave_the_balance_range_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 9007199254740000, "2026-12-01"));
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "income", 500);
        var before = await TxRowsOfAsync(stack, space.Tenant);

        using var response = await TxPutAsync(stack, space, id, TxEditBody(version, accountId, "2026-12-05", "income", 2000, "EUR", "Albert Heijn"));

        await AssertProblemCodeAsync(response, HttpStatusCode.Conflict, "ledger.balance_out_of_range");
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(9007199254740500);
    }

    // Story 3 "A member edits the owner's transaction [Q3 A]", "Creator and last editor, two people [R-P22]" and Story 6 "The wire shows exactly you, member or
    // formerMember", "A closed member's entry stays", "The editor changes with an edit only", "Creation sets both"; M413-04 (e).
    [Fact]
    public async Task The_wire_shows_exactly_you_member_or_formerMember()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        await stack.SeedMemberAsync(space);
        var people = await stack.QueryAsync($"SELECT person_id::text FROM tenancy.memberships WHERE tenant_id = '{space.Tenant}'");
        people.Should().HaveCount(2);
        var bodies = new List<string>();

        var (ownerTx, ownerVersion) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 1000, payee: "Owner payee");
        var (memberTx, _) = await TxAddAsync(stack, space, accountId, "2026-12-06", "spending", 2000, payee: "Member payee", subject: space.Member);

        // Creation sets both to the caller; each side reads "you" for its own and "member" for the other's.
        using (var read = await TxGetAsync(stack, space, ownerTx))
        {
            read.RootElement.GetProperty("createdBy").GetString().Should().Be("you");
            read.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("you");
        }

        using (var read = await TxGetAsync(stack, space, memberTx))
        {
            read.RootElement.GetProperty("createdBy").GetString().Should().Be("member");
            read.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("member");
        }

        using (var read = await TxGetAsync(stack, space, ownerTx, space.Member))
        {
            read.RootElement.GetProperty("createdBy").GetString().Should().Be("member");
            read.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("member");
        }

        // A member edits the owner's transaction: the creator is unchanged, the last editor changes with the edit only.
        var editedVersion = await TxEditOkAsync(
            stack, space, ownerTx, ownerVersion, accountId, "2026-12-05", "spending", 1500, "EUR", "Owner payee", null, space.Member);
        using (var read = await TxGetAsync(stack, space, ownerTx))
        {
            read.RootElement.GetProperty("createdBy").GetString().Should().Be("you");
            read.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("member");
            bodies.Add(read.RootElement.GetRawText());
        }

        using (var read = await TxGetAsync(stack, space, ownerTx, space.Member))
        {
            read.RootElement.GetProperty("createdBy").GetString().Should().Be("member");
            read.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("you");
        }

        // A delete and an undo, and reads, never change the creator or the last editor.
        using (await TxDeleteAsync(stack, space, ownerTx))
        {
        }

        using (var undo = await TxUndoAsync(stack, space, ownerTx))
        {
            undo.StatusCode.Should().Be(HttpStatusCode.OK);
            using var restored = await JsonAsync(undo);
            restored.RootElement.GetProperty("createdBy").GetString().Should().Be("you");
            restored.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("member");
            restored.RootElement.GetProperty("version").GetString().Should().Be(editedVersion);
        }

        // The list: every line has exactly the documented members and only the three wire values.
        using (var list = await TxListAsync(stack, space, accountId))
        {
            bodies.Add(list.RootElement.GetRawText());
            var items = list.RootElement.GetProperty("items").EnumerateArray().ToList();
            items.Should().HaveCount(2);
            foreach (var item in items)
            {
                item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
                    ["id", "accountId", "date", "direction", "kind", "amount", "payee", "note", "createdBy", "lastEditedBy", "version", "balanceAfter",
                     "categoryId", "subcategoryId"]);
                TxActorValues.Should().Contain(item.GetProperty("createdBy").GetString()!);
                TxActorValues.Should().Contain(item.GetProperty("lastEditedBy").GetString()!);
            }
        }

        // A member may delete the owner's transaction (Q3 A).
        using (await TxDeleteAsync(stack, space, ownerTx, space.Member))
        {
        }

        // The member's membership ends: the owner reads her transaction's creator as "formerMember".
        await stack.QueryAsync($"DELETE FROM tenancy.memberships WHERE tenant_id = '{space.Tenant}' AND role = 'Member'");
        using (var read = await TxGetAsync(stack, space, memberTx))
        {
            read.RootElement.GetProperty("createdBy").GetString().Should().Be("formerMember");
            read.RootElement.GetProperty("lastEditedBy").GetString().Should().Be("formerMember");
            bodies.Add(read.RootElement.GetRawText());
        }

        using (var list = await TxListAsync(stack, space, accountId))
        {
            bodies.Add(list.RootElement.GetRawText());
            list.RootElement.GetProperty("items").EnumerateArray().Single().GetProperty("createdBy").GetString().Should().Be("formerMember");
        }

        foreach (var person in people)
        {
            bodies.Should().NotContain(b => b.Contains(person, StringComparison.OrdinalIgnoreCase) || b.Contains(person.Replace("-", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase),
                "no person id is in any transaction response");
        }
    }

    // Story 3, "A transaction in the undo window cannot be edited": the generic not-found, as for a missing id (M413-01 (a)).
    [Fact]
    public async Task A_transaction_in_the_undo_window_cannot_be_edited()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        var body = TxEditBody(version, accountId, "2026-12-05", "spending", 5000, "EUR", "Albert Heijn");
        using var pending = await TxPutAsync(stack, space, id, body);
        using var missing = await TxPutAsync(stack, space, Guid.CreateVersion7().ToString("D"), body);

        pending.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await TxShapeAsync(pending)).Should().Be(await TxShapeAsync(missing));
    }

    // ---- Story 3b: move a transaction to another account of the space (Q5) ----

    // Story 3b, "A move to an account of the same currency updates both balances at once".
    [Fact]
    public async Task A_move_to_an_account_of_the_same_currency_updates_both_balances_at_once()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var everyday = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var savings = await CreateAsync(stack, space, "Savings", OpeningCreate("Savings", "EUR", 20000, "2026-12-01"));
        var (id, version) = await TxAddAsync(stack, space, everyday, "2026-12-10", "spending", 4550);
        var auditBefore = await TxAuditCountAsync(stack);

        using var response = await TxPutAsync(stack, space, id, TxEditBody(version, savings, "2026-12-10", "spending", 4550, "EUR", "Albert Heijn"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        body.RootElement.GetProperty("id").GetGuid().ToString("D").Should().Be(id);
        body.RootElement.GetProperty("accountId").GetGuid().ToString("D").Should().Be(savings);
        body.RootElement.GetProperty("createdBy").GetString().Should().Be("you");
        (await TxBalanceAsync(stack, space, everyday)).Should().Be(100000);
        (await TxBalanceAsync(stack, space, savings)).Should().Be(15450);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1, "exactly one audit record");
        using var sourceList = await TxListAsync(stack, space, everyday);
        sourceList.RootElement.GetProperty("items").GetArrayLength().Should().Be(0, "the source's list no longer holds it");
        using var destinationList = await TxListAsync(stack, space, savings);
        destinationList.RootElement.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetGuid().ToString("D").Should().Be(id);
    }

    // Story 3b, "A move whose amount currency is not the destination's is refused [Q-2 B]".
    [Fact]
    public async Task A_move_whose_amount_currency_is_not_the_destinations_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var everyday = await CreateAsync(stack, space, "Everyday");
        var yen = await CreateAsync(stack, space, "Yen", """{"name":"Yen","currency":"JPY"}""");
        var (id, version) = await TxAddAsync(stack, space, everyday, "2026-12-05", "spending", 4550);
        var before = await TxRowsOfAsync(stack, space.Tenant);

        using var response = await TxPutAsync(stack, space, id, TxEditBody(version, yen, "2026-12-05", "spending", 5000, "EUR", "Albert Heijn"));

        await AssertProblemCodeAsync(response, HttpStatusCode.BadRequest, "ledger.currency_mismatch");
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxBalanceAsync(stack, space, everyday)).Should().Be(-4550);
        (await TxBalanceAsync(stack, space, yen)).Should().Be(0);
    }

    // Story 3b, "A move to an account in another currency takes that currency with no conversion" and "The amount is not converted when it is not edited".
    [Fact]
    public async Task A_move_to_an_account_in_another_currency_takes_that_currency_with_no_conversion()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var everyday = await CreateAsync(stack, space, "Everyday");
        var yen = await CreateAsync(stack, space, "Yen", """{"name":"Yen","currency":"JPY"}""");
        var (id, version) = await TxAddAsync(stack, space, everyday, "2026-12-05", "spending", 4550);

        using (var first = await TxPutAsync(stack, space, id, TxEditBody(version, yen, "2026-12-05", "spending", 5000, "JPY", "Albert Heijn")))
        {
            first.StatusCode.Should().Be(HttpStatusCode.OK);
            using var moved = await JsonAsync(first);
            TxAssertMoney(moved.RootElement.GetProperty("amount"), 5000, "JPY");
            version = moved.RootElement.GetProperty("version").GetString()!;
        }

        (await TxBalanceAsync(stack, space, everyday)).Should().Be(0, "the source no longer counts the 4550");
        (await TxBalanceAsync(stack, space, yen)).Should().Be(-5000);

        // Moved back with the number kept: the amount is 4550 in the destination's currency, nothing is converted.
        using var second = await TxPutAsync(stack, space, id, TxEditBody(version, everyday, "2026-12-05", "spending", 4550, "EUR", "Albert Heijn"));
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        using var back = await JsonAsync(second);
        TxAssertMoney(back.RootElement.GetProperty("amount"), 4550, "EUR");
        (await TxBalanceAsync(stack, space, yen)).Should().Be(0);
    }

    // ---- Story 4: delete with confirmation, and undo ----

    // Story 4, "A delete without confirmation of intent is refused"; M413-05 (b): exactly one header value, equal (ordinal) to "delete".
    [Fact]
    public async Task A_delete_without_confirmation_of_intent_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        var auditBefore = await TxAuditCountAsync(stack);
        var before = await TxRowsOfAsync(stack, space.Tenant);

        var variants = new (string Label, string[]? Values)[]
        {
            ("missing", null),
            ("empty", new[] { string.Empty }),
            ("wrong", new[] { "yes" }),
            ("upper case", new[] { "DELETE" }),
            ("capitalised", new[] { "Delete" }),
            ("comma-joined", new[] { "delete, delete" }),
            ("trailing comma", new[] { "delete," }),
            ("duplicated", new[] { "delete", "delete" }),
        };

        foreach (var (label, values) in variants)
        {
            using var response = await TxSendDeleteAsync(stack, space, id, values);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, label);
            (await TxTextAsync(response)).Should().Contain("ledger.confirmation_required", label);
            using var problem = JsonDocument.Parse(await TxTextAsync(response));
            problem.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"], label);
        }

        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before, "the transaction stays");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(-4550);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);

        // The id comes first, then the confirmation: a malformed id is the generic 404 even with no header.
        using var malformed = await TxSendDeleteAsync(stack, space, "not-an-id", null);
        malformed.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // Story 4, "A confirmed delete removes it from the balance and offers undo".
    [Fact]
    public async Task A_confirmed_delete_removes_it_from_the_balance_and_offers_undo()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-10", "spending", 4550);
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(95450);
        var auditBefore = await TxAuditCountAsync(stack);

        using var response = await stack.SendAsync(
            HttpMethod.Delete, $"{Txs}/{id}", space.Owner, space.Tenant, null, headers: TxConfirmed);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        using var body = await JsonAsync(response);
        body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            ["transactionId", "undoUntil", "undoRemainingMilliseconds", "extensionsLeft"]);
        body.RootElement.GetProperty("transactionId").GetGuid().ToString("D").Should().Be(id);
        body.RootElement.GetProperty("undoUntil").GetString().Should().Be("2026-12-07T12:01:00.000Z", "60 seconds after the server's now");
        body.RootElement.GetProperty("undoRemainingMilliseconds").GetInt64().Should().Be(60000);
        body.RootElement.GetProperty("extensionsLeft").GetInt32().Should().Be(10);
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(100000, "the balance reads 100000 at once");
        using (var read = await stack.SendAsync(HttpMethod.Get, $"{Txs}/{id}", space.Owner, space.Tenant))
        {
            read.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
        (await stack.ScalarAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id DESC LIMIT 1"))
            .Should().Be($"ledger.transaction.delete|{id}");
    }

    // Story 4, "Undo restores it exactly".
    [Fact]
    public async Task Undo_restores_it_exactly()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-10", "spending", 4550, payee: "Albert Heijn", note: "weekly shop");
        string beforeText;
        using (var before = await TxGetAsync(stack, space, id))
        {
            beforeText = before.RootElement.GetRawText();
        }

        using (await TxDeleteAsync(stack, space, id))
        {
        }

        using var response = await TxUndoAsync(stack, space, id);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        body.RootElement.GetRawText().Should().Be(beforeText, "the same id, amount, direction, date, payee, note, creator, last editor and version");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(95450);
        (await stack.QueryAsync("SELECT action FROM audit.audit_records WHERE action LIKE 'ledger.transaction.%' ORDER BY id"))
            .Should().Equal("ledger.transaction.create", "ledger.transaction.delete", "ledger.transaction.undo");
    }

    // Story 4, Scenario Outline "The undo edge" (M413-02 (d): at exactly T + 60 s the row is out).
    [Theory]
    [InlineData(59900, 200)]
    [InlineData(60000, 410)]
    [InlineData(61000, 410)]
    public async Task The_undo_edge(int millisecondsAfterTheDelete, int expectedStatus)
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        clock.Now = ServerNow + Duration.FromMilliseconds(millisecondsAfterTheDelete);
        using var response = await TxUndoAsync(stack, space, id);

        ((int)response.StatusCode).Should().Be(expectedStatus);
        if (expectedStatus == 410)
        {
            await AssertProblemCodeAsync(response, HttpStatusCode.Gone, "ledger.undo_expired");
            using var read = await stack.SendAsync(HttpMethod.Get, $"{Txs}/{id}", space.Owner, space.Tenant);
            read.StatusCode.Should().Be(HttpStatusCode.NotFound, "the transaction stays gone");
            (await TxBalanceAsync(stack, space, accountId)).Should().Be(0);
        }
        else
        {
            (await TxBalanceAsync(stack, space, accountId)).Should().Be(-4550);
        }
    }

    // Story 4, "Each extension adds 60 seconds to the current deadline [Q-4 A]".
    [Fact]
    public async Task Each_extension_adds_60_seconds_to_the_current_deadline()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        clock.Now = ServerNow + Duration.FromSeconds(30);
        var auditBefore = await TxAuditCountAsync(stack);
        using var response = await TxExtendAsync(stack, space, id);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var body = await JsonAsync(response);
        body.RootElement.GetProperty("undoUntil").GetString().Should().Be("2026-12-07T12:02:00.000Z", "T + 120 s: 60 s added to the current deadline");
        body.RootElement.GetProperty("undoRemainingMilliseconds").GetInt64().Should().Be(90000);
        body.RootElement.GetProperty("extensionsLeft").GetInt32().Should().Be(9);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1);
        (await stack.ScalarAsync("SELECT action || '|' || subject_id::text FROM audit.audit_records ORDER BY id DESC LIMIT 1"))
            .Should().Be($"ledger.transaction.undo_extend|{id}", "the record holds only the transaction id");
    }

    // Story 4, "The eleventh extension is refused at the default [Q-4 A]".
    [Fact]
    public async Task The_eleventh_extension_is_refused_at_the_default()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        for (var i = 1; i <= 10; i++)
        {
            using var extended = await TxExtendAsync(stack, space, id);
            extended.StatusCode.Should().Be(HttpStatusCode.OK, $"extension {i}");
            using var body = await JsonAsync(extended);
            body.RootElement.GetProperty("extensionsLeft").GetInt32().Should().Be(10 - i);
        }

        var auditBefore = await TxAuditCountAsync(stack);
        var rowsBefore = await TxRowsOfAsync(stack, space.Tenant);
        using var eleventh = await TxExtendAsync(stack, space, id);

        await AssertProblemCodeAsync(eleventh, HttpStatusCode.Conflict, "ledger.undo_extension_limit");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore, "no audit record is written");
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(rowsBefore, "the deadline is unchanged");
        (await stack.ScalarAsync("SELECT to_char(undo_until AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS')::text FROM ledger.transactions"))
            .Should().Be("2026-12-07T12:11:00", "T + 660 s (11 minutes)");
        using var undo = await TxUndoAsync(stack, space, id);
        undo.StatusCode.Should().Be(HttpStatusCode.OK, "the transaction can still be undone");
    }

    // Story 4, "An extension after the deadline is refused".
    [Fact]
    public async Task An_extension_after_the_deadline_is_refused()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        clock.Now = ServerNow + Duration.FromSeconds(60);
        var auditBefore = await TxAuditCountAsync(stack);
        var rowsBefore = await TxRowsOfAsync(stack, space.Tenant);
        using var response = await TxExtendAsync(stack, space, id);

        await AssertProblemCodeAsync(response, HttpStatusCode.Gone, "ledger.undo_expired");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(rowsBefore, "nothing changes");
    }

    // Story 4, Scenario Outline "The extension limit is a validated server setting [Q-4 A]", rows "no value" and "10, 15 and 20" (R-413-18, M413-05 (e), real-host half).
    [Theory]
    [InlineData(null, 10)]
    [InlineData("10", 10)]
    [InlineData("15", 15)]
    [InlineData("20", 20)]
    public async Task The_extension_limit_is_a_validated_server_setting(string? setting, int expected)
    {
        List<KeyValuePair<string, string?>> configuration = [];
        if (setting is not null)
        {
            configuration.Add(new(UndoKey, setting));
        }

        await using var stack = await StartAtAsync(new FixedClock(ServerNow), configuration: configuration);
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);

        using (var deleted = await TxDeleteAsync(stack, space, id))
        {
            deleted.RootElement.GetProperty("extensionsLeft").GetInt32().Should().Be(expected, "the delete states the configured limit");
        }

        for (var i = 1; i <= expected; i++)
        {
            using var extended = await TxExtendAsync(stack, space, id);
            extended.StatusCode.Should().Be(HttpStatusCode.OK, $"extension {i} of {expected}");
        }

        using var refused = await TxExtendAsync(stack, space, id);
        await AssertProblemCodeAsync(refused, HttpStatusCode.Conflict, "ledger.undo_extension_limit");
        (await stack.CountAsync("SELECT undo_extensions FROM ledger.transactions")).Should().Be(expected);
    }

    public static TheoryData<string> BadUndoSettings => new()
    {
        "9", "21", "0", "-1", "+10", string.Empty, "   ", "12.5", "abc", "1e1", " 10", "10 ", "1,0", "99999999999999999999",
    };

    // Story 4, Scenario Outline "The extension limit is a validated server setting", rows "9, 21, 0, a negative number" and "empty, whitespace, 12.5, abc, 1e1":
    // the host refuses to start, naming the key and never the value (M413-05 (e), R-413-18).
    [Theory]
    [MemberData(nameof(BadUndoSettings))]
    public void A_bad_extension_limit_stops_the_server_from_starting(string value)
    {
        using var factory = ApiTestFactory.Create(_issuer, environmentName: "Production", extraConfiguration: [new(UndoKey, value)]);

        var act = () =>
        {
            using var client = factory.CreateClient();
        };

        var failure = act.Should().Throw<Exception>("the host refuses to start, never falls back to a default").Which;
        FlattenMessages(failure).Should().Contain(UndoKey, "the message names the setting");
        if (value.Trim().Length >= 3)
        {
            FlattenMessages(failure).Should().NotContain(value, "the message never quotes the value");
        }
    }

    // M413-05 (e): a distinctive bad value such as 98765x appears in no exception text and no captured log record.
    [Fact]
    public void A_bad_extension_limit_value_is_quoted_in_no_exception_and_no_log_record()
    {
        const string distinctive = "98765x";
        var logs = new ScopeAwareLogCapture();
        using var factory = ApiTestFactory.Create(
            _issuer,
            environmentName: "Production",
            extraConfiguration: [new(UndoKey, distinctive)],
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
        FlattenMessages(failure).Should().Contain(UndoKey).And.NotContain(distinctive);
        failure.ToString().Should().NotContain(distinctive, "not even the stack trace or an inner exception quotes it");
        logs.Records.Should().NotContain(r => r.Contains(distinctive), "no log record quotes the value");
    }

    // Story 4, "Story 4: From the final deadline the transaction is invisible and out of every balance [Q-3 C]" (reads purge nothing),
    // "A refused write rolls its purge back" and "The next successful write to the account purges the expired row"; M413-02 (d), (e).
    [Fact]
    public async Task From_the_final_deadline_the_transaction_is_invisible_and_out_of_every_balance()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-10", "spending", 4550, note: "NOTE-EXPIRED-CANARY");
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        clock.Now = ServerNow + Duration.FromSeconds(60);

        using (var read = await stack.SendAsync(HttpMethod.Get, $"{Txs}/{id}", space.Owner, space.Tenant))
        {
            read.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using (var list = await TxListAsync(stack, space, accountId))
        {
            list.RootElement.GetProperty("items").GetArrayLength().Should().Be(0);
            TxAssertMoney(list.RootElement.GetProperty("balance"), 100000, "EUR");
        }

        (await TxBalanceAsync(stack, space, accountId)).Should().Be(100000);
        (await TxCurrencyLockedAsync(stack, space, accountId)).Should().BeFalse("an expired deletion is no \"holds a transaction\" result");
        using (var undo = await TxUndoAsync(stack, space, id))
        {
            await AssertProblemCodeAsync(undo, HttpStatusCode.Gone, "ledger.undo_expired");
        }

        using (var extend = await TxExtendAsync(stack, space, id))
        {
            await AssertProblemCodeAsync(extend, HttpStatusCode.Gone, "ledger.undo_expired");
        }

        (await stack.CountAsync($"SELECT count(*) FROM ledger.transactions WHERE id = '{id}'")).Should().Be(1, "reads and refused writes purge nothing");

        // A refused write to the account rolls its purge back.
        using (var refused = await stack.SendAsync(
            HttpMethod.Post, Txs, space.Owner, space.Tenant, TxBody(accountId, "2026-12-05", "spending", 100, "JPY", "Payee")))
        {
            await AssertProblemCodeAsync(refused, HttpStatusCode.BadRequest, "ledger.currency_mismatch");
        }

        (await stack.CountAsync($"SELECT count(*) FROM ledger.transactions WHERE id = '{id}'")).Should().Be(1, "a refused write leaves the expired row in place");
        var auditBefore = await TxAuditCountAsync(stack);

        // The next successful write purges it, and writes no audit record of its own.
        await TxAddAsync(stack, space, accountId, "2026-12-11", "spending", 100);

        (await stack.CountAsync($"SELECT count(*) FROM ledger.transactions WHERE id = '{id}'")).Should().Be(0, "the successful write purged the expired row");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore + 1, "the purge writes no audit record");
        (await TxBalanceAsync(stack, space, accountId)).Should().Be(99900);
    }

    // Story 4 "A deleted transaction, pending or expired, is never listed or counted" (Story 5b) and M413-02 (e): a pending row and an expired-unpurged row.
    [Fact]
    public async Task A_deleted_transaction_pending_or_expired_is_never_listed_or_counted()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (live, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 1000, payee: "Live payee");
        var (pending, _) = await TxAddAsync(stack, space, accountId, "2026-12-06", "spending", 2000, payee: "PENDING-PAYEE-CANARY", note: "PENDING-NOTE-CANARY");
        var (expired, _) = await TxAddAsync(stack, space, accountId, "2026-12-07", "spending", 3000, payee: "EXPIRED-PAYEE-CANARY", note: "EXPIRED-NOTE-CANARY");
        using (await TxDeleteAsync(stack, space, pending))
        {
        }

        using (await TxDeleteAsync(stack, space, expired))
        {
        }

        clock.Now = ServerNow + Duration.FromSeconds(30);
        using (var extended = await TxExtendAsync(stack, space, pending))
        {
            extended.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        clock.Now = ServerNow + Duration.FromSeconds(90);

        using (var list = await TxListAsync(stack, space, accountId))
        {
            var text = list.RootElement.GetRawText();
            list.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid().ToString("D")).Should().Equal(live);
            text.Should().NotContain("CANARY");
            TxAssertMoney(list.RootElement.GetProperty("balance"), -1000, "EUR");
            TxAssertMoney(list.RootElement.GetProperty("items")[0].GetProperty("balanceAfter"), -1000, "EUR");
        }

        (await TxBalanceAsync(stack, space, accountId)).Should().Be(-1000);
        foreach (var hidden in new[] { pending, expired })
        {
            using var read = await stack.SendAsync(HttpMethod.Get, $"{Txs}/{hidden}", space.Owner, space.Tenant);
            read.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        using (var accounts = await stack.SendAsync(HttpMethod.Get, Accounts, space.Owner, space.Tenant))
        {
            (await TxTextAsync(accounts)).Should().NotContain("CANARY");
        }

        (await TxRowCountAsync(stack)).Should().Be(3, "the pending and the expired-unpurged row are stored; reads purge nothing");

        // An extended deadline keeps the pending one hidden until it is undone.
        using (var undo = await TxUndoAsync(stack, space, pending))
        {
            undo.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using var after = await TxListAsync(stack, space, accountId);
        after.RootElement.GetProperty("items").GetArrayLength().Should().Be(2);
        TxAssertMoney(after.RootElement.GetProperty("balance"), -3000, "EUR");
    }

    // Story 4, "The account cannot be deleted or corrected while an undo is pending" and "after the final deadline the same requests succeed".
    [Fact]
    public async Task The_account_cannot_be_deleted_or_corrected_while_an_undo_is_pending()
    {
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(clock);
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-10", "spending", 4550);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        using (var delete = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{accountId}", space.Owner, space.Tenant))
        {
            await AssertProblemCodeAsync(delete, HttpStatusCode.Conflict, "ledger.account_has_transactions");
        }

        using (var correct = await stack.SendAsync(
            HttpMethod.Put, $"{Accounts}/{accountId}/opening-balance", space.Owner, space.Tenant, Correction(90000, "EUR", "2026-12-01")))
        {
            await AssertProblemCodeAsync(correct, HttpStatusCode.Conflict, "ledger.account_has_transactions");
        }

        clock.Now = ServerNow + Duration.FromSeconds(60);
        using var afterDeadline = await stack.SendAsync(HttpMethod.Delete, $"{Accounts}/{accountId}", space.Owner, space.Tenant);

        afterDeadline.StatusCode.Should().Be(HttpStatusCode.NoContent, "the account's own purge removes the expired row first");
        (await TxRowCountAsync(stack)).Should().Be(0);
    }

    // Story 4, "A second delete and a second undo": the generic not-found and no audit record.
    [Fact]
    public async Task A_second_delete_and_a_second_undo()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, _) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        using (await TxDeleteAsync(stack, space, id))
        {
        }

        var auditBefore = await TxAuditCountAsync(stack);

        // A second delete of a pending transaction is not found.
        using (var again = await stack.SendAsync(HttpMethod.Delete, $"{Txs}/{id}", space.Owner, space.Tenant, null, headers: TxConfirmed))
        using (var missing = await stack.SendAsync(
            HttpMethod.Delete, $"{Txs}/{Guid.CreateVersion7():D}", space.Owner, space.Tenant, null, headers: TxConfirmed))
        {
            again.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await TxShapeAsync(again)).Should().Be(await TxShapeAsync(missing));
        }

        using (var undo = await TxUndoAsync(stack, space, id))
        {
            undo.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        auditBefore += 1;
        using (var secondUndo = await TxUndoAsync(stack, space, id))
        using (var missingUndo = await TxUndoAsync(stack, space, Guid.CreateVersion7().ToString("D")))
        {
            secondUndo.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await TxShapeAsync(secondUndo)).Should().Be(await TxShapeAsync(missingUndo));
        }

        (await TxAuditCountAsync(stack)).Should().Be(auditBefore, "the refusals write no audit record");
    }

    // ---- Story 5: two spaces are isolated (AC-04-4; M413-01 (a), (b)) ----

    // Story 5, Scenario Outline "Another space's transaction is never reachable" (reads, edits, deletes, undoes, extends, moves it to an account id of
    // space B, adds to space A's account) and Story 5b "Another space's list is never reachable"; M413-01 (a), (b): one generic 404, byte-identical apart
    // from the trace id, even when the body or state would otherwise give a business refusal; a pending id on get, edit and delete too.
    [Fact]
    public async Task Another_spaces_transaction_is_never_reachable_and_every_route_answers_the_one_generic_not_found()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var spaceA = Space.New();
        var spaceB = Space.New();
        var accountA = await CreateAsync(stack, spaceA, "A's account", OpeningCreate("A's account", "EUR", 100000, "2026-12-01"));
        var accountB = await CreateAsync(stack, spaceB, "B's account", OpeningCreate("B's account", "EUR", 50000, "2026-12-01"));
        var (txA, versionA) = await TxAddAsync(stack, spaceA, accountA, "2026-12-05", "spending", 4550, payee: "A-PAYEE-CANARY", note: "A-NOTE-CANARY");
        for (var i = 0; i < 11; i++)
        {
            await TxAddAsync(stack, spaceA, accountA, "2026-12-05", "spending", 100, payee: "A-PAYEE-CANARY");
        }

        var (pendingA, pendingVersionA) = await TxAddAsync(stack, spaceA, accountA, "2026-12-05", "spending", 700, payee: "A-PENDING-CANARY");
        using (await TxDeleteAsync(stack, spaceA, pendingA))
        {
        }

        await TxAddAsync(stack, spaceB, accountB, "2026-12-02", "spending", 1000, payee: "B-PAYEE");

        string cursorA;
        using (var firstPage = await TxListAsync(stack, spaceA, accountA, "?pageSize=10"))
        {
            cursorA = firstPage.RootElement.GetProperty("nextCursor").GetString()!;
        }

        var auditBefore = await TxAuditCountAsync(stack);
        var rowsOfABefore = await TxRowsOfAsync(stack, spaceA.Tenant);
        var balanceABefore = await TxBalanceAsync(stack, spaceA, accountA);

        var cases = new List<(string Label, HttpMethod Method, Func<string, (string Path, string? Body)> Build, bool IsAccount, string ForeignId)>();

        void Add(string label, HttpMethod method, string foreignId, Func<string, (string Path, string? Body)> build, bool isAccount = false) =>
            cases.Add((label, method, build, isAccount, foreignId));

        var jpyMove = TxEditBody("1", accountB, "2026-12-05", "spending", 4550, "JPY", "A-PAYEE-CANARY");
        foreach (var (label, foreign) in new[] { ("live", txA), ("pending", pendingA) })
        {
            Add($"get a {label} id", HttpMethod.Get, foreign, id => ($"{Txs}/{id}", null));
            Add($"edit a {label} id: a move into B's account", HttpMethod.Put, foreign,
                id => ($"{Txs}/{id}", TxEditBody(versionA, accountB, "2026-12-05", "spending", 4550, "EUR", "A-PAYEE-CANARY")));
            Add($"edit a {label} id: a move into B's account with a currency mismatch", HttpMethod.Put, foreign, id => ($"{Txs}/{id}", jpyMove));
            Add($"edit a {label} id: a stale version", HttpMethod.Put, foreign,
                id => ($"{Txs}/{id}", TxEditBody("999", accountB, "2026-12-05", "spending", 4550, "EUR", "A-PAYEE-CANARY")));
            Add($"edit a {label} id: the stored values of A's account", HttpMethod.Put, foreign,
                id => ($"{Txs}/{id}", TxEditBody(versionA, accountA, "2026-12-05", "spending", 4550, "EUR", "A-PAYEE-CANARY", "A-NOTE-CANARY")));
            Add($"delete a {label} id", HttpMethod.Delete, foreign, id => ($"{Txs}/{id}", null));
            Add($"undo a {label} id", HttpMethod.Post, foreign, id => ($"{Txs}/{id}/undo", null));
            Add($"extend the undo of a {label} id", HttpMethod.Post, foreign, id => ($"{Txs}/{id}/undo-extension", null));
        }

        Add("add to A's account", HttpMethod.Post, accountA,
            id => (Txs, TxBody(id, "2026-12-05", "spending", 100, "EUR", "A-PAYEE-CANARY", "A-NOTE-CANARY")), isAccount: true);
        Add("add to A's account with a currency mismatch", HttpMethod.Post, accountA,
            id => (Txs, TxBody(id, "2026-12-05", "spending", 100, "JPY", "A-PAYEE-CANARY")), isAccount: true);
        Add("add to A's account with an amount that would leave the balance range", HttpMethod.Post, accountA,
            id => (Txs, TxBody(id, "2026-12-05", "income", 9007199254740991, "EUR", "A-PAYEE-CANARY")), isAccount: true);
        Add("list A's account", HttpMethod.Get, accountA, id => ($"{Accounts}/{id}/transactions", null), isAccount: true);
        Add("list A's account with a page size", HttpMethod.Get, accountA, id => ($"{Accounts}/{id}/transactions?pageSize=10", null), isAccount: true);
        Add("list A's account with A's cursor", HttpMethod.Get, accountA, id => ($"{Accounts}/{id}/transactions?pageSize=10&cursor={cursorA}", null), isAccount: true);

        foreach (var (label, method, build, _, foreignId) in cases)
        {
            var headers = method == HttpMethod.Delete ? TxConfirmed : null;
            var (foreignPath, foreignBody) = build(foreignId);
            var (missingPath, missingBody) = build(Guid.CreateVersion7().ToString("D"));

            using var foreign = await stack.SendAsync(method, foreignPath, spaceB.Owner, spaceB.Tenant, foreignBody, headers: headers);
            using var missing = await stack.SendAsync(method, missingPath, spaceB.Owner, spaceB.Tenant, missingBody, headers: headers);

            foreign.StatusCode.Should().Be(HttpStatusCode.NotFound, label);
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound, label);
            var foreignText = await TxTextAsync(foreign);
            foreignText.Should().NotContain("CANARY", label).And.NotContain(accountA).And.NotContain(txA).And.NotContain("\"code\"", $"{label}: the 404 carries no code");
            (await TxShapeAsync(foreign)).Should().Be(await TxShapeAsync(missing), $"{label}: one generic 404");
        }

        // The same pending and live ids for A's own caller: a pending id is not found on get, edit and delete, and undo of a live id is not found either.
        using (var ownPendingGet = await stack.SendAsync(HttpMethod.Get, $"{Txs}/{pendingA}", spaceA.Owner, spaceA.Tenant))
        using (var ownPendingEdit = await TxPutAsync(
            stack, spaceA, pendingA, TxEditBody(pendingVersionA, accountA, "2026-12-05", "spending", 800, "EUR", "A-PENDING-CANARY"), spaceA.Owner))
        using (var ownPendingDelete = await stack.SendAsync(
            HttpMethod.Delete, $"{Txs}/{pendingA}", spaceA.Owner, spaceA.Tenant, null, headers: TxConfirmed))
        using (var ownLiveUndo = await TxUndoAsync(stack, spaceA, txA))
        {
            ownPendingGet.StatusCode.Should().Be(HttpStatusCode.NotFound);
            ownPendingEdit.StatusCode.Should().Be(HttpStatusCode.NotFound);
            ownPendingDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
            ownLiveUndo.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // A's cursor on B's own account returns only B's rows (positions only).
        using (var own = await stack.SendAsync(
            HttpMethod.Get, $"{Accounts}/{accountB}/transactions?pageSize=10&cursor={cursorA}", spaceB.Owner, spaceB.Tenant))
        {
            own.StatusCode.Should().Be(HttpStatusCode.OK);
            var ownText = await TxTextAsync(own);
            ownText.Should().NotContain("A-PAYEE").And.NotContain("A-NOTE").And.NotContain(accountA).And.NotContain(txA);
            using var ownBody = JsonDocument.Parse(ownText);
            ownBody.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("payee").GetString()).Should().Equal("B-PAYEE");
        }

        (await TxRowsOfAsync(stack, spaceA.Tenant)).Should().Equal(rowsOfABefore, "space A's rows, last editor and versions are unchanged");
        (await TxBalanceAsync(stack, spaceA, accountA)).Should().Be(balanceABefore);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore, "no audit record is written");
        (await TxRowsOfAsync(stack, spaceB.Tenant)).Should().HaveCount(1, "nothing was moved into or added to space B");
    }

    // Story 5, "A tenant-less or unresolved caller gets no rows": refused before any ledger query, on every transaction route (M413-01 (c)).
    [Fact]
    public async Task A_tenant_less_or_unresolved_caller_gets_no_rows_on_any_transaction_endpoint()
    {
        var commands = new LedgerCommandLog();
        await using var stack = await StartAtAsync(
            new FixedClock(ServerNow), services: s => s.AddDbContext<LedgerDbContext>(o => o.AddInterceptors(commands)));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550, payee: "A-PAYEE-CANARY");
        var before = await TxRowsOfAsync(stack, space.Tenant);
        var auditBefore = await TxAuditCountAsync(stack);
        commands.Texts.Should().NotBeEmpty("the capture is not vacuous: it saw the owner's own writes");

        var routes = new (HttpMethod Method, string Path, string? Body)[]
        {
            (HttpMethod.Post, Txs, TxBody(accountId, "2026-12-05", "spending", 100, "EUR", "Payee")),
            (HttpMethod.Get, $"{Txs}/{id}", null),
            (HttpMethod.Put, $"{Txs}/{id}", TxEditBody(version, accountId, "2026-12-05", "spending", 100, "EUR", "Payee")),
            (HttpMethod.Delete, $"{Txs}/{id}", null),
            (HttpMethod.Post, $"{Txs}/{id}/undo", null),
            (HttpMethod.Post, $"{Txs}/{id}/undo-extension", null),
            (HttpMethod.Get, $"{Accounts}/{accountId}/transactions", null),
        };

        foreach (var (method, path, body) in routes)
        {
            commands.Clear();

            // Signed in, but no member of the space the token names.
            using var stranger = await stack.SendAsync(method, path, Canaries.Unique("stranger"), space.Tenant, body, headers: TxConfirmed);
            stranger.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");
            (await TxTextAsync(stranger)).Should().NotContain("A-PAYEE-CANARY");

            // A token that names no tenant.
            using var noTenant = await stack.SendAsync(method, path, Canaries.Unique("nobody"), null, body, headers: TxConfirmed);
            noTenant.StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized);
            (await TxTextAsync(noTenant)).Should().NotContain("A-PAYEE-CANARY");

            commands.Texts.Should().BeEmpty($"{method} {path}: refused before any ledger query");
        }

        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(before);
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore);
    }

    // ---- Story 5b: list an account's transactions with the balance after each (Q-1 A; M413-05 (b), (c)) ----

    // Story 5b, "The list is newest first on a stable key", Scenario Outline "Page sizes" (the valid rows), "Balances across pages agree", "The list is read-only and unaudited".
    [Fact]
    public async Task The_list_is_newest_first_and_following_the_cursor_returns_every_transaction_exactly_once()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var ids = new List<string>();
        for (var day = 1; day <= 12; day++)
        {
            ids.Add((await TxAddAsync(stack, space, accountId, $"2026-12-{day:00}", "spending", 100L * day)).Id);
        }

        var auditBefore = await TxAuditCountAsync(stack);
        var rowsBefore = await TxRowsOfAsync(stack, space.Tenant);

        // No page size: 50 per page, all twelve, no cursor.
        using (var all = await TxListAsync(stack, space, accountId))
        {
            all.RootElement.GetProperty("pageSize").GetInt32().Should().Be(50);
            all.RootElement.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
            all.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid().ToString("D")).Should().Equal(Enumerable.Reverse(ids));
        }

        foreach (var size in new[] { 50, 100 })
        {
            using var page = await TxListAsync(stack, space, accountId, $"?pageSize={size}");
            page.RootElement.GetProperty("pageSize").GetInt32().Should().Be(size);
            page.RootElement.GetProperty("items").GetArrayLength().Should().Be(12);
        }

        // Page size 10: ten, then two; each balance after is the running balance, and the page carries the current balance.
        var seen = new List<string>();
        string? cursor = null;
        long? previousLastBalance = null;
        long? previousLastSigned = null;
        for (var pageNumber = 0; pageNumber < 2; pageNumber++)
        {
            var query = cursor is null ? "?pageSize=10" : $"?pageSize=10&cursor={cursor}";
            using var page = await TxListAsync(stack, space, accountId, query);
            page.RootElement.GetProperty("pageSize").GetInt32().Should().Be(10);
            TxAssertMoney(page.RootElement.GetProperty("balance"), -50L * 12 * 13, "EUR");
            var items = page.RootElement.GetProperty("items").EnumerateArray().ToList();
            items.Should().HaveCount(pageNumber == 0 ? 10 : 2);
            foreach (var item in items)
            {
                var day = int.Parse(item.GetProperty("date").GetString()![^2..], System.Globalization.CultureInfo.InvariantCulture);
                TxAssertMoney(item.GetProperty("balanceAfter"), -50L * day * (day + 1), "EUR");
                seen.Add(item.GetProperty("id").GetGuid().ToString("D"));
            }

            if (previousLastBalance is { } last && previousLastSigned is { } signed)
            {
                items[0].GetProperty("balanceAfter").GetProperty("amountMinor").GetInt64().Should().Be(last - signed, "page 2 continues page 1's balance");
            }

            previousLastBalance = items[^1].GetProperty("balanceAfter").GetProperty("amountMinor").GetInt64();
            previousLastSigned = -items[^1].GetProperty("amount").GetProperty("amountMinor").GetInt64();
            var next = page.RootElement.GetProperty("nextCursor");
            cursor = next.ValueKind == JsonValueKind.Null ? null : next.GetString();
            (cursor is null).Should().Be(pageNumber == 1, "the first page has a cursor and the second page is the last");
        }

        seen.Should().Equal(Enumerable.Reverse(ids), "every transaction exactly once, newest first");
        (await TxAuditCountAsync(stack)).Should().Be(auditBefore, "the list writes no audit record");
        (await TxRowsOfAsync(stack, space.Tenant)).Should().Equal(rowsBefore, "the list purges nothing and changes nothing");
    }

    // Story 5b, "Each line carries the balance after it, and the page carries the current balance" and "The balance after follows the opening-anchor rule".
    [Fact]
    public async Task Each_line_carries_the_balance_after_it_and_the_page_carries_the_current_balance()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var counting = await CreateAsync(stack, space, "Counting", OpeningCreate("Counting", "EUR", 100000, "2026-12-01"));
        var history = await CreateAsync(stack, space, "History", OpeningCreate("History", "EUR", 100000, "2026-12-01"));
        await TxAddAsync(stack, space, counting, "2026-12-10", "spending", 4550);
        await TxAddAsync(stack, space, counting, "2026-12-12", "income", 1000);
        await TxAddAsync(stack, space, history, "2026-11-30", "spending", 4550);
        await TxAddAsync(stack, space, history, "2026-11-29", "income", 1000);

        using (var list = await TxListAsync(stack, space, counting))
        {
            var items = list.RootElement.GetProperty("items").EnumerateArray().ToList();
            items.Select(i => i.GetProperty("date").GetString()).Should().Equal("2026-12-12", "2026-12-10");
            items.Select(i => i.GetProperty("direction").GetString()).Should().Equal("income", "spending");
            TxAssertMoney(items[0].GetProperty("balanceAfter"), 96450, "EUR");
            TxAssertMoney(items[1].GetProperty("balanceAfter"), 95450, "EUR");
            TxAssertMoney(list.RootElement.GetProperty("balance"), 96450, "EUR");
        }

        using (var list = await TxListAsync(stack, space, history))
        {
            var items = list.RootElement.GetProperty("items").EnumerateArray().ToList();
            items.Select(i => i.GetProperty("date").GetString()).Should().Equal("2026-11-30", "2026-11-29");
            TxAssertMoney(items[0].GetProperty("balanceAfter"), 100000, "EUR");
            TxAssertMoney(items[1].GetProperty("balanceAfter"), 104550, "EUR");
            TxAssertMoney(list.RootElement.GetProperty("balance"), 100000, "EUR");
        }
    }

    // Story 5b, "An account with no transaction lists empty with its balance".
    [Fact]
    public async Task An_account_with_no_transaction_lists_empty_with_its_balance()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday", OpeningCreate("Everyday", "EUR", 100000, "2026-12-01"));

        using var list = await TxListAsync(stack, space, accountId);

        list.RootElement.GetProperty("items").GetArrayLength().Should().Be(0);
        TxAssertMoney(list.RootElement.GetProperty("balance"), 100000, "EUR");
        list.RootElement.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
    }

    // Story 5b, Scenario Outline "Page sizes", the refused rows; M413-05 (b): exactly 10, 50 or 100 (ordinal), a parameter given twice is refused.
    [Fact]
    public async Task A_page_size_other_than_10_50_or_100_is_refused()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 100, payee: "Page payee");

        foreach (var query in new[]
        {
            "?pageSize=0", "?pageSize=5", "?pageSize=25", "?pageSize=101", "?pageSize=1000", "?pageSize=-1", "?pageSize=abc", "?pageSize=",
            "?pageSize=010", "?pageSize=%2B10", "?pageSize=10.0", "?pageSize=1e1", "?pageSize=10&pageSize=50", "?pageSize=10&pageSize=10",
        })
        {
            using var response = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{accountId}/transactions{query}", space.Owner, space.Tenant);
            var text = await TxTextAsync(response);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, query);
            using var problem = JsonDocument.Parse(text);
            problem.RootElement.GetProperty("code").GetString().Should().Be("ledger.page_size_invalid", query);
            problem.RootElement.EnumerateObject().Select(p => p.Name).Should().BeSubsetOf(["type", "title", "status", "traceId", "code"], query);
            text.Should().NotContain("Page payee", "nothing is returned");
        }
    }

    // Story 5b, "A bad cursor is refused"; M413-05 (c): the cursor cannot raise a 500 (19 and 20 nines as ticks, ticks outside the Instant range,
    // a date the pattern cannot represent, 97 characters, padding, a parameter given twice).
    [Fact]
    public async Task A_bad_cursor_is_refused_and_never_a_500()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");
        var otherId = await CreateAsync(stack, space, "Other");
        for (var i = 0; i < 12; i++)
        {
            await TxAddAsync(stack, space, accountId, $"2026-12-{i + 1:00}", "spending", 100, payee: "First payee");
        }

        await TxAddAsync(stack, space, otherId, "2026-12-01", "spending", 100, payee: "Other payee");
        string valid;
        using (var page = await TxListAsync(stack, space, accountId, "?pageSize=10"))
        {
            valid = page.RootElement.GetProperty("nextCursor").GetString()!;
        }

        const string someId = "0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c";
        var bad = new List<(string Label, string Query)>
        {
            ("one character", "?cursor=a"),
            ("not base64url", $"?cursor={Uri.EscapeDataString("!!!!")}"),
            ("only padding", $"?cursor={Uri.EscapeDataString("====")}"),
            ("97 characters", $"?cursor={new string('A', 97)}"),
            ("96 characters of nonsense", $"?cursor={new string('A', 96)}"),
            ("a valid cursor with padding", $"?cursor={Uri.EscapeDataString(valid + "=")}"),
            ("a valid cursor with a character appended", $"?cursor={valid}A"),
            ("19 nines as ticks", $"?cursor={TxCursor("2026-12-05", "9999999999999999999", someId)}"),
            ("20 nines as ticks", $"?cursor={TxCursor("2026-12-05", "99999999999999999999", someId)}"),
            ("ticks beyond the Instant range", $"?cursor={TxCursor("9999-12-31", "2534023008000000000", someId)}"),
            ("a negative tick count", $"?cursor={TxCursor("2026-12-05", "-1", someId)}"),
            ("a leading zero", $"?cursor={TxCursor("2026-12-05", "0123", someId)}"),
            ("month 13", $"?cursor={TxCursor("2026-13-45", "123", someId)}"),
            ("year 0", $"?cursor={TxCursor("0000-01-01", "123", someId)}"),
            ("2026-02-30", $"?cursor={TxCursor("2026-02-30", "123", someId)}"),
            ("the empty uuid", $"?cursor={TxCursor("2026-12-05", "123", Guid.Empty.ToString("D"))}"),
            ("a uuid that is not hex", $"?cursor={TxCursor("2026-12-05", "123", "zzzzzzzz-zzzz-zzzz-zzzz-zzzzzzzzzzzz")}"),
            ("two parts", $"?cursor={Base64Url.EncodeToString(Encoding.UTF8.GetBytes("2026-12-05|123"))}"),
            ("four parts", $"?cursor={Base64Url.EncodeToString(Encoding.UTF8.GetBytes("2026-12-05|123|" + someId + "|x"))}"),
            ("invalid UTF-8", $"?cursor={Base64Url.EncodeToString([0xFF, 0xFE, 0xFD, 0xFC])}"),
            ("given twice", $"?cursor={valid}&cursor={valid}"),
        };

        foreach (var (label, query) in bad)
        {
            using var response = await stack.SendAsync(HttpMethod.Get, $"{Accounts}/{accountId}/transactions{query}", space.Owner, space.Tenant);
            var text = await TxTextAsync(response);
            ((int)response.StatusCode).Should().BeLessThan(500, label);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, label);
            using var problem = JsonDocument.Parse(text);
            problem.RootElement.GetProperty("code").GetString().Should().Be("ledger.cursor_invalid", label);
            text.Should().NotContain("First payee", $"{label}: nothing is returned");
        }

        // An empty cursor is no cursor; a valid cursor from another account of the same space is only a position (no 500, only that account's rows).
        using (var empty = await TxListAsync(stack, space, accountId, "?cursor="))
        {
            empty.RootElement.GetProperty("items").GetArrayLength().Should().Be(12);
        }

        using var other = await TxListAsync(stack, space, otherId, $"?pageSize=10&cursor={valid}");
        other.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("payee").GetString()).Should().Equal("Other payee");
    }

    // ---- Story 7: parallel writes (the payee race, HTTP half) ----

    // Story 7, "Two adds of the same new payee [Q1 B]"; M413-03 (c): 16 identical names give one payee, "ACME" and "acme" give two, no 5xx, no lost transaction.
    [Fact]
    public async Task Two_adds_of_the_same_new_payee_make_one_payee_and_lose_no_transaction()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var first = await CreateAsync(stack, space, "Everyday");
        var second = await CreateAsync(stack, space, "Savings");
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var calls = Enumerable.Range(0, 16).Select(async i =>
        {
            await go.Task;
            using var response = await stack.SendAsync(
                HttpMethod.Post, Txs, space.Owner, space.Tenant,
                TxBody(i % 2 == 0 ? first : second, "2026-12-05", "spending", 100, "EUR", "Race payee"));
            return response.StatusCode;
        }).ToList();
        go.SetResult();
        var results = await Task.WhenAll(calls);

        results.Should().OnlyContain(status => status == HttpStatusCode.Created, "no 5xx and no lost transaction");
        (await stack.CountAsync("SELECT count(*) FROM ledger.payees WHERE name = 'Race payee'")).Should().Be(1);
        (await TxRowCountAsync(stack)).Should().Be(16);
        await TxAddAsync(stack, space, first, "2026-12-05", "spending", 100, payee: "ACME");
        await TxAddAsync(stack, space, first, "2026-12-05", "spending", 100, payee: "acme");
        (await stack.CountAsync("SELECT count(*) FROM ledger.payees WHERE lower(name) = 'acme'")).Should().Be(2, "the name matches exactly and case-sensitively");
    }

    // ---- Story 6 and NFR-99: the content canaries (M413-04 (d), (e)) ----

    private const string PayeeCanary = "PAYEE-4f2a";
    private const string NoteCanary = "NOTE-4f2a";
    private const string TxAmountCanary = "736451829";
    private const string TxDateCanary = "1993-04-17";
    private const string TxBadDateCanary = "1988-04-17";
    private const string CursorMarker = "CURSOR-4f2a";

    // Story 6 "The person id is in no response, URL, log or metric attribute of any transaction endpoint [NFR-95]", Story 8 "No content in the record", NFR-99 and
    // M413-04 (d): a payee, a note, an amount, a date and a person id never reach a log record (message, state, scopes, exception text), a span (name, tags,
    // events), a metric tag or a problem body of the transaction routes, on the success paths, the refusal paths and the failure paths (a failing audit append,
    // a forced check-constraint violation, and the EF Core error records of the parallel payee race). The race may not collide on a given run; the forced
    // violation always writes EF's CommandError and SaveChangesFailed records, so the scan is never vacuous.
    [Fact]
    public async Task The_payee_the_note_the_amount_the_date_and_the_person_id_never_reach_a_log_a_span_a_metric_tag_or_a_problem_body()
    {
        var logs = new ScopeAwareLogCapture();
        var faults = new AuditFaultSwitch();
        var clock = new FixedClock(ServerNow);
        await using var stack = await StartAtAsync(
            clock,
            services: ArmableAudit(faults),
            logging: logging =>
            {
                logging.SetMinimumLevel(LogLevel.Trace);
                logging.AddFilter<ScopeAwareLogCapture>(null, LogLevel.Trace);
                logging.AddProvider(logs);
            });
        var space = Space.New();
        var foreignSpace = Space.New();
        var first = await CreateAsync(stack, space, "Everyday");
        var second = await CreateAsync(stack, space, "Savings");
        await stack.ProvisionAsync(foreignSpace);
        var people = await stack.QueryAsync($"SELECT person_id::text FROM tenancy.memberships WHERE tenant_id = '{space.Tenant}'");
        people.Should().ContainSingle();
        var personIds = new[] { people[0], people[0].Replace("-", string.Empty, StringComparison.Ordinal) };

        // The statement's own span is not in the scan: a check constraint (not validated, so it only meets new and changed rows) that rejects a note
        // ending "NOTE-SAVE". Postgres' error detail for it would carry the failing row.
        await stack.QueryAsync("ALTER TABLE ledger.transactions ADD CONSTRAINT ck_canary_note CHECK (note IS NULL OR note NOT LIKE '%NOTE-SAVE%') NOT VALID");
        using var telemetry = new Telemetry();

        var problems = new List<string>();
        var bodies = new List<string>();
        var statuses = new List<HttpStatusCode>();
        var gate = new object();

        async Task<string> SendAsync(HttpMethod method, string path, Space who, string? body = null, bool confirm = false)
        {
            using var response = await stack.SendAsync(method, path, who.Owner, who.Tenant, body, headers: confirm ? TxConfirmed : null);
            var text = await TxTextAsync(response);
            var headerText = string.Join('\n', response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"));

            // The payee race calls this from 16 tasks at once.
            lock (gate)
            {
                statuses.Add(response.StatusCode);
                bodies.Add(text);
                bodies.Add(headerText);
                problems.Add(headerText);
                if ((int)response.StatusCode >= 400)
                {
                    problems.Add(text);
                }
            }

            return text;
        }

        static string IdOf(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("id").GetGuid().ToString("D");
        }

        static string VersionOf(string json)
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("version").GetString()!;
        }

        string Add(string accountId, string date, string payee, string? note, string currency = "EUR", long minor = 736451829, string direction = "income") =>
            TxBody(accountId, date, direction, minor, currency, payee, note);

        // Success paths: add, read, list, edit, move, delete, extend, undo, delete again.
        var created = await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxDateCanary, PayeeCanary, NoteCanary));
        var id = IdOf(created);
        var version = VersionOf(created);
        await SendAsync(HttpMethod.Get, $"{Txs}/{id}", space);
        await SendAsync(HttpMethod.Get, $"{Accounts}/{first}/transactions?pageSize=10", space);
        var edited = await SendAsync(
            HttpMethod.Put, $"{Txs}/{id}", space, TxEditBody(version, first, TxDateCanary, "income", 736451829, "EUR", PayeeCanary + " two", NoteCanary));
        version = VersionOf(edited);
        var moved = await SendAsync(
            HttpMethod.Put, $"{Txs}/{id}", space, TxEditBody(version, second, TxDateCanary, "income", 736451829, "EUR", PayeeCanary + " two", NoteCanary));
        version = VersionOf(moved);
        await SendAsync(HttpMethod.Delete, $"{Txs}/{id}", space, confirm: true);
        await SendAsync(HttpMethod.Post, $"{Txs}/{id}/undo-extension", space);
        await SendAsync(HttpMethod.Post, $"{Txs}/{id}/undo", space);
        var other = await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxDateCanary, PayeeCanary, NoteCanary, minor: 5, direction: "spending"));
        var otherId = IdOf(other);

        // Refusal paths: every business and schema refusal, with the canaries in the body.
        await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxDateCanary, PayeeCanary, NoteCanary, minor: 0));
        await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxDateCanary, PayeeCanary, NoteCanary, currency: "JPY"));
        await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxBadDateCanary, PayeeCanary, NoteCanary));
        await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxDateCanary, PayeeCanary + "\\u0001", NoteCanary));
        await SendAsync(HttpMethod.Post, Txs, space, TxRaw(first, extra: $"\"{PayeeCanary}\":{TxAmountCanary}"));
        await SendAsync(HttpMethod.Post, Txs, space, Add(second, TxDateCanary, PayeeCanary, NoteCanary, minor: 9007199254740991));
        await SendAsync(HttpMethod.Put, $"{Txs}/{id}", space, TxEditBody("999", first, TxDateCanary, "income", 736451829, "EUR", PayeeCanary, NoteCanary));
        await SendAsync(
            HttpMethod.Put, $"{Txs}/{otherId}", space, TxEditBody("1", first, TxDateCanary, "spending", 5, "EUR", PayeeCanary, NoteCanary));
        await SendAsync(HttpMethod.Delete, $"{Txs}/{otherId}", space);
        // A malformed cursor is a query value, and the host's request log (Microsoft.AspNetCore.Hosting.Diagnostics, Information, raised to Trace here) records
        // the full URL by design; a payee never travels in a URL. The cursor carries its own marker, which no refusal body may echo.
        await SendAsync(HttpMethod.Get, $"{Accounts}/{first}/transactions?pageSize=7&cursor={CursorMarker}", space);
        await SendAsync(HttpMethod.Get, $"{Accounts}/{first}/transactions?cursor={CursorMarker}", space);

        // A foreign space's calls with the canaries in the body: the generic 404.
        await SendAsync(HttpMethod.Get, $"{Txs}/{id}", foreignSpace);
        await SendAsync(
            HttpMethod.Put, $"{Txs}/{id}", foreignSpace, TxEditBody(version, first, TxDateCanary, "income", 736451829, "EUR", PayeeCanary, NoteCanary));
        await SendAsync(HttpMethod.Delete, $"{Txs}/{id}", foreignSpace, confirm: true);
        await SendAsync(HttpMethod.Post, $"{Txs}/{id}/undo", foreignSpace);
        await SendAsync(HttpMethod.Post, Txs, foreignSpace, Add(first, TxDateCanary, PayeeCanary, NoteCanary));

        // The undo expires: a deleted transaction past its deadline answers 410 (and never echoes anything).
        await SendAsync(HttpMethod.Delete, $"{Txs}/{otherId}", space, confirm: true);
        clock.Now = ServerNow + Duration.FromSeconds(61);
        await SendAsync(HttpMethod.Post, $"{Txs}/{otherId}/undo", space);
        await SendAsync(HttpMethod.Post, $"{Txs}/{otherId}/undo-extension", space);

        // Failure path 1: the audit append fails after the real append (the transaction rolls back, the host answers 500).
        var live = IdOf(await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxDateCanary, PayeeCanary, NoteCanary, minor: 7)));
        faults.Armed = true;
        await SendAsync(HttpMethod.Post, Txs, space, Add(first, TxDateCanary, PayeeCanary, NoteCanary, minor: 8));
        await SendAsync(HttpMethod.Delete, $"{Txs}/{live}", space, confirm: true);
        faults.Armed = false;

        // Failure path 2: SaveChanges fails on the check constraint added above (an add and an edit).
        var violating = Add(first, TxDateCanary, PayeeCanary, NoteCanary + " NOTE-SAVE", minor: 9);
        await SendAsync(HttpMethod.Post, Txs, space, violating);
        var liveVersion = VersionOf(await SendAsync(HttpMethod.Get, $"{Txs}/{live}", space));
        await SendAsync(
            HttpMethod.Put, $"{Txs}/{live}", space, TxEditBody(liveVersion, first, TxDateCanary, "income", 7, "EUR", PayeeCanary, NoteCanary + " NOTE-SAVE"));

        // Failure path 3: the payee race (16 adds of one new payee across the two accounts).
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var race = Enumerable.Range(0, 16).Select(async i =>
        {
            await go.Task;
            return await SendAsync(HttpMethod.Post, Txs, space, Add(i % 2 == 0 ? first : second, TxDateCanary, "RACE-" + PayeeCanary, NoteCanary, minor: 11));
        }).ToList();
        go.SetResult();
        await Task.WhenAll(race);

        // The scan is not vacuous: the paths ran and the capture saw them.
        statuses.Should().Contain([
            HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.NotFound,
            HttpStatusCode.Gone, HttpStatusCode.InternalServerError]);
        statuses.Count(s => (int)s >= 500).Should().Be(4, "two audit failures and two forced check violations, and the payee race ends in no 5xx");
        logs.Records.Should().Contain(r => r.Category.Contains("Ledger", StringComparison.Ordinal), "the Ledger's own log lines were captured");
        logs.Records.Should().Contain(r => r.ExceptionText != null, "the exception handler's log of a 500 was captured");
        logs.Records.Should().Contain(
            r => r.Category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) && r.ExceptionText != null,
            "EF Core's own error record of the forced check violation was captured");
        telemetry.Values.Should().Contain("decisya.ledger.operation=transaction_create");
        telemetry.Values.Should().Contain(v => v.StartsWith("Ledger.", StringComparison.Ordinal), "the module's spans were captured");

        foreach (var canary in new[] { PayeeCanary, NoteCanary, TxAmountCanary, TxDateCanary, TxBadDateCanary })
        {
            problems.Should().NotContain(s => s.Contains(canary, StringComparison.Ordinal), $"no refusal or failure body, and no header, may contain {canary}");
            logs.Records.Should().NotContain(r => r.Contains(canary), $"no log record (message, state, scopes, exception) may contain {canary}");
            telemetry.Values.Should().NotContain(v => v.Contains(canary, StringComparison.Ordinal), $"no span name, tag or event and no metric tag may contain {canary}");
        }

        problems.Should().NotContain(s => s.Contains(CursorMarker, StringComparison.Ordinal), "no refusal body echoes the malformed cursor");

        foreach (var person in personIds)
        {
            bodies.Should().NotContain(s => s.Contains(person, StringComparison.OrdinalIgnoreCase), "no response, URL or header holds the person id");
            logs.Records.Should().NotContain(r => r.Contains(person.ToLowerInvariant()) || r.Contains(person.ToUpperInvariant()), "no log record holds the person id");
            telemetry.Values.Should().NotContain(v => v.Contains(person, StringComparison.OrdinalIgnoreCase), "no span, event or metric tag holds the person id");
        }

        // The request counter's tags are exactly the three bounded ones, and the purge counter has none.
        var requests = telemetry.MetricPoints.Where(p => p.Meter == "Decisya.Ledger" && p.Instrument == "decisya.ledger.requests").ToList();
        requests.Should().NotBeEmpty();
        string[] operations =
        [
            "list", "get", "create", "rename", "currency_change", "opening_balance_correct", "delete", "transaction_create", "transaction_get",
            "transaction_update", "transaction_delete", "transaction_undo", "transaction_undo_extend", "transaction_list",
            "balance_adjustment_create",
        ];
        string[] results = ["ok", "refused", "error"];
        string[] reasons =
        [
            "none", "invalid", "forbidden", "not_found", "limit_reached", "currency_locked", "currency_unchanged", "opening_date_too_far",
            "opening_balance_unchanged", "has_transactions", "transaction_changed", "transaction_unchanged", "balance_out_of_range",
            "undo_expired", "undo_extension_limit", "confirmation_required",
            "balance_changed", "balance_unchanged", "adjustment_out_of_range", "transaction_kind_mismatch",
        ];
        foreach (var point in requests)
        {
            point.Tags.Keys.Should().BeEquivalentTo(["decisya.ledger.operation", "result", "decisya.ledger.reason"]);
            operations.Should().Contain(point.Tags["decisya.ledger.operation"]);
            results.Should().Contain(point.Tags["result"]);
            reasons.Should().Contain(point.Tags["decisya.ledger.reason"]);
        }

        telemetry.MetricPoints.Where(p => p.Instrument == "decisya.ledger.transactions.purged").Should().OnlyContain(p => p.Tags.Count == 0);
        telemetry.MetricPoints.SelectMany(p => p.Tags.Values).Should().NotContain(
            v => v.Contains(id, StringComparison.OrdinalIgnoreCase) || v.Contains(space.Tenant, StringComparison.OrdinalIgnoreCase) || v.Contains(first, StringComparison.OrdinalIgnoreCase),
            "no metric tag of any meter carries a transaction id, an account id or the tenant id");
    }

    // ---- R-413-6, real-host half ----

    // R-413-6 (real host): Program.cs turns ValidateScopes and ValidateOnBuild on in every environment, so a Production host that starts has resolved the
    // whole container; every transaction operation then resolves its handler or query from a request scope and answers (no singleton captures a scoped service).
    [Fact]
    public async Task The_real_host_starts_with_scope_validation_and_every_transaction_operation_resolves_from_a_request_scope()
    {
        await using var stack = await StartAtAsync(new FixedClock(ServerNow));
        var space = Space.New();
        var accountId = await CreateAsync(stack, space, "Everyday");

        var (id, version) = await TxAddAsync(stack, space, accountId, "2026-12-05", "spending", 4550);
        using (await TxGetAsync(stack, space, id))
        {
        }

        using (await TxListAsync(stack, space, accountId))
        {
        }

        version = await TxEditOkAsync(stack, space, id, version, accountId, "2026-12-05", "spending", 5000, "EUR", "Albert Heijn", null);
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
            using var body = await JsonAsync(undone);
            body.RootElement.GetProperty("version").GetString().Should().Be(version);
        }
    }
}

/// <summary>
/// Issue #413: the collection of <see cref="LedgerEndpointPostgresTests"/>. It does not run in parallel with other test classes: the class fires 16
/// requests at once and every test stack holds a pool of 24 connections against the one shared Postgres (100 connections for every database).
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class LedgerHttpHeavyGroup
{
    public const string Name = "LedgerHttpHeavy";
}
