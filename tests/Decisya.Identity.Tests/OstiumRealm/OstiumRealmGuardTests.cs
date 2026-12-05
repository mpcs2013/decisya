using Ostium.Keycloak.Realm;
using OstiumGuard = Ostium.Keycloak.Realm.RealmGuard;

namespace Decisya.Identity.Tests;

/// <summary>
/// #375 G3 M-3 and D-3 input: <c>Ostium.Keycloak.Realm</c>'s realm-file guard engine, configured for
/// Decisya, next to <see cref="RealmGuard"/> (Decisya's own, unchanged, with its own tests). Nothing of
/// Decisya's is deleted or relabelled. Every row of <c>realm-guard-cases.json</c> runs through both
/// engines; a disagreement fails the comparison and lists each differing row with both verdicts. This
/// file sits under <c>tests/</c>, which both guards exempt, so it may spell the realm file name.
/// </summary>
/// <remarks>
/// Output rule (G3 T375-09): failure text holds repository-relative paths and the ids
/// <c>realm-guard.offends</c>, <c>realm-guard.skipped</c> and <c>realm-guard.missing</c>, never a line
/// of a scanned file. A case table row is reported by index and path only.
/// </remarks>
[Trait("Category", "Unit")]
public sealed class OstiumRealmGuardTests
{
    private const string RealmFileName = "decisya-realm.json";

    private const string StackOverlayPath = "deploy/compose/docker-compose.stack.yaml";

    private const string StackGuardsPath = "deploy/compose/stackguards.py";

    /// <summary>The production realm file's name, the one file the overlay may mount into the import directory.</summary>
    private const string ProductionRealmTargetFile = "realm-decisya.json";

    /// <summary>Launch markers that make a mention of the import directory in <c>stackguards.py</c> a launch path (as <see cref="RealmGuard"/>).</summary>
    private static readonly string[] StackGuardsLaunchMarkers =
        ["subprocess", "os.system", "os.exec", "os.spawn", "popen", "--import-realm", "start-dev"];

    private static readonly string CasesFilePath =
        RepoPaths.Find(Path.Combine("tests", "Decisya.Identity.Tests", "realm-guard-cases.json"));

    /// <summary>
    /// Decisya's exemptions in the engine's own factories, in the order <see cref="RealmGuard"/> applies
    /// them. The needles are the realm file name above and the package's fixed import directory. The
    /// <c>.claude/tests</c> launch markers are the package's fixed list, equal to Decisya's seven
    /// (<c>--import-realm</c>, <c>data/import</c>, <c>WithRealmImport</c>, <c>start-dev</c>, <c>docker</c>,
    /// <c>podman</c>, <c>testcontainers</c>). Decisya's single #121 rule is two exemptions here (the
    /// overlay as a single-file mount, stackguards.py as a conditional): same behaviour, two entries.
    /// </summary>
    internal static OstiumGuard CreateGuard() => new(new RealmGuardOptions
    {
        RealmFileName = RealmFileName,
        Exemptions =
        [
            GuardExemption.ExactPath("src/Decisya.AppHost/AppHost.cs"),
            GuardExemption.ExactPath("decisya.slnx"),
            GuardExemption.DirectoryPrefix("tests/"),
            GuardExemption.DirectoryPrefix("docs/"),
            GuardExemption.ExactPath("LICENSE"),
            GuardExemption.DirectoryPrefix(".github/ISSUE_TEMPLATE/"),
            GuardExemption.ExactPath(".github/dependabot.yml"),
            GuardExemption.MarkdownOutsideAgentArea(),
            GuardExemption.AgentTestsWithoutLaunchMarkers(),
            GuardExemption.AgentMarkdownProse(),
            GuardExemption.SingleFileImportMount(StackOverlayPath, ProductionRealmTargetFile),
            GuardExemption.Conditional(
                StackGuardsPath,
                "stackguards.py may name the import directory only while it holds no launch marker",
                content => !StackGuardsLaunchMarkers.Any(marker => content.Contains(marker, StringComparison.OrdinalIgnoreCase))),
        ],
    });

    [Fact]
    public void The_Decisya_exemption_list_has_twelve_entries_eight_unconditional_then_four_conditional()
    {
        var guard = CreateGuard();

        guard.RealmFileName.Should().Be(RealmFileName);
        guard.Exemptions.Select(exemption => exemption.IsUnconditional).Should().Equal(
            true, true, true, true, true, true, true, true, false, false, false, false);
        guard.Exemptions.Select(exemption => exemption.Description).Should().OnlyHaveUniqueItems();
    }

    /// <summary>
    /// D-3 input. Every row of the shared case table, through <see cref="RealmGuard.Offends"/> and through
    /// the Ostium engine, and the in-scope label through <c>IsUnconditionallyExempt</c> on both. Rows are
    /// listed by index and path; no row is dropped, relabelled or skipped.
    /// </summary>
    [Fact]
    public void Ostium_engine_and_RealmGuard_agree_on_every_row_of_the_case_table()
    {
        var cases = RealmGuardCase.ParseTable(File.ReadAllText(CasesFilePath)).ToList();
        var guard = CreateGuard();
        var differing = new List<string>();

        for (var index = 0; index < cases.Count; index++)
        {
            var row = cases[index];

            var decisya = RealmGuard.Offends(row.Path, row.Content);
            var ostium = guard.Offends(row.Path, row.Content);
            if (decisya != ostium)
            {
                differing.Add($"row {index} '{row.Path}': offends Decisya={decisya}, Ostium={ostium}, table={row.Offends}");
            }

            var decisyaExempt = RealmGuard.IsUnconditionallyExempt(row.Path);
            var ostiumExempt = guard.IsUnconditionallyExempt(row.Path);
            if (decisyaExempt != ostiumExempt)
            {
                differing.Add($"row {index} '{row.Path}': unconditionally exempt Decisya={decisyaExempt}, Ostium={ostiumExempt}, table in_scope={row.InScope}");
            }
        }

        cases.Count.Should().BeGreaterThan(50, "the case table is read in full, no row dropped");
        differing.Should().BeEmpty(DecisyaRealmFiles.Escape(
            $"{differing.Count} of {cases.Count} rows differ between the two engines: " + string.Join("; ", differing)));
    }

    /// <summary>Ostium's own case-table evaluation: verdicts, in_scope labels, and every exemption decisive for at least one row.</summary>
    [Fact]
    public void Ostium_Evaluate_passes_the_case_table_and_every_exemption_is_decisive()
    {
        var cases = RealmGuardCase.ParseTable(File.ReadAllText(CasesFilePath)).ToList();

        var report = CreateGuard().Evaluate(cases);

        report.Passed.Should().BeTrue(DecisyaRealmFiles.Escape(report.ToString()));
    }

    /// <summary>
    /// The repository scan through the Ostium engine, next to <c>RealmGuardTests.No_file_in_the_working_tree_offends_the_scoped_guard</c>.
    /// Same walk as today: the repository root, minus every directory named exactly <c>.git</c> and minus
    /// <see cref="ScanExclusions"/>. The Ostium walk lists a directory link and does not enter it, so it
    /// is no wider than the existing one. It reads git-ignored files too, as the existing scan does
    /// (T375-09, backlog S-2); only paths are reported.
    /// </summary>
    [Fact]
    public void No_file_in_the_working_tree_offends_the_Ostium_engine()
    {
        var repoRoot = RepoPaths.Find(string.Empty);
        var paths = OstiumGuard.WalkFiles(repoRoot, [".git"])
            .Where(path => !ScanExclusions.IsExcluded(path))
            .ToList();

        var result = CreateGuard().Scan(repoRoot, paths);

        result.ScannedCount.Should().BeGreaterThan(
            50, "the scan should have read a substantial part of the repository, not skipped it vacuously");
        result.OffendingPaths.Should().BeEmpty(DescribeScan(result));
        result.SkippedPaths.Should().BeEmpty(DescribeScan(result));
        result.MissingPaths.Should().BeEmpty(DescribeScan(result));
    }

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
            File.WriteAllText(Path.Combine(root, "leak.txt"), $"seed from {RealmFileName} with {canary}\n");

            var result = CreateGuard().Scan(root, ["leak.txt"]);
            var failure = DescribeScan(result);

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

            var result = CreateGuard().Scan(root, ["clean.txt"]);

            result.IsClean.Should().BeTrue(DescribeScan(result));
            result.ScannedCount.Should().Be(1);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Paths and rule ids only: one line per offending, skipped or missing path. Braces are escaped for the assertion formatter.</summary>
    private static string DescribeScan(RealmGuardScanResult result)
    {
        var lines = new List<string>();
        lines.AddRange(result.OffendingPaths.Select(path => "realm-guard.offends: " + path));
        lines.AddRange(result.SkippedPaths.Select(path => "realm-guard.skipped: " + path));
        lines.AddRange(result.MissingPaths.Select(path => "realm-guard.missing: " + path));

        return DecisyaRealmFiles.Escape(
            $"scanned {result.ScannedCount} files; " + (lines.Count == 0 ? "no findings" : string.Join("; ", lines)));
    }
}
