using System.Net;
using Decisya.Modules.IdentityOps.Contracts;
using Microsoft.Extensions.Logging;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Stories 3 and 5, G2 rules R-P11 and R-P17 (link half), G3 M401-02 and M401-03, two tenants, on the real Api
/// host with the real resolver and real Postgres: an identity linked under tenant A that arrives with tenant B's claim gets the
/// generic 403, no second person or link is created, tenant A's row is unchanged, <c>persons.refused</c> rises by 1 and one fixed
/// warning is logged with no identity, tenant or person value; a token that claims the platform scope (lower and upper case)
/// gets the generic 403 whatever its role, creates no link and logs no claim value; a tenant user's link never has the platform
/// scope as its tenant.
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class IdentityLinkIsolationTests(TenancyDatabaseFixture database) : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public async Task An_identity_linked_under_tenant_A_gets_the_generic_403_under_tenant_B_and_creates_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new CapturingLoggerProvider();
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct, builder => builder.AddProvider(logs));
        using var counters = new IdentityOpsCounterProbe();
        var sub = "sub-" + Guid.NewGuid().ToString("N");
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        using (var first = await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(sub, tenantA.ToString()), ct))
        {
            first.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var before = await host.LinksOfAsync(sub, ct);

        using var refused = await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(sub, tenantB.ToString()), ct);

        await RealIdentityOpsHost.AssertGenericProblemAsync(refused, 403, ct);
        (await host.LinksOfAsync(sub, ct)).Should().Equal(before, "no second link, and tenant A's row is unchanged");
        host.Sink.PeopleOf(sub).Should().HaveCount(1, "no handler ran for the refused request");
        counters.Total(IdentityOpsCounterProbe.Refused).Should().Be(1);
        counters.Total(IdentityOpsCounterProbe.Provisioned).Should().Be(1, "only the first request provisioned");
        var warnings = logs.Records.Where(r => r.EventId == 8001).ToList();
        warnings.Should().ContainSingle();
        foreach (var canary in new[] { sub, tenantA.ToString(), tenantB.ToString(), before[0].Person.ToString() })
        {
            logs.Records.Should().NotContain(r => r.Contains(canary), "no log record holds an identity, tenant or person value");
        }
    }

    [Fact]
    public async Task A_lookup_for_tenant_B_never_returns_tenant_A_s_person_and_each_tenant_user_keeps_their_own()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var subA = "sub-" + Guid.NewGuid().ToString("N");
        var subB = "sub-" + Guid.NewGuid().ToString("N");

        using (await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(subA, tenantA.ToString()), ct))
        {
        }

        using (await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(subB, tenantB.ToString()), ct))
        {
        }

        using (await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(subB, tenantB.ToString()), ct))
        {
        }

        var linkA = (await host.LinksOfAsync(subA, ct)).Single();
        var linkB = (await host.LinksOfAsync(subB, ct)).Single();
        linkA.Tenant.Should().Be(tenantA);
        linkB.Tenant.Should().Be(tenantB);
        linkA.Person.Should().NotBe(linkB.Person);
        host.Sink.PeopleOf(subB).Select(p => p!.Value.ToCanonicalString()).Distinct().Should().Equal(linkB.Person.ToString("D"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_token_claiming_the_platform_scope_gets_the_generic_403_creates_no_link_and_logs_no_claim_value(bool upperCase)
    {
        var ct = TestContext.Current.CancellationToken;
        var logs = new CapturingLoggerProvider();
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct, builder => builder.AddProvider(logs));
        using var counters = new IdentityOpsCounterProbe();
        var sub = "sub-" + Guid.NewGuid().ToString("N");
        var claim = IdentityOpsScopes.Platform.Value.ToString("D");
        claim = upperCase ? claim.ToUpperInvariant() : claim;

        foreach (var token in new[] { host.TokenFor(sub, claim), host.AdminTokenForTenant(sub, claim) })
        {
            using var response = await host.GetAsync(RealIdentityOpsHost.PersonPath, token, ct);

            await RealIdentityOpsHost.AssertGenericProblemAsync(response, 403, ct);
        }

        (await host.TotalLinksAsync(ct)).Should().Be(0, "no link and no person id is created");
        counters.Total(IdentityOpsCounterProbe.Provisioned).Should().Be(0);
        host.Sink.Seen.Should().BeEmpty("no handler ran");
        logs.Records.Should().Contain(r => r.EventId == 2003, "the refusal is logged with its fixed text");
        logs.Records.Should().NotContain(r => r.Contains(sub), "the identity id is never logged");
        logs.Records.Should().NotContain(r => r.Contains(claim.ToLowerInvariant()), "the claim value is never logged");
        logs.Records.Should().NotContain(r => r.Contains(claim.ToUpperInvariant()), "the claim value is never logged");
    }

    [Fact]
    public async Task A_tenant_users_link_never_has_the_platform_scope_as_its_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        var sub = "sub-" + Guid.NewGuid().ToString("N");

        using (await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(sub, Guid.NewGuid().ToString()), ct))
        {
        }

        (await host.LinksOfAsync(sub, ct)).Single().Tenant.Should().NotBe(IdentityOpsScopes.Platform.Value);
    }
}
