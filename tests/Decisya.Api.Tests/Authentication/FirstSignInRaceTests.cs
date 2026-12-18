using System.Net;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Story 2 and G2 rule R-P16 (link half), NFR-96: 20 authenticated requests for one new identity arrive in
/// parallel on the real Api host with the real resolver and real Postgres, 20 times, each time with a new synthetic identity.
/// Every run gives exactly 1 link, 1 person id seen by all 20 requests (captured in-process), 0 responses with a 5xx, and
/// <c>persons.provisioned</c> up by exactly 1. One host and one database serve all runs (no extra container), the connection use
/// stays inside the module's own pool (20) and timeouts (5 s), and nothing is raised to hide a failure. The test runs alone in
/// <see cref="RealIdentityOpsTestGroup"/>: the counter is process-wide and the burst should not compete with other Api tests.
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class FirstSignInRaceTests(TenancyDatabaseFixture database) : IDisposable
{
    private const int ParallelRequests = 20;
    private const int Runs = 20;

    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public async Task Twenty_parallel_first_requests_give_one_link_one_person_id_and_no_5xx_over_twenty_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);
        using var counters = new IdentityOpsCounterProbe();

        for (var run = 0; run < Runs; run++)
        {
            var sub = "sub-" + Guid.NewGuid().ToString("N");
            var tenant = Guid.NewGuid();
            var token = host.TokenFor(sub, tenant.ToString());
            var before = counters.Total(IdentityOpsCounterProbe.Provisioned);

            var responses = await Task.WhenAll(Enumerable.Range(0, ParallelRequests)
                .Select(_ => Task.Run(() => host.GetAsync(RealIdentityOpsHost.PersonPath, token, ct), ct)));

            var statuses = responses.Select(response => response.StatusCode).ToList();
            foreach (var response in responses)
            {
                response.Dispose();
            }

            statuses.Should().OnlyContain(status => (int)status < 500, $"run {run}: no request ends in a 5xx");
            statuses.Should().OnlyContain(status => status == HttpStatusCode.OK, $"run {run}: every request succeeds");
            var links = await host.LinksOfAsync(sub, ct);
            links.Should().ContainSingle($"run {run}: exactly one link");
            links[0].Tenant.Should().Be(tenant);
            var people = host.Sink.PeopleOf(sub);
            people.Should().HaveCount(ParallelRequests, $"run {run}");
            people.Distinct().Should().ContainSingle($"run {run}: all requests see the same person id");
            people[0]!.Value.ToCanonicalString().Should().Be(links[0].Person.ToString("D"), $"run {run}: the person id is the one stored");
            (counters.Total(IdentityOpsCounterProbe.Provisioned) - before).Should().Be(1, $"run {run}: persons.provisioned rises by exactly 1");
        }
    }

    /// <summary>
    /// Issue #402, G2 rule R-P16 (membership half), NFR-96's race half, G1 Story 2: the same burst through a route that reaches the
    /// membership gate (<c>GET /api/tenancy/me</c>). Per run: 1 person id, 1 link, 1 membership naming that person (tenant created
    /// once), every response 200 and none a 5xx.
    /// </summary>
    [Fact]
    public async Task Twenty_parallel_first_requests_through_the_membership_gate_give_one_person_one_link_and_one_membership_over_twenty_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct);

        for (var run = 0; run < Runs; run++)
        {
            var sub = "sub-" + Guid.NewGuid().ToString("N");
            var tenant = Guid.NewGuid();
            var token = host.TokenFor(sub, tenant.ToString());

            var responses = await Task.WhenAll(Enumerable.Range(0, ParallelRequests)
                .Select(_ => Task.Run(() => host.GetAsync("/api/tenancy/me", token, ct), ct)));

            var statuses = responses.Select(response => response.StatusCode).ToList();
            foreach (var response in responses)
            {
                response.Dispose();
            }

            statuses.Should().OnlyContain(status => status == HttpStatusCode.OK, $"run {run}: every request succeeds, no 5xx");
            var links = await host.LinksOfAsync(sub, ct);
            links.Should().ContainSingle($"run {run}: exactly one link");
            var memberships = await host.MembershipPeopleAsync(tenant, ct);
            memberships.Should().ContainSingle($"run {run}: exactly one membership");
            memberships[0].Should().Be(links[0].Person, $"run {run}: the membership names the person of the link");
        }
    }
}
