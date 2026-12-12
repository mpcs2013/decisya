using System.Net;
using Decisya.SharedKernel.Identity;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Story 1 scenarios 1 and 2 on the real Api host with the real resolver and a real Postgres 18 database
/// (<see cref="RealIdentityOpsHost"/>): the first authenticated request mints exactly one person id and one link holding
/// the tenant claim and the identity id, the request completes as it did before, and 3 further requests add no row, see the
/// same person in-process and do not raise <c>persons.provisioned</c>. The person id is read from <c>ICurrentCaller</c> by a
/// test-only branch (the HTTP boundary refuses it, N-3).
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class FirstSignInTests(TenancyDatabaseFixture database) : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public async Task The_first_authenticated_request_mints_one_person_id_and_one_link_and_a_later_request_finds_the_same_person()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        using var counters = new IdentityOpsCounterProbe();
        var sub = "sub-" + Guid.NewGuid().ToString("N");
        var tenant = Guid.NewGuid();
        var token = host.TokenFor(sub, tenant.ToString());

        using (var first = await host.GetAsync("/api/tenancy/me", token, ct))
        {
            first.StatusCode.Should().Be(HttpStatusCode.OK, "the request completes as it did before this change");
        }

        var links = await host.LinksOfAsync(sub, ct);
        links.Should().ContainSingle();
        links[0].Tenant.Should().Be(tenant);
        PersonId.From(links[0].Person).IsInitialized.Should().BeTrue();
        counters.Total(IdentityOpsCounterProbe.Provisioned).Should().Be(1);

        for (var i = 0; i < 3; i++)
        {
            using var later = await host.GetAsync(RealIdentityOpsHost.PersonPath, token, ct);
            later.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await host.LinksOfAsync(sub, ct)).Should().Equal(links, "no row is added and the first one is unchanged");
        var seen = host.Sink.PeopleOf(sub);
        seen.Should().HaveCount(3);
        seen.Should().OnlyContain(person => person.HasValue && person.Value == PersonId.From(links[0].Person));
        counters.Total(IdentityOpsCounterProbe.Provisioned).Should().Be(1, "later requests do not provision");
        counters.MaximumTags.Should().Be(0, "no counter carries a tag");
    }

    [Fact]
    public async Task Two_identities_in_one_tenant_get_two_different_person_ids()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        var tenant = Guid.NewGuid().ToString();
        var one = "sub-" + Guid.NewGuid().ToString("N");
        var two = "sub-" + Guid.NewGuid().ToString("N");

        using (await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(one, tenant), ct))
        {
        }

        using (await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(two, tenant), ct))
        {
        }

        var first = (await host.LinksOfAsync(one, ct)).Single();
        var second = (await host.LinksOfAsync(two, ct)).Single();
        first.Person.Should().NotBe(second.Person);
        (await host.TotalLinksAsync(ct)).Should().Be(2);
    }
}
