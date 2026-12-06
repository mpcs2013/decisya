namespace Decisya.Identity.Tests;

/// <summary>
/// #375 G3 T375-09: the output rule of the realm-file guard scan, on planted files in a temporary folder. The
/// guard is configured once, in <see cref="DecisyaRealmGuard"/>; the case table, the exemption list and the one
/// repository scan are in <see cref="RealmGuardTests"/>. This file sits under <c>tests/</c>, which the guard
/// exempts, so it may spell the realm file name.
/// </summary>
/// <remarks>
/// Output rule: failure text holds repository-relative paths and the ids <c>realm-guard.offends</c>,
/// <c>realm-guard.skipped</c> and <c>realm-guard.missing</c>, never a line of a scanned file.
/// </remarks>
[Trait("Category", "Unit")]
public sealed class OstiumRealmGuardTests
{
    /// <summary>
    /// G3 T375-09: a file that names the realm file and holds a secret-shaped value offends, and the value
    /// never reaches the failure text, the scan result's text, or the offending path list.
    /// </summary>
    [Fact]
    public void A_secret_shaped_value_in_an_offending_file_never_reaches_the_failure_text()
    {
        var canary = Canaries.SecretShaped(32);
        var root = Path.Combine(Path.GetTempPath(), "decisya-guard-canary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(
                Path.Combine(root, "leak.txt"), $"seed from {DecisyaRealmGuard.RealmFileName} with {canary}\n");

            var result = DecisyaRealmGuard.Create().Scan(root, ["leak.txt"]);
            var failure = DecisyaRealmGuard.DescribeScan(result);

            result.OffendingPaths.Should().Equal(["leak.txt"], "the planted file names the realm file, outside every exemption");
            failure.Should().Contain("realm-guard.offends: leak.txt");
            failure.Should().NotContain(canary);
            result.ToString().Should().NotContain(canary);
            string.Join(' ', result.OffendingPaths).Should().NotContain(canary);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void The_canary_scan_is_not_vacuous_a_clean_file_does_not_offend()
    {
        var root = Path.Combine(Path.GetTempPath(), "decisya-guard-canary-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "clean.txt"), "nothing to see here\n");

            var result = DecisyaRealmGuard.Create().Scan(root, ["clean.txt"]);

            result.IsClean.Should().BeTrue(DecisyaRealmGuard.DescribeScan(result));
            result.ScannedCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
