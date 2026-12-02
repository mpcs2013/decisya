using System.Net.Http.Headers;
using System.Text.Json;

namespace Decisya.Identity.Tests;

/// <summary>
/// Story 1 (the Done-when) and G4-17-20: starts its own container (never the shared
/// <see cref="KeycloakRealmFixture"/> instance, which every other Integration test in this
/// project reads), restarts it against the same import, and proves neither start fails and
/// the realm survives. #374: the container is Ostium's fixture over Decisya's declaration, and
/// the restart is the package's <c>RestartAsync</c> (the same container, the same environment and
/// import; no data volume).
/// </summary>
[Trait("Category", "Integration")]
public sealed class RealmReimportTests : IAsyncDisposable
{
    private readonly KeycloakRealmFixture _keycloak = new();

    public async ValueTask DisposeAsync() => await _keycloak.DisposeAsync();

    [Fact]
    public async Task The_first_start_logs_the_realm_import_and_a_restart_keeps_the_realm_intact()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        await _keycloak.EnsureStartedAsync(cancellationToken);

        // The text form covers a single combined string and a (stdout, stderr) pair alike.
        var firstStartLogs = (await _keycloak.GetLogsAsync(cancellationToken)).ToString() ?? string.Empty;
        // G4 pins the observed 26.7.4 substring; either phrase covers a fresh admin
        // bootstrap or an existing-admin realm import (Testcontainers.Keycloak's own wait
        // strategy already waits for one of the two).
        var reportedImport = firstStartLogs.Contains("Imported realm", StringComparison.OrdinalIgnoreCase)
            || firstStartLogs.Contains("realm 'decisya'", StringComparison.OrdinalIgnoreCase)
            || firstStartLogs.Contains("Added user", StringComparison.OrdinalIgnoreCase);
        // G6-06: never paste the whole container log into an assertion message (G4-17-03).
        // A bounded excerpt (the lines that actually mention "realm", capped) is enough to
        // debug a failure without risking unbounded third-party output in test text or TRX.
        reportedImport.Should().BeTrue(
            "the first start's own log should report the decisya realm import; realm-mentioning lines:\n" +
            ExtractRealmLinesExcerpt(firstStartLogs));

        // G4 finding (kept): on a restart Keycloak never prints the first-start log line that
        // Testcontainers' wait strategy looks for. The package bounds that start and polls until
        // the realm is served, so a restart that works returns here and one that does not times out.
        await _keycloak.RestartAsync(cancellationToken);

        // Read the address again: Docker may map a new port after a restart.
        var baseAddress = _keycloak.BaseAddress;
        var token = await _keycloak.GetAdminAccessTokenAsync(cancellationToken);

        using var client = new HttpClient { BaseAddress = new Uri(baseAddress) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var realmResponse = await client.GetAsync("/admin/realms/decisya", cancellationToken);
        realmResponse.EnsureSuccessStatusCode();

        using var clientsResponse = await client.GetAsync("/admin/realms/decisya/clients?clientId=decisya-bff", cancellationToken);
        using var clientsDocument = JsonDocument.Parse(await clientsResponse.Content.ReadAsStringAsync(cancellationToken));
        clientsDocument.RootElement.GetArrayLength().Should().Be(1, "the decisya-bff client should survive the restart");

        using var usersResponse = await client.GetAsync("/admin/realms/decisya/users?briefRepresentation=false", cancellationToken);
        using var usersDocument = JsonDocument.Parse(await usersResponse.Content.ReadAsStringAsync(cancellationToken));
        usersDocument.RootElement.GetArrayLength().Should().Be(3, "all three seeded users should survive the restart");
    }

    /// <summary>G6-06: a bounded excerpt (at most <paramref name="maxLines"/> lines, only
    /// those mentioning "realm") instead of the whole container log, for use in an assertion
    /// message.</summary>
    private static string ExtractRealmLinesExcerpt(string logs, int maxLines = 20) =>
        string.Join('\n', logs
            .Split('\n')
            .Where(line => line.Contains("realm", StringComparison.OrdinalIgnoreCase))
            .Take(maxLines));
}
