using System.Net;
using System.Net.Http.Headers;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Stories 3, 5 and 7 and G2 rule R-P11, at the middleware (no database: the resolver is a recording double and
/// the terminal test branch stands for "a handler ran"): a claim equal to the platform scope, in any case, is refused with the
/// generic 403 before routing with no resolver call and log 2003; a platform admin is resolved under the platform scope; a
/// tenant-less non-admin gets no resolver call; a sub the resolver input refuses gets the generic 403 (log 2005) with no call;
/// a refused resolution is the generic 403; a resolver failure is the generic 500 and no handler runs.
/// </summary>
[Trait("Category", "Unit")]
public sealed class CallerContextPersonResolutionTests : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    private sealed class RecordingResolver : IPersonResolver
    {
        public List<TenantResolution> Scopes { get; } = [];

        public PersonResolutionStatus Status { get; set; } = PersonResolutionStatus.Provisioned;

        public bool Fail { get; set; }

        public Task<PersonResolution> ResolveOrProvisionAsync(TenantResolution scope, IdentitySubject subject, CancellationToken cancellationToken)
        {
            Scopes.Add(scope);
            if (Fail)
            {
                throw new InvalidOperationException("identity_ops is down (test double)");
            }

            return Task.FromResult(Status == PersonResolutionStatus.Refused
                ? new PersonResolution(Status, default)
                : new PersonResolution(Status, PersonId.From(Guid.NewGuid())));
        }
    }

    private (Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Factory, RecordingResolver Resolver, CapturingLoggerProvider Logs) Start()
    {
        var resolver = new RecordingResolver();
        var logs = new CapturingLoggerProvider();
        var factory = ApiTestFactory.Create(
            _issuer,
            testEndpointsCanary: "unused-canary",
            configureLogging: builder => builder.AddProvider(logs),
            configureServices: services =>
            {
                services.RemoveAll<IPersonResolver>();
                services.AddSingleton<IPersonResolver>(resolver);
            });
        return (factory, resolver, logs);
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string token, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, TestOnlyEndpointsStartupFilter.ConnectionPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task AssertGeneric403Async(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = System.Text.Json.JsonDocument.Parse(body);
        document.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["type", "title", "status", "traceId"]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task A_token_claiming_the_platform_scope_gets_the_generic_403_before_routing_with_no_resolver_call(bool upperCase, bool asAdmin)
    {
        var ct = TestContext.Current.CancellationToken;
        var (factory, resolver, logs) = Start();
        await using var hostScope = factory;
        using var client = factory.CreateClient();
        var claim = IdentityOpsScopes.Platform.Value.ToString("D");
        claim = upperCase ? claim.ToUpperInvariant() : claim;
        var sub = "sub-" + Guid.NewGuid().ToString("N");
        var claims = _issuer.DefaultClaims(subject: sub);
        claims["tenant_id"] = claim;
        if (asAdmin)
        {
            claims["roles"] = new[] { "platform-admin" };
        }

        var token = Ostium.Authentication.Jwt.Testing.TestTokenIssuer.IssueToken(claims, _issuer.RsaSigningKey, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256);

        using var response = await GetAsync(client, token, ct);

        await AssertGeneric403Async(response, ct);
        resolver.Scopes.Should().BeEmpty("the resolver is never called for a platform-scope claim");
        logs.Records.Should().Contain(r => r.EventId == 2003);
        logs.Records.Should().NotContain(r => r.Contains(sub)).And.NotContain(r => r.Contains(claim.ToLowerInvariant()));
    }

    [Fact]
    public async Task A_platform_admin_is_resolved_under_the_platform_scope_and_reaches_the_handler()
    {
        var ct = TestContext.Current.CancellationToken;
        var (factory, resolver, _) = Start();
        await using var hostScope = factory;
        using var client = factory.CreateClient();
        var claims = _issuer.DefaultClaims(subject: "admin-" + Guid.NewGuid().ToString("N"));
        claims["roles"] = new[] { "platform-admin" };
        var token = Ostium.Authentication.Jwt.Testing.TestTokenIssuer.IssueToken(claims, _issuer.RsaSigningKey, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256);

        using var response = await GetAsync(client, token, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var scope = resolver.Scopes.Should().ContainSingle().Subject;
        scope.Kind.Should().Be(TenantResolutionKind.Tenant);
        scope.TenantId.Should().Be(IdentityOpsScopes.Platform);
    }

    [Fact]
    public async Task A_tenant_caller_is_resolved_under_the_claim_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var (factory, resolver, _) = Start();
        await using var hostScope = factory;
        using var client = factory.CreateClient();
        var tenant = TenantId.From(Guid.NewGuid());

        using var response = await GetAsync(client, _issuer.IssueAccessToken("sub-" + Guid.NewGuid().ToString("N"), DecisyaTestTokens.Tenant(tenant.Value.ToString())), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        resolver.Scopes.Should().ContainSingle().Which.TenantId.Should().Be(tenant);
    }

    [Fact]
    public async Task A_tenant_less_non_admin_gets_no_resolver_call()
    {
        var ct = TestContext.Current.CancellationToken;
        var (factory, resolver, _) = Start();
        await using var hostScope = factory;
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, _issuer.IssueAccessToken("sub-" + Guid.NewGuid().ToString("N"), DecisyaTestTokens.Tenant(null)), ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        resolver.Scopes.Should().BeEmpty();
    }

    [Theory]
    [InlineData("padded ")]
    [InlineData("tab\there")]
    public async Task A_sub_the_resolver_input_refuses_gets_the_generic_403_and_no_resolver_call(string sub)
    {
        var ct = TestContext.Current.CancellationToken;
        var (factory, resolver, _) = Start();
        await using var hostScope = factory;
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, _issuer.IssueAccessToken(sub, DecisyaTestTokens.Tenant(Guid.NewGuid().ToString())), ct);

        await AssertGeneric403Async(response, ct);
        resolver.Scopes.Should().BeEmpty();
    }

    [Fact]
    public async Task A_refused_resolution_is_the_generic_403_and_no_handler_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        var (factory, resolver, _) = Start();
        await using var hostScope = factory;
        resolver.Status = PersonResolutionStatus.Refused;
        using var client = factory.CreateClient();

        using var response = await GetAsync(client, _issuer.IssueAccessToken("sub-" + Guid.NewGuid().ToString("N"), DecisyaTestTokens.Tenant(Guid.NewGuid().ToString())), ct);

        await AssertGeneric403Async(response, ct);
        resolver.Scopes.Should().ContainSingle();
    }

    [Fact]
    public async Task A_resolver_failure_is_the_generic_500_with_no_detail_and_no_handler_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        var (factory, resolver, logs) = Start();
        await using var hostScope = factory;
        resolver.Fail = true;
        using var client = factory.CreateClient();
        var sub = "sub-" + Guid.NewGuid().ToString("N");

        using var response = await GetAsync(client, _issuer.IssueAccessToken(sub, DecisyaTestTokens.Tenant(Guid.NewGuid().ToString())), ct);

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync(ct);
        body.Should().NotContain("identity_ops is down").And.NotContain(sub);
        logs.Records.Should().Contain(r => r.Level >= LogLevel.Error && r.Contains("identity_ops is down"), "the full detail goes to the log");
        logs.Records.Should().NotContain(r => r.Contains(sub));
    }
}
