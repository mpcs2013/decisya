using Ostium.Keycloak.Realm;
using OstiumGuard = Ostium.Keycloak.Realm.RealmGuard;

namespace Decisya.Identity.Tests;

/// <summary>
/// #375 D-3 (a): the one place Decisya configures <c>Ostium.Keycloak.Realm</c>'s realm-file guard engine. It
/// replaces Decisya's own <c>RealmGuard.cs</c> (deleted); every test that needs the guard
/// (<see cref="RealmGuardTests"/>, <see cref="OstiumRealmGuardTests"/>, <c>ScanExclusionsTests</c>) calls
/// <see cref="Create"/>, so no user configures the engine differently. This file sits under <c>tests/</c>, which
/// the guard exempts, so it may spell the realm file name.
/// </summary>
/// <remarks>
/// Output rule (G3 T375-09): failure text holds repository-relative paths and the ids
/// <c>realm-guard.offends</c>, <c>realm-guard.skipped</c> and <c>realm-guard.missing</c>, never a line of a
/// scanned file. A case-table row is reported by index and path only.
/// </remarks>
internal static class DecisyaRealmGuard
{
    internal const string RealmFileName = "decisya-realm.json";

    internal const string StackOverlayPath = "deploy/compose/docker-compose.stack.yaml";

    internal const string StackGuardsPath = "deploy/compose/stackguards.py";

    /// <summary>The production realm file's name, the one file the overlay may mount into the import directory.</summary>
    internal const string ProductionRealmTargetFile = "realm-decisya.json";

    /// <summary>Launch markers that make a mention of the import directory in <c>stackguards.py</c> a launch path. The guard checks; it must never launch.</summary>
    private static readonly string[] StackGuardsLaunchMarkers =
        ["subprocess", "os.system", "os.exec", "os.spawn", "popen", "--import-realm", "start-dev"];

    /// <summary>The text of the conditional <c>stackguards.py</c> exemption, pinned by the consumer (here), not generated.</summary>
    internal const string StackGuardsDescription =
        "stackguards.py may name the import directory only while it holds no launch marker";

    /// <summary>
    /// The pinned failure message of the exemption list (G4-77-09): what a widened exemption would reopen.
    /// </summary>
    internal const string PinnedExemptionRuleDescription =
        "only AppHost.cs, decisya.slnx, tests/, docs/, LICENSE, issue templates, dependabot.yml, " +
        "Markdown outside any .claude/ area (nested included), .claude/tests/ (nested included, " +
        "without import markers) and .claude/**/*.md prose (nested included) may name the realm " +
        "file; deploy/compose/docker-compose.stack.yaml and deploy/compose/stackguards.py (exact; " +
        "no dev realm name; overlay: only the exact production file target; stackguards.py: no " +
        "launch marker) may name the import directory; a new launch path needs #29";

    /// <summary>
    /// Decisya's exemptions in the engine's own factories, in the order the engine applies them. The needles are
    /// the realm file name above and the package's fixed import directory. The <c>.claude/tests</c> launch
    /// markers are the package's fixed list, equal to Decisya's former seven (<c>--import-realm</c>,
    /// <c>data/import</c>, <c>WithRealmImport</c>, <c>start-dev</c>, <c>docker</c>, <c>podman</c>,
    /// <c>testcontainers</c>). The former single #121 rule is two exemptions here (the overlay as a single-file
    /// mount, stackguards.py as a conditional): same behaviour, two entries. Twelve entries: eight
    /// unconditional, then four conditional.
    /// </summary>
    internal static OstiumGuard Create() => new(Options());

    /// <summary>
    /// The same list a second time, spelled out independently for the pinned-list meta-test: the generated
    /// descriptions of this list are the expected ones, so any edit to <see cref="Create"/> that widens a rule
    /// (another path, another prefix, another target file) changes a description and fails the comparison.
    /// </summary>
    internal static OstiumGuard CreateExpectedForPinning() => new(new RealmGuardOptions
    {
        RealmFileName = "decisya-realm.json",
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
            GuardExemption.SingleFileImportMount("deploy/compose/docker-compose.stack.yaml", "realm-decisya.json"),
            GuardExemption.Conditional(
                "deploy/compose/stackguards.py",
                "stackguards.py may name the import directory only while it holds no launch marker",
                content => !StackGuardsLaunchMarkers.Any(marker => content.Contains(marker, StringComparison.OrdinalIgnoreCase))),
        ],
    });

    private static RealmGuardOptions Options() => new()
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
                StackGuardsDescription,
                content => !StackGuardsLaunchMarkers.Any(marker => content.Contains(marker, StringComparison.OrdinalIgnoreCase))),
        ],
    };

    /// <summary>Paths and rule ids only: one entry per offending, skipped or missing path. Braces are escaped for the assertion formatter.</summary>
    internal static string DescribeScan(RealmGuardScanResult result)
    {
        var lines = new List<string>();
        lines.AddRange(result.OffendingPaths.Select(path => "realm-guard.offends: " + path));
        lines.AddRange(result.SkippedPaths.Select(path => "realm-guard.skipped: " + path));
        lines.AddRange(result.MissingPaths.Select(path => "realm-guard.missing: " + path));

        return DecisyaRealmFiles.Escape(
            $"scanned {result.ScannedCount} files; " + (lines.Count == 0 ? "no findings" : string.Join("; ", lines)));
    }
}
