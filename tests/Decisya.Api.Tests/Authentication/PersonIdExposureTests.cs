using System.Net;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #402, G2 rule R-P20 (NFR-95; G1 Story 6; G3 M402): a sweep of every route the Api maps, read from its
/// <c>EndpointDataSource</c>. Every route outside <c>/api/admin</c>, <c>/health</c> and <c>/alive</c> needs a canary scenario in the
/// catalogue below, or the test fails naming it. Two synthetic tenants with canary subs and real resolved persons (real resolver,
/// real Postgres); each route is called as each tenant with valid-looking and invalid input; no response body, header or
/// <c>Location</c> holds any canary person id (D, N and upper-case forms) or any canary sub, except that <c>GET /api/whoami</c> may
/// hold the caller's own sub (ADR-0028 decision 6). A response to A holds no value of B. The members items have exactly
/// <c>role</c> and <c>isCaller</c>.
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class PersonIdExposureTests(TenancyDatabaseFixture database) : IDisposable
{
    /// <summary>The catalogue: one entry per tenant-facing route (method, pattern), and the JSON body its calls carry.</summary>
    private static readonly (string Method, string Pattern, string? ValidBody)[] Catalogue =
    [
        ("GET", "/api/whoami", null),
        ("GET", "/api/capabilities", null),
        ("GET", "/api/tenancy/me", null),
        ("GET", "/api/tenancy/members", null),
        ("GET", "/api/ledger/accounts", null),
        ("GET", "/api/ledger/accounts/{accountId}", null),
        ("POST", "/api/ledger/accounts", """{"name":"Canary account","currency":"EUR","openingBalanceMinor":0}"""),
        ("PUT", "/api/ledger/accounts/{accountId}/name", """{"name":"Renamed"}"""),
        ("PUT", "/api/ledger/accounts/{accountId}/currency", """{"currency":"USD"}"""),
        ("PUT", "/api/ledger/accounts/{accountId}/opening-balance", """{"openingBalanceMinor":100}"""),
        ("DELETE", "/api/ledger/accounts/{accountId}", null),

        // Issue #413: the seven transaction operations. The ids are random, so each call reaches its real handler and
        // answers 404 or 400 (never a 5xx); the scan proves no person id or sub appears in any answer or header.
        ("POST", "/api/ledger/transactions", TransactionBody),
        ("GET", "/api/ledger/transactions/{transactionId}", null),
        ("PUT", "/api/ledger/transactions/{transactionId}", EditBody),
        ("DELETE", "/api/ledger/transactions/{transactionId}", null),
        ("POST", "/api/ledger/transactions/{transactionId}/undo", null),
        ("POST", "/api/ledger/transactions/{transactionId}/undo-extension", null),
        ("GET", "/api/ledger/accounts/{accountId}/transactions", null),

        // Issue #394: the two balance-adjustment operations (set a balance, edit an adjustment), same rule as above.
        ("POST", "/api/ledger/accounts/{accountId}/balance-adjustments", BalanceAdjustmentBody),
        ("PUT", "/api/ledger/transactions/{transactionId}/balance-adjustment", EditAdjustmentBody),

        // Issue #460: the nine category and sub-category operations, same rule as above.
        ("GET", "/api/ledger/categories", null),
        ("GET", "/api/ledger/categories/{categoryId}", null),
        ("POST", "/api/ledger/categories", CategoryNameBody),
        ("PUT", "/api/ledger/categories/{categoryId}/name", CategoryNameBody),
        ("DELETE", "/api/ledger/categories/{categoryId}", null),
        ("POST", "/api/ledger/categories/{categoryId}/subcategories", CategoryNameBody),
        ("PUT", "/api/ledger/subcategories/{subcategoryId}/name", CategoryNameBody),
        ("PUT", "/api/ledger/subcategories/{subcategoryId}/category", MoveBody),
        ("DELETE", "/api/ledger/subcategories/{subcategoryId}", null),

        // Issue #462: the two starter set answers (the decline reads no body), same rule as above.
        ("POST", "/api/ledger/category-starter-set/accept", """{"language":"en"}"""),
        ("POST", "/api/ledger/category-starter-set/decline", null),

        // Issue #463: the four favourite operations (no body is read), same rule as above.
        ("PUT", "/api/ledger/categories/{categoryId}/favourite", null),
        ("DELETE", "/api/ledger/categories/{categoryId}/favourite", null),
        ("PUT", "/api/ledger/subcategories/{subcategoryId}/favourite", null),
        ("DELETE", "/api/ledger/subcategories/{subcategoryId}/favourite", null),

        // Issue #477: the space's transaction search (a read by POST), same rule as above.
        ("POST", "/api/ledger/transactions/search", "{}"),
    ];

    private const string CategoryNameBody = """{"name":"Canary category"}""";

    private const string MoveBody = """{"categoryId":"0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c"}""";

    private const string BalanceAdjustmentBody =
        """{"newBalance":{"amountMinor":5000,"currency":"EUR"},"expectedBalance":{"amountMinor":1250,"currency":"EUR"}}""";

    private const string EditAdjustmentBody =
        """{"version":"1","accountId":"0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c","date":"2026-11-02","direction":"spending","amount":{"amountMinor":1250,"currency":"EUR"}}""";

    private const string EditBody =
        """{"version":"1","accountId":"0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c","date":"2026-11-02","direction":"spending","amount":{"amountMinor":1250,"currency":"EUR"},"payee":"Canary payee","note":"Canary note","categoryId":null,"subcategoryId":null}""";

    private const string TransactionBody =
        """{"accountId":"0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c","date":"2026-11-02","direction":"spending","amount":{"amountMinor":1250,"currency":"EUR"},"payee":"Canary payee","note":"Canary note"}""";

    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    private static bool InScope(string pattern) =>
        !pattern.StartsWith("/api/admin", StringComparison.OrdinalIgnoreCase)
        && !pattern.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
        && !pattern.StartsWith("/alive", StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string pattern) => pattern.TrimEnd('/').ToLowerInvariant();

    /// <summary>The routes (method and pattern) of the data source that no catalogue entry covers.</summary>
    private static List<string> Uncovered(IEnumerable<(string Method, string Pattern)> routes) =>
    [
        .. routes
            .Where(route => InScope(route.Pattern))
            .Where(route => !Catalogue.Any(entry =>
                string.Equals(entry.Method, route.Method, StringComparison.OrdinalIgnoreCase)
                && string.Equals(Normalize(entry.Pattern), Normalize(route.Pattern), StringComparison.Ordinal)))
            .Select(route => $"{route.Method} {route.Pattern} has no canary scenario"),
    ];

    private static List<(string Method, string Pattern)> MappedRoutes(IServiceProvider services) =>
    [
        .. services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(method => (method, endpoint.RoutePattern.RawText ?? string.Empty))),
    ];

    private static IEnumerable<string> Spellings(Guid person)
    {
        yield return person.ToString("D");
        yield return person.ToString("N");
        yield return person.ToString("D").ToUpperInvariant();
        yield return person.ToString("N").ToUpperInvariant();
    }

    [Fact]
    public async Task No_route_response_holds_a_canary_person_id_or_sub_and_every_route_has_a_scenario()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct, allModules: true);
        var subA = "sub-" + Guid.NewGuid().ToString("N");
        var subB = "sub-" + Guid.NewGuid().ToString("N");
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var callers = new[] { (Sub: subA, Tenant: tenantA), (Sub: subB, Tenant: tenantB) };

        // Provision both tenants and both persons (first request creates the link, the tenant and the Owner membership).
        foreach (var caller in callers)
        {
            using var provision = await host.GetAsync("/api/tenancy/me", host.TokenFor(caller.Sub, caller.Tenant.ToString()), ct);
            provision.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var persons = new List<Guid>();
        foreach (var caller in callers)
        {
            persons.Add((await host.LinksOfAsync(caller.Sub, ct)).Single().Person);
        }

        Uncovered(MappedRoutes(host.Services)).Should().BeEmpty("a new tenant-facing route needs a canary scenario here");

        foreach (var caller in callers)
        {
            var token = host.TokenFor(caller.Sub, caller.Tenant.ToString());
            foreach (var (method, pattern, validBody) in Catalogue)
            {
                var path = pattern
                    .Replace("{accountId}", Guid.NewGuid().ToString("D"), StringComparison.Ordinal)
                    .Replace("{transactionId}", Guid.NewGuid().ToString("D"), StringComparison.Ordinal)
                    .Replace("{categoryId}", Guid.NewGuid().ToString("D"), StringComparison.Ordinal)
                    .Replace("{subcategoryId}", Guid.NewGuid().ToString("D"), StringComparison.Ordinal);
                string?[] bodies = method is "POST" or "PUT" && validBody is not null ? [validBody, "{}", "{not json"] : [null];
                foreach (var body in bodies)
                {
                    using var response = await host.SendAsync(new HttpMethod(method), path, token, body, ct);
                    var text = await response.Content.ReadAsStringAsync(ct)
                        + string.Join('\n', response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"))
                        + string.Join('\n', response.Content.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"))
                        + (response.Headers.Location?.ToString() ?? string.Empty);

                    var label = $"{method} {pattern} as {(caller.Sub == subA ? "A" : "B")}";
                    ((int)response.StatusCode).Should().BeLessThan(
                        500, $"{label}: a 5xx means the route never reached its real handler, so the scan below would prove nothing");
                    foreach (var forbidden in persons.SelectMany(Spellings))
                    {
                        text.Should().NotContain(forbidden, $"{label}: no person id");
                    }

                    var subs = pattern == "/api/whoami" ? callers.Select(c => c.Sub).Where(s => s != caller.Sub) : callers.Select(c => c.Sub);
                    foreach (var sub in subs)
                    {
                        text.Should().NotContain(sub, $"{label}: no identity id (whoami may hold only the caller's own)");
                    }

                    var otherTenant = caller.Tenant == tenantA ? tenantB : tenantA;
                    text.Should().NotContain(otherTenant.ToString("D"), $"{label}: a response to one tenant holds no value of the other");
                }
            }

            using var members = await host.GetAsync("/api/tenancy/members", token, ct);
            using var document = System.Text.Json.JsonDocument.Parse(await members.Content.ReadAsStringAsync(ct));
            foreach (var item in document.RootElement.GetProperty("members").EnumerateArray())
            {
                item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["role", "isCaller"]);
            }
        }
    }

    /// <summary>
    /// Issue #413, G3 M413-04 (e) and G1 Story 6 "The person id is in no response, URL, log or metric attribute of any transaction endpoint" [NFR-95]: the
    /// sweep above reaches the seven new routes with random ids, so it proves 404 and 400 answers only. Here each tenant owns a real account and a real
    /// transaction, so every transaction route answers 2xx as well (add, read, list, edit, delete, extend, undo), and a foreign caller's calls answer the
    /// generic 404. No body, header or <c>Location</c> holds a canary person id (D, N and upper-case forms), a canary sub, or the other tenant's id.
    /// </summary>
    [Fact]
    public async Task No_transaction_route_response_holds_a_canary_person_id_or_sub_with_real_transactions_as_each_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct, allModules: true);
        try
        {
            var callers = new[]
            {
                (Sub: "sub-" + Guid.NewGuid().ToString("N"), Tenant: Guid.NewGuid()),
                (Sub: "sub-" + Guid.NewGuid().ToString("N"), Tenant: Guid.NewGuid()),
            };
            var confirm = new Dictionary<string, string> { ["Decisya-Confirm"] = "delete" };
            var persons = new List<Guid>();
            foreach (var caller in callers)
            {
                using var provision = await host.GetAsync("/api/tenancy/me", host.TokenFor(caller.Sub, caller.Tenant.ToString()), ct);
                provision.StatusCode.Should().Be(HttpStatusCode.OK);
                persons.Add((await host.LinksOfAsync(caller.Sub, ct)).Single().Person);
            }

            var scanned = new List<(string Label, int Caller, string Text)>();

            async Task<(HttpStatusCode Status, string Body)> CallAsync(
                string label, int callerIndex, HttpMethod method, string path, string? body = null, bool withConfirm = false)
            {
                var caller = callers[callerIndex];
                using var response = await host.SendAsync(
                    method, path, host.TokenFor(caller.Sub, caller.Tenant.ToString()), body, ct, withConfirm ? confirm : null);
                var text = await response.Content.ReadAsStringAsync(ct);
                scanned.Add((label, callerIndex, text
                    + string.Join('\n', response.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"))
                    + string.Join('\n', response.Content.Headers.Select(h => $"{h.Key}: {string.Join(',', h.Value)}"))
                    + (response.Headers.Location?.ToString() ?? string.Empty)));
                return (response.StatusCode, text);
            }

            static string Member(string json, string name)
            {
                using var document = System.Text.Json.JsonDocument.Parse(json);
                return document.RootElement.GetProperty(name).ValueKind == System.Text.Json.JsonValueKind.String
                    ? document.RootElement.GetProperty(name).GetString()!
                    : document.RootElement.GetProperty(name).GetRawText();
            }

            var accounts = new string[callers.Length];
            var transactions = new string[callers.Length];
            for (var index = 0; index < callers.Length; index++)
            {
                var who = index == 0 ? "A" : "B";
                var account = await CallAsync($"{who} add account", index, HttpMethod.Post, "/api/ledger/accounts", """{"name":"Canary account","currency":"EUR"}""");
                account.Status.Should().Be(HttpStatusCode.Created);
                accounts[index] = Member(account.Body, "id");

                var added = await CallAsync(
                    $"{who} add", index, HttpMethod.Post, "/api/ledger/transactions",
                    $$"""{"accountId":"{{accounts[index]}}","date":"2026-11-02","direction":"spending","amount":{"amountMinor":1250,"currency":"EUR"},"payee":"Canary payee","note":"Canary note"}""");
                added.Status.Should().Be(HttpStatusCode.Created);
                transactions[index] = Member(added.Body, "id");
                Member(added.Body, "createdBy").Should().Be("you");
                var version = Member(added.Body, "version");

                (await CallAsync($"{who} read", index, HttpMethod.Get, $"/api/ledger/transactions/{transactions[index]}")).Status.Should().Be(HttpStatusCode.OK);
                (await CallAsync($"{who} list", index, HttpMethod.Get, $"/api/ledger/accounts/{accounts[index]}/transactions")).Status.Should().Be(HttpStatusCode.OK);
                (await CallAsync(
                    $"{who} edit", index, HttpMethod.Put, $"/api/ledger/transactions/{transactions[index]}",
                    $$"""{"version":"{{version}}","accountId":"{{accounts[index]}}","date":"2026-11-03","direction":"spending","amount":{"amountMinor":1300,"currency":"EUR"},"payee":"Canary payee","note":null,"categoryId":null,"subcategoryId":null}""")).Status
                    .Should().Be(HttpStatusCode.OK);
                (await CallAsync($"{who} delete", index, HttpMethod.Delete, $"/api/ledger/transactions/{transactions[index]}", withConfirm: true)).Status.Should().Be(HttpStatusCode.OK);
                (await CallAsync($"{who} extend", index, HttpMethod.Post, $"/api/ledger/transactions/{transactions[index]}/undo-extension")).Status.Should().Be(HttpStatusCode.OK);
                (await CallAsync($"{who} undo", index, HttpMethod.Post, $"/api/ledger/transactions/{transactions[index]}/undo")).Status.Should().Be(HttpStatusCode.OK);
                var found = await CallAsync($"{who} search", index, HttpMethod.Post, "/api/ledger/transactions/search", "{}");
                found.Status.Should().Be(HttpStatusCode.OK);
                Member(found.Body, "total").Should().Be("1");
            }

            // Each caller against the other's account and transaction: the generic 404 on every route.
            for (var index = 0; index < callers.Length; index++)
            {
                var other = 1 - index;
                var who = index == 0 ? "A" : "B";
                var foreignTransaction = $"/api/ledger/transactions/{transactions[other]}";
                (await CallAsync($"{who} foreign read", index, HttpMethod.Get, foreignTransaction)).Status.Should().Be(HttpStatusCode.NotFound);
                (await CallAsync($"{who} foreign list", index, HttpMethod.Get, $"/api/ledger/accounts/{accounts[other]}/transactions")).Status.Should().Be(HttpStatusCode.NotFound);
                (await CallAsync($"{who} foreign delete", index, HttpMethod.Delete, foreignTransaction, withConfirm: true)).Status.Should().Be(HttpStatusCode.NotFound);
                (await CallAsync($"{who} foreign undo", index, HttpMethod.Post, $"{foreignTransaction}/undo")).Status.Should().Be(HttpStatusCode.NotFound);
                (await CallAsync($"{who} foreign extend", index, HttpMethod.Post, $"{foreignTransaction}/undo-extension")).Status.Should().Be(HttpStatusCode.NotFound);
                (await CallAsync(
                    $"{who} foreign add", index, HttpMethod.Post, "/api/ledger/transactions",
                    $$"""{"accountId":"{{accounts[other]}}","date":"2026-11-02","direction":"spending","amount":{"amountMinor":1,"currency":"EUR"},"payee":"Canary payee","note":null}""")).Status
                    .Should().Be(HttpStatusCode.NotFound);
            }

            scanned.Should().HaveCount(30, "the scan is not vacuous: nine calls and six foreign calls per tenant");
            foreach (var (label, callerIndex, text) in scanned)
            {
                foreach (var forbidden in persons.SelectMany(Spellings))
                {
                    text.Should().NotContain(forbidden, $"{label}: no person id");
                }

                foreach (var caller in callers)
                {
                    text.Should().NotContain(caller.Sub, $"{label}: no identity id");
                }

                text.Should().NotContain(callers[1 - callerIndex].Tenant.ToString("D"), $"{label}: a response to one tenant holds no value of the other");
                text.Should().NotContain(callers[1 - callerIndex].Tenant.ToString("N"), $"{label}: a response to one tenant holds no value of the other");
            }
        }
        finally
        {
            // The host's dispose closes every pool form of its database (NpgsqlPools.ClearAllForms).
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task Whoami_returns_the_callers_own_sub_and_no_person_id()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        var sub = "sub-" + Guid.NewGuid().ToString("N");
        var tenant = Guid.NewGuid();
        var token = host.TokenFor(sub, tenant.ToString());

        using var response = await host.GetAsync("/api/whoami", token, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        text.Should().Contain(sub, "ADR-0028 decision 6: whoami keeps returning the caller's own identity id");
        foreach (var person in (await host.LinksOfAsync(sub, ct)).Select(l => l.Person).SelectMany(Spellings))
        {
            text.Should().NotContain(person);
        }
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void Red_a_synthetic_route_added_to_the_data_source_fails_and_is_named()
    {
        (string Method, string Pattern)[] routes =
        [
            ("GET", "/api/whoami"),
            ("GET", "/api/admin/anything"),
            ("GET", "/health"),
            ("GET", "/api/synthetic/people"),
        ];

        Uncovered(routes).Should().ContainSingle().Which.Should().Contain("/api/synthetic/people");
    }
}
