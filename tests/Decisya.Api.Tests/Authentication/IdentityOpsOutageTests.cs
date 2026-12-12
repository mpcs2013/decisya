using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Story 7, NFR-97 and G2 "(NFR-97)": with <c>identity_ops</c> broken (a random, per-test role goes
/// <c>NOLOGIN</c> and its backends are terminated; the Migrator's roles are untouched) an authenticated tenant request is refused
/// with the generic 500 (status, title and trace id only), no handler runs, no link and no person id is created,
/// <c>resolutions.failed</c> rises, and the log holds the failure with no identity value. Restoring the role needs no Api restart:
/// the next request succeeds. The test alters a cluster-wide role, so it runs alone in <see cref="RealIdentityOpsTestGroup"/>.
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class IdentityOpsOutageTests(TenancyDatabaseFixture database) : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    private static async Task ExecuteAsync(string ownerConnectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(ownerConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
#pragma warning disable CA2100 // every call site passes a string built from generated hex only.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [Fact]
    public async Task When_identity_ops_is_down_a_tenant_request_gets_the_generic_500_runs_no_handler_creates_no_link_and_recovers_with_no_restart()
    {
        var ct = TestContext.Current.CancellationToken;
        var role = "t_io_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));
        var logs = new CapturingLoggerProvider();
        await using var host = await RealIdentityOpsHost.StartAsync(
            database,
            _issuer,
            ct,
            builder => builder.AddProvider(logs),
            ownerString => new NpgsqlConnectionStringBuilder(ownerString) { Username = role, Password = password }.ConnectionString);
        var owner = host.OwnerConnectionString;
        await ExecuteAsync(owner, $"CREATE ROLE {role} LOGIN PASSWORD '{password}'", ct);
        await ExecuteAsync(owner, $"GRANT USAGE ON SCHEMA identity_ops TO {role}", ct);
        await ExecuteAsync(owner, $"GRANT SELECT, INSERT ON identity_ops.identity_links TO {role}", ct);
        using var counters = new IdentityOpsCounterProbe();
        var warm = "sub-" + Guid.NewGuid().ToString("N");
        var canary = "sub-" + Guid.NewGuid().ToString("N");
        var tenant = Guid.NewGuid().ToString();

        using (var ok = await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(warm, tenant), ct))
        {
            ok.StatusCode.Should().Be(HttpStatusCode.OK, "the store is up");
        }

        await ExecuteAsync(owner, $"ALTER ROLE {role} NOLOGIN", ct);
        await ExecuteAsync(owner, $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE usename = '{role}'", ct);

        using (var down = await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(canary, tenant), ct))
        {
            await RealIdentityOpsHost.AssertGenericProblemAsync(down, 500, ct);
        }

        host.Sink.PeopleOf(canary).Should().BeEmpty("no handler ran");
        (await host.LinksOfAsync(canary, ct)).Should().BeEmpty("no link and no person id was created");
        counters.Total(IdentityOpsCounterProbe.Failed).Should().BeGreaterThanOrEqualTo(1);
        logs.Records.Should().Contain(r => r.Level >= LogLevel.Error, "the exception handler logs the failure with its trace id");
        logs.Records.Should().NotContain(r => r.Contains(canary), "no log line holds the identity id");

        await ExecuteAsync(owner, $"ALTER ROLE {role} LOGIN", ct);

        using (var recovered = await host.GetAsync(RealIdentityOpsHost.PersonPath, host.TokenFor(canary, tenant), ct))
        {
            recovered.StatusCode.Should().Be(HttpStatusCode.OK, "the next request succeeds with no restart and no manual step");
        }

        (await host.LinksOfAsync(canary, ct)).Should().ContainSingle();
        host.Sink.PeopleOf(canary).Should().ContainSingle();
    }
}
