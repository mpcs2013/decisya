using System.Text.RegularExpressions;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #393, G2 R-393-3 and R-393-4 (source half), G3 M393-05 (c) and (d): the server decides "today" in exactly one
/// place, and the setting's key belongs to the Api alone. Over the <c>*.cs</c> files of <c>src/</c> (whole-line
/// comments ignored):
/// <list type="bullet">
/// <item><c>InUtc(</c> appears under <c>src/Modules/Ledger/</c> exactly once, in <c>Application/LedgerToday.cs</c>;</item>
/// <item><c>GetCurrentInstant(</c> and <c>IClock</c> appear in Ledger files under <c>Application/</c> only;</item>
/// <item>no Ledger file names a time zone, a zoned date-time, the system clock or <c>TimeZoneInfo</c>;</item>
/// <item>the key <c>Ledger:OpeningDateMaxDaysAhead</c> appears only in the Api's options file, and its environment form
/// <c>Ledger__OpeningDateMaxDaysAhead</c> in no source file (the stack and AppHost set nothing);</item>
/// <item>the same for the key <c>Ledger:UndoMaxExtensions</c>, only in <c>LedgerUndoOptions.cs</c> (issue #413, R-413-17), and
/// <c>Ledger__UndoMaxExtensions</c> nowhere.</item>
/// </list>
/// </summary>
public static partial class LedgerOpeningDateSourceRule
{
    public const string TodayFile = "src/Modules/Ledger/Decisya.Modules.Ledger/Application/LedgerToday.cs";
    public const string OptionsFile = "src/Decisya.Api/Configuration/LedgerOpeningDateOptions.cs";
    public const string SettingKey = "Ledger:OpeningDateMaxDaysAhead";
    public const string EnvironmentKey = "Ledger__OpeningDateMaxDaysAhead";

    /// <summary>Issue #413, R-413-17: the second key/file pair, the undo extension limit.</summary>
    public const string UndoOptionsFile = "src/Decisya.Api/Configuration/LedgerUndoOptions.cs";

    public const string UndoSettingKey = "Ledger:UndoMaxExtensions";
    public const string UndoEnvironmentKey = "Ledger__UndoMaxExtensions";

    private static readonly (string Key, string OptionsFile, string EnvironmentKey)[] SettingPairs =
    [
        (SettingKey, OptionsFile, EnvironmentKey),
        (UndoSettingKey, UndoOptionsFile, UndoEnvironmentKey),
    ];

    private const string LedgerFolder = "src/Modules/Ledger/";
    private const string ApplicationFolder = "/Application/";

    [GeneratedRegex(@"\bIClock\b")]
    private static partial Regex ClockToken();

    [GeneratedRegex(@"\b(DateTimeZone|DateTimeZoneProviders|IDateTimeZoneProvider|ZonedDateTime|SystemClock|TimeZoneInfo)\b")]
    private static partial Regex ZoneToken();

    public static IReadOnlyList<string> Scan(IEnumerable<(string RelativePath, string Text)> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var violations = new List<string>();
        var inUtcSites = new List<string>();

        foreach (var (path, text) in files)
        {
            var code = CodeLines(text);

            if (path.StartsWith(LedgerFolder, StringComparison.Ordinal))
            {
                inUtcSites.AddRange(Enumerable.Repeat(path, code.Count(l => l.Contains("InUtc(", StringComparison.Ordinal))));

                if (!path.Contains(ApplicationFolder, StringComparison.Ordinal))
                {
                    if (code.Any(l => l.Contains("GetCurrentInstant(", StringComparison.Ordinal)))
                    {
                        violations.Add($"{path}: GetCurrentInstant( outside Application/");
                    }

                    if (code.Any(l => ClockToken().IsMatch(l)))
                    {
                        violations.Add($"{path}: IClock outside Application/");
                    }
                }

                if (code.Any(l => ZoneToken().IsMatch(l)))
                {
                    violations.Add($"{path}: names a time zone, a zoned date-time, the system clock or TimeZoneInfo");
                }
            }

            foreach (var (key, optionsFile, environmentKey) in SettingPairs)
            {
                if (!string.Equals(path, optionsFile, StringComparison.Ordinal)
                    && code.Any(l => l.Contains(key, StringComparison.Ordinal)))
                {
                    violations.Add($"{path}: names the setting key outside {optionsFile}");
                }

                if (code.Any(l => l.Contains(environmentKey, StringComparison.Ordinal)))
                {
                    violations.Add($"{path}: sets the setting's environment variable in source");
                }
            }
        }

        if (inUtcSites.Count != 1 || !string.Equals(inUtcSites[0], TodayFile, StringComparison.Ordinal))
        {
            violations.Add($"InUtc( must appear exactly once under {LedgerFolder}, in {TodayFile}; found: [{string.Join(", ", inUtcSites)}]");
        }

        return violations;
    }

    private static List<string> CodeLines(string text) =>
        text.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal))
            .ToList();
}
