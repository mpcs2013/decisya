using System.Net;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Identity;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Story 3 (scenarios 1 and 4), G2 "(Story 3)" and R-P11, on the real Api host with the real resolver and real
/// Postgres: a platform admin with no <c>tenant_id</c> claim gets one link under <c>IdentityOpsScopes.Platform</c> and
/// <c>ICurrentCaller.PersonId</c> equals its person; a caller with no tenant claim who is not an admin gets no lookup, no link and
/// no person (<c>PersonId</c> throws), and is refused on a tenant route as before.
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class PlatformScopeLinkTests(TenancyDatabaseFixture database) : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public async Task A_platform_admins_link_sits_under_the_platform_scope_and_the_caller_carries_its_person()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        var sub = "admin-" + Guid.NewGuid().ToString("N");

        using (var response = await host.GetAsync(RealIdentityOpsHost.PersonPath, host.AdminTokenFor(sub), ct))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var link = (await host.LinksOfAsync(sub, ct)).Should().ContainSingle().Subject;
        link.Tenant.Should().Be(IdentityOpsScopes.Platform.Value);
        var seen = host.Sink.PeopleOf(sub).Should().ContainSingle().Subject;
        seen.HasValue.Should().BeTrue();
        seen!.Value.Should().Be(PersonId.From(link.Person));

        using (var again = await host.GetAsync(RealIdentityOpsHost.PersonPath, host.AdminTokenFor(sub), ct))
        {
            again.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await host.LinksOfAsync(sub, ct)).Should().ContainSingle("the second request finds the same link");
    }

    [Fact]
    public async Task A_caller_with_no_tenant_claim_who_is_not_an_admin_gets_no_link_and_no_person_and_is_refused_on_a_tenant_route()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        var sub = "plain-" + Guid.NewGuid().ToString("N");
        var token = host.TokenFor(sub, tenant: null);

        using (var probe = await host.GetAsync(RealIdentityOpsHost.PersonPath, token, ct))
        {
            probe.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using var tenantRoute = await host.GetAsync("/api/tenancy/members", token, ct);

        await RealIdentityOpsHost.AssertGenericProblemAsync(tenantRoute, 403, ct);
        (await host.LinksOfAsync(sub, ct)).Should().BeEmpty("a tenant-less non-admin is never looked up and never linked");
        var people = host.Sink.PeopleOf(sub);
        people.Should().ContainSingle();
        people[0].HasValue.Should().BeFalse("PersonId throws for this caller");
    }
}
