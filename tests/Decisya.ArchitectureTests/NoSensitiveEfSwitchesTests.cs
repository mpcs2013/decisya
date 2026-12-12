using System.Text.RegularExpressions;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #21, G2 ("no file under src/ contains EnableSensitiveDataLogging,
/// EnableDetailedErrors or AddDbContextPool") and G3 G4-21-04 (extends the ban to Npgsql's own
/// detail switches): a static, repo-wide guard that answers #22 B-3's second half and closes
/// T-10. Scans every <c>.cs</c> and <c>.json</c> file under <c>src/</c> — a future module could
/// otherwise flip one of these switches in an <c>appsettings.json</c> connection string or in
/// code without any single module's own tests ever catching it.
/// </summary>
public class NoSensitiveEfSwitchesTests
{
    /// <summary>Case-sensitive: real C# identifiers, never legitimately spelled another way in source.</summary>
    private static readonly string[] BannedIdentifiers =
    [
        "EnableSensitiveDataLogging",
        "EnableDetailedErrors",
        "AddDbContextPool",
        "IncludeErrorDetail",
        "EnableParameterLogging",
    ];

    /// <summary>The Npgsql connection-string keyword (G3): case-insensitive, and spelled with a space in a connection string.</summary>
    private const string BannedConnectionStringKeyword = "Include Error Detail";

    /// <summary>
    /// #401 (G3 S401-01, the orchestrator's recorded call at G4): the one narrow exception. Exactly this file
    /// forces the Npgsql error-detail redaction on by code, so it may assign the switch, and only the value
    /// <c>false</c>. Any other value in this file, and the switch in any other file, still fails.
    /// </summary>
    private const string IdentityOpsConnectionRelativePath =
        "src/Modules/IdentityOps/Decisya.Modules.IdentityOps/Infrastructure/IdentityOpsConnection.cs";

    /// <summary>
    /// #413 (G3 M413-04 (d), G2 "G4 clarification 2026-12-12"): the second exempt file. <c>WithoutErrorDetail</c> names
    /// the switch once, only to force it off. The exemption is an exact set of two paths (ordinal match).
    /// </summary>
    private const string LedgerDbContextOptionsRelativePath =
        "src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/LedgerDbContextOptions.cs";

    private static readonly HashSet<string> ExemptPaths = new(StringComparer.Ordinal)
    {
        IdentityOpsConnectionRelativePath,
        LedgerDbContextOptionsRelativePath,
    };

    private const string AllowedErrorDetailAssignment = @"\bIncludeErrorDetail\s*=(?!=)\s*false\s*[,;]";

    [Fact]
    public void No_file_under_src_enables_a_sensitive_EF_or_Npgsql_diagnostic_switch()
    {
        var repoRoot = RepoPaths.Find(string.Empty);
        var srcRoot = RepoPaths.Find("src");
        var violations = new List<string>();

        foreach (var file in ScanExclusions.EnumerateFiles(RepoPaths.Find(string.Empty), srcRoot, "*.*"))
        {
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relative = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            var isCs = file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);

            violations.AddRange(ViolationsIn(relative, File.ReadAllText(file), isCs).Select(name => $"{file}: {name}"));
        }

        violations.Should().BeEmpty();
    }

    /// <summary>
    /// The banned names one file holds. A .cs file's own comments may legitimately name a banned identifier to
    /// explain why it must never be used (e.g. TenantDbContext's own remarks on AddDbContextPool). Only
    /// executable text is checked; .json has no comments to strip. Only an assignment of false, and only in the
    /// one exempt file, is taken out of the scanned text (#401).
    /// </summary>
    internal static List<string> ViolationsIn(string relativePath, string rawText, bool isCsFile)
    {
        var found = new List<string>();
        var text = isCsFile ? StripComments(rawText) : rawText;

        if (ExemptPaths.Contains(relativePath))
        {
            text = Regex.Replace(text, AllowedErrorDetailAssignment, string.Empty);
        }

        foreach (var identifier in BannedIdentifiers)
        {
            // Word-boundary, not a plain substring match: ASP.NET's own (unrelated, and
            // already correctly used) JwtBearerOptions.IncludeErrorDetails must never trip
            // the ban on Npgsql's distinct, singular IncludeErrorDetail.
            if (Regex.IsMatch(text, $@"\b{Regex.Escape(identifier)}\b", RegexOptions.None))
            {
                found.Add(identifier);
            }
        }

        if (text.Contains(BannedConnectionStringKeyword, StringComparison.OrdinalIgnoreCase))
        {
            found.Add(BannedConnectionStringKeyword);
        }

        return found;
    }

    // ---- #401 red fixtures (G3 S401-01): the exception covers one file and one value, nothing else ----

    [Fact]
    public void The_exempt_file_may_assign_IncludeErrorDetail_false_and_nothing_is_reported()
    {
        var content = "var b = new NpgsqlConnectionStringBuilder(s) { MaxPoolSize = 20, IncludeErrorDetail = false, };";

        ViolationsIn(IdentityOpsConnectionRelativePath, content, isCsFile: true).Should().BeEmpty();
    }

    [Theory]
    [InlineData("var b = new NpgsqlConnectionStringBuilder(s) { IncludeErrorDetail = true, };")]
    [InlineData("var b = new NpgsqlConnectionStringBuilder(s) { IncludeErrorDetail = true };")]
    [InlineData("b.IncludeErrorDetail = !false;")]
    [InlineData("b.IncludeErrorDetail = flag;")]
    [InlineData("b.IncludeErrorDetail = false || true;")]
    [InlineData("b.ConnectionString = \"Host=h;Include Error Detail=true\";")]
    [InlineData("b.IncludeErrorDetail = false; b.IncludeErrorDetail = true;")]
    public void IncludeErrorDetail_with_any_value_other_than_false_still_fails_in_the_exempt_file(string content)
    {
        ViolationsIn(IdentityOpsConnectionRelativePath, content, isCsFile: true).Should().NotBeEmpty(content);
    }

    [Fact]
    public void The_ledger_options_file_may_assign_IncludeErrorDetail_false_and_nothing_is_reported()
    {
        var content = "var b = new NpgsqlConnectionStringBuilder(s) { IncludeErrorDetail = false, };";

        ViolationsIn(LedgerDbContextOptionsRelativePath, content, isCsFile: true).Should().BeEmpty();
    }

    [Theory]
    [InlineData("var b = new NpgsqlConnectionStringBuilder(s) { IncludeErrorDetail = true, };")]
    [InlineData("var b = new NpgsqlConnectionStringBuilder(s) { IncludeErrorDetail = true };")]
    [InlineData("b.IncludeErrorDetail = !false;")]
    [InlineData("b.IncludeErrorDetail = flag;")]
    [InlineData("b.IncludeErrorDetail = false || true;")]
    [InlineData("b.ConnectionString = \"Host=h;Include Error Detail=true\";")]
    [InlineData("b.ConnectionString = \"Host=h;Include Error Detail=false\";")]
    [InlineData("b.IncludeErrorDetail = false; b.IncludeErrorDetail = true;")]
    public void IncludeErrorDetail_with_any_value_other_than_false_still_fails_in_the_ledger_options_file(string content)
    {
        ViolationsIn(LedgerDbContextOptionsRelativePath, content, isCsFile: true).Should().NotBeEmpty(content);
    }

    [Theory]
    [InlineData("src/Modules/IdentityOps/Decisya.Modules.IdentityOps/Infrastructure/OtherFile.cs")]
    [InlineData("src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/IdentityOpsConnection.cs")]
    [InlineData("src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/LedgerDbContext.cs")]
    [InlineData("src/Modules/Ledger/Decisya.Modules.Ledger/Infrastructure/LedgerDbContextOptions.cs.bak")]
    [InlineData("src/Modules/Ledger/Decisya.Modules.Ledger/infrastructure/ledgerdbcontextoptions.cs")]
    [InlineData("src/Decisya.Api/Program.cs")]
    public void IncludeErrorDetail_false_and_true_both_still_fail_in_any_other_file(string relativePath)
    {
        ViolationsIn(relativePath, "b.IncludeErrorDetail = false;", isCsFile: true).Should().Contain("IncludeErrorDetail");
        ViolationsIn(relativePath, "b.IncludeErrorDetail = true;", isCsFile: true).Should().Contain("IncludeErrorDetail");
    }

    /// <summary>Naive but sufficient for this scan: strips <c>//</c> and <c>/* */</c> comments so a doc comment explaining why a switch is banned does not trip the ban itself.</summary>
    private static string StripComments(string source)
    {
        var withoutBlockComments = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(withoutBlockComments, @"//.*?$", string.Empty, RegexOptions.Multiline);
    }
}
