using Ostium.Keycloak.Realm;

namespace Decisya.Identity.Tests;

/// <summary>
/// #375: reads the two committed realm files and runs <c>Ostium.Keycloak.Realm</c>'s export rules
/// on them with <see cref="DecisyaRealmProfiles"/>. Nothing here writes a file. A finding holds a
/// rule id, a subject and a fixed text, never a value (package README, "Security notes"), so the
/// failure text of these helpers is safe to print.
/// </summary>
internal static class DecisyaRealmFiles
{
    internal static TheoryData<string> TheoryFiles() => new() { "dev", "production" };

    internal static RealmFileKind Parse(string name) => name switch
    {
        "dev" => RealmFileKind.Dev,
        "production" => RealmFileKind.Production,
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    internal static string Label(RealmFileKind kind) => kind switch
    {
        RealmFileKind.Dev => "dev",
        RealmFileKind.Production => "production",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static string FilePath(RealmFileKind kind) => kind switch
    {
        RealmFileKind.Dev => RepoPaths.Find(Path.Combine("deploy", "keycloak", "decisya-realm.json")),
        RealmFileKind.Production => RepoPaths.Find(Path.Combine("deploy", "keycloak", "production", "realm-decisya.json")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    internal static string ReadRaw(RealmFileKind kind) => File.ReadAllText(FilePath(kind));

    /// <summary>
    /// The text the structural check (<c>RealmChecks.CheckExport</c>) reads. The production file holds
    /// <c>${DECISYA_REALM_APP_ORIGIN}</c> in its redirect addresses, which Ostium's profile rules
    /// (absolute https, no placeholder) would refuse. The origin is therefore substituted in memory,
    /// as the production wrapper does at start, and only for that check. The secrets check always
    /// reads the raw text, placeholders intact.
    /// </summary>
    internal static string ForStructuralCheck(RealmFileKind kind, string rawText) =>
        kind == RealmFileKind.Production
            ? rawText.Replace(
                "${" + DecisyaRealmProfiles.ProductionOriginVariable + "}",
                DecisyaRealmProfiles.ProductionOriginSubstitute,
                StringComparison.Ordinal)
            : rawText;

    /// <summary>The rule ids of every finding the structural and the secrets check report for this text.</summary>
    internal static List<string> FindingRuleIds(RealmFileKind kind, string rawText)
    {
        var profile = DecisyaRealmProfiles.For(kind);
        var structural = RealmChecks.CheckExport(ForStructuralCheck(kind, rawText), profile);
        var secrets = RealmChecks.CheckExportSecrets(rawText, profile);

        return [.. structural.Findings.Select(finding => finding.RuleId), .. secrets.Findings.Select(finding => finding.RuleId)];
    }

    /// <summary>The findings as lines (rule id, subject, fixed text), for an assertion message. Braces are escaped for the assertion library's formatter.</summary>
    internal static string Describe(RealmFileKind kind, string rawText)
    {
        var profile = DecisyaRealmProfiles.For(kind);
        var structural = RealmChecks.CheckExport(ForStructuralCheck(kind, rawText), profile);
        var secrets = RealmChecks.CheckExportSecrets(rawText, profile);

        return Escape($"{Label(kind)} realm file, structural: {structural}; secrets: {secrets}");
    }

    /// <summary>Doubles the braces of a text that becomes the "because" of an assertion, which is passed through <c>string.Format</c>.</summary>
    internal static string Escape(string text) =>
        text.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);
}
