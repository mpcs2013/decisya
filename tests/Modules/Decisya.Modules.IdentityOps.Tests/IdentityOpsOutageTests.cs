using System.Security.Cryptography;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Npgsql;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>
/// Issue #401, G1 Story 7 and NFR-97, resolver side: when the <c>identity_ops</c> login breaks (the role goes <c>NOLOGIN</c>
/// and its backends are terminated) the resolver throws, counts the failure and creates no link and no person id, and the next
/// call after the role is restored succeeds with no restart. The role is a random, per-test role (never the Migrator's), and the
/// test alters a cluster-wide role, so it runs in the serial collection. The generic 500 at the Api is
/// <c>IdentityOpsOutageTests</c> in Decisya.Api.Tests.
/// </summary>
[Trait("Category", "Integration")]
[Collection(SerialTestGroup.Name)]
public sealed class IdentityOpsOutageTests(PostgresFixture pg)
{
    [Fact]
    public async Task A_broken_identity_ops_login_fails_the_resolution_without_a_link_and_recovers_with_no_manual_step()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var role = "t_io_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));
        await IdentityOpsHarness.ExecuteAsync(owner, $"CREATE ROLE {role} LOGIN PASSWORD '{password}'", ct);
        await IdentityOpsHarness.ExecuteAsync(owner, $"GRANT USAGE ON SCHEMA identity_ops TO {role}", ct);
        await IdentityOpsHarness.ExecuteAsync(owner, $"GRANT SELECT, INSERT ON identity_ops.identity_links TO {role}", ct);
        var asRole = new NpgsqlConnectionStringBuilder(owner) { Username = role, Password = password }.ConnectionString;
        var resolver = IdentityOpsHarness.Resolver(asRole);
        var scope = IdentityOpsHarness.NewTenant();
        var subject = IdentityOpsHarness.NewSubject();
        using var counters = new IdentityOpsHarness.CounterListener();

        (await resolver.ResolveOrProvisionAsync(scope, IdentityOpsHarness.NewSubject(), ct)).Status.Should().Be(PersonResolutionStatus.Provisioned);

        await IdentityOpsHarness.ExecuteAsync(owner, $"ALTER ROLE {role} NOLOGIN", ct);
        await IdentityOpsHarness.ExecuteAsync(
            owner, $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename = '{role}'", ct);
        var failing = () => resolver.ResolveOrProvisionAsync(scope, subject, ct);

        await failing.Should().ThrowAsync<Exception>("the store is down: no person is returned");
        (await IdentityOpsHarness.RowsForIdentityAsync(owner, subject, ct)).Should().Be(0, "no link was created during the outage");
        counters.Total(IdentityOpsHarness.Failed).Should().BeGreaterThanOrEqualTo(1);

        await IdentityOpsHarness.ExecuteAsync(owner, $"ALTER ROLE {role} LOGIN", ct);
        var recovered = await resolver.ResolveOrProvisionAsync(scope, subject, ct);

        recovered.Status.Should().Be(PersonResolutionStatus.Provisioned, "the next request succeeds with no restart and no manual step");
        (await IdentityOpsHarness.RowsForIdentityAsync(owner, subject, ct)).Should().Be(1);
    }
}
