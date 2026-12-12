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
    ];

    private const string EditBody =
        """{"version":"1","accountId":"0194a1c2-7d3e-7b4f-8a5c-1d2e3f4a5b6c","date":"2026-11-02","direction":"spending","amount":{"amountMinor":1250,"currency":"EUR"},"payee":"Canary payee","note":"Canary note"}""";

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
                    .Replace("{transactionId}", Guid.NewGuid().ToString("D"), StringComparison.Ordinal);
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
