using System.Text.RegularExpressions;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #394, G2 R-394-7 and A18 (G3 M394-04 (b)): the set-balance action is appended by exactly one file and that file appends nothing else, so
/// a set-balance write is exactly one audit record and never also the ordinary create. Enum values are inlined into the IL, so this is a source
/// scan, as <see cref="AuditActionFamilyRule"/> (whose family rule it narrows): under <c>src/</c> outside the Audit module (which defines and maps
/// the values), <c>AuditAction.LedgerBalanceAdjustmentCreate</c> appears only in <c>CreateBalanceAdjustmentHandler.cs</c>, that file names it,
/// and it names no other <c>AuditAction</c> member. Whole-line <c>//</c> comments are ignored.
/// </summary>
public static partial class AuditAdjustmentActionRule
{
    /// <summary>The one file that appends the action.</summary>
    public const string HandlerPath = "src/Modules/Ledger/Decisya.Modules.Ledger/Application/CreateBalanceAdjustmentHandler.cs";

    private const string Member = "LedgerBalanceAdjustmentCreate";
    private const string AuditPath = "src/Modules/Audit/";

    [GeneratedRegex(@"\bAuditAction\s*\.\s*(?<member>[A-Za-z_][A-Za-z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex Qualified();

    /// <summary>One line per violation for the given repository-relative, '/'-separated files and their text.</summary>
    public static IReadOnlyList<string> Scan(IEnumerable<(string RelativePath, string Text)> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var violations = new List<string>();
        foreach (var (path, text) in files)
        {
            if (path.StartsWith(AuditPath, StringComparison.Ordinal))
            {
                continue;
            }

            var code = string.Join('\n', text.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            var members = Qualified().Matches(code).Select(m => m.Groups["member"].Value).ToList();

            if (string.Equals(path, HandlerPath, StringComparison.Ordinal))
            {
                if (!members.Contains(Member, StringComparer.Ordinal))
                {
                    violations.Add($"{path}: does not append AuditAction.{Member}");
                }

                foreach (var other in members.Where(m => !string.Equals(m, Member, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal))
                {
                    violations.Add($"{path}: names AuditAction.{other} besides AuditAction.{Member}, so a set-balance write would be more than one record");
                }
            }
            else if (members.Contains(Member, StringComparer.Ordinal))
            {
                violations.Add($"{path}: AuditAction.{Member} is outside {HandlerPath}");
            }
        }

        return violations;
    }
}
