using System.Text.Json;

namespace Decisya.ArchitectureTests;

/// <summary>
/// #164 Story 1 / NFR-59 (G2 D4, G3 M-1 and M-4): the file-based half of the supply-chain proof for the
/// Ostium packages. The pins, <c>NuGet.config</c>, the source mapping and the signer line are checked by
/// <c>.claude/tests/test_build_policy.py</c> (no duplicate here); this class checks what that file cannot
/// cheaply see: a lock file next to every project, the supplier's signed content hashes in every lock
/// entry, and where <c>Ostium.*</c> may appear. Static, no restore and no network.
/// </summary>
[Trait("Category", "Architecture")]
public class OstiumSupplyChainTests
{
    // The SHA-512 content hashes of the 0.6.3 nupkgs, equal to the lines of Ostium's signed checksums file
    // (docs/releases/0.6.3/ostium-0.6.3.checksums on Ostium's main), as quoted in Ostium's release thread
    // O-051 point 4. Issue #374 moved the pins from 0.5.1 to 0.6.3 and added Ostium.Keycloak.Testing. The
    // values were transcribed from the signed file's lines, never from the lock files; Marco's A3 check
    // confirms them.
    private static readonly Dictionary<string, string> SignedContentHashes = new(StringComparer.Ordinal)
    {
        ["Ostium.Authentication.Jwt"] = "coNXmd5fBep3h3opYuKwXG39VRUs7qHB4RHuNTXXLJbhMBZJZv6JRuNrRrX5jezZCLwfo3EQS/VlXd0PbstcGA==",
        ["Ostium.Authentication.Jwt.Testing"] = "K74Th+iCYgEoJJtz4lGdpU7YWZyw599L3Evu3SnVPQOQ3pNm5WWW2OD87lAr4+IPDCdLIrmrrIjVvTw3I24zVA==",
        ["Ostium.Backchannel"] = "OyDikVJFscrClbbWkQECDQPfoKrIN1MT6QpFQcxT079TgEJaS1CFjvOfhs6LVGLmo+Z0m3RIewCTP/vEsunDFQ==",
        ["Ostium.Keycloak.Testing"] = "/thjOiAAG8B5SNL2EOwdVNy3vm+5c8QUD420b7mpNzJLa++maP2YbVj/IORhmMXc4kh9hnWFYekCQevsEa/pPg==",
    };

    [Fact]
    public void Every_project_under_src_and_tests_has_a_sibling_packages_lock_file()
    {
        var missing = ProjectFiles()
            .Where(project => !File.Exists(Path.Combine(Path.GetDirectoryName(project)!, "packages.lock.json")))
            .Select(Relative)
            .ToList();

        ProjectFiles().Should().NotBeEmpty();
        missing.Should().BeEmpty("locked restore (NFR-59) needs a committed lock file for every restorable project");
    }

    [Fact]
    public void Every_Ostium_lock_entry_resolves_0_6_3_with_the_signed_content_hash()
    {
        var entries = LockFiles().SelectMany(OstiumEntries).ToList();

        entries.Should().NotBeEmpty("the Api and its test projects restore the Ostium packages");
        entries.Select(e => e.Id).Distinct().Should().BeEquivalentTo(SignedContentHashes.Keys,
            "all four packages are in the graph of the solution");

        foreach (var entry in entries)
        {
            entry.Resolved.Should().Be("0.6.3", $"{entry.File}: {entry.Id}");
            entry.ContentHash.Should().Be(SignedContentHashes[entry.Id], $"{entry.File}: {entry.Id}");
        }
    }

    [Fact]
    public void Version_0_1_0_of_an_Ostium_package_is_referenced_nowhere()
    {
        // Project and props files: no line that names an Ostium id also names 0.1.0. Lock files: every
        // Ostium entry resolves 0.6.3 (the test above), and none requests another version either.
        var files = ProjectFiles()
            .Append(RepoPaths.Find("Directory.Packages.props"))
            .Append(RepoPaths.Find("Directory.Build.props"))
            .Append(RepoPaths.Find("Directory.Build.targets"));

        var offenders = files
            .Where(file => File.ReadLines(file).Any(line =>
                line.Contains("Ostium.", StringComparison.Ordinal) && line.Contains("0.1.0", StringComparison.Ordinal)))
            .Select(Relative)
            .ToList();

        offenders.Should().BeEmpty("0.1.0 never existed on the feed (O-006)");

        var lockOffenders = LockFiles()
            .Where(file => File.ReadAllText(file).Contains("0.1.0", StringComparison.Ordinal)
                && OstiumEntries(file).Any())
            .Where(file => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"""(requested|resolved)"": ""\[?0\.1\.0\b"))
            .Select(Relative)
            .ToList();

        lockOffenders.Should().BeEmpty();
    }

    [Fact]
    public void The_BFF_has_no_Ostium_entry_and_the_Bff_and_identity_tests_hold_only_the_Keycloak_test_kit()
    {
        // The BFF keeps its own code until its own switch: no Ostium.* in its project or lock file.
        var bffOffenders = new[]
            {
                RepoPaths.Find(Path.Combine("src", "Decisya.Bff", "Decisya.Bff.csproj")),
                RepoPaths.Find(Path.Combine("src", "Decisya.Bff", "packages.lock.json")),
            }
            .Where(file => File.ReadAllText(file).Contains("Ostium.", StringComparison.Ordinal))
            .Select(Relative)
            .ToList();

        bffOffenders.Should().BeEmpty();

        // Decisya.Identity.Tests and Decisya.Bff.Tests may hold Ostium.Keycloak.Testing and nothing else
        // from Ostium: no Ostium.Authentication.*, no Ostium.Backchannel, no Ostium.Bff.
        string[] allowedIds = ["Ostium.Keycloak.Testing"];
        var testProjects = new[] { "Decisya.Identity.Tests", "Decisya.Bff.Tests" };

        var projectOffenders = testProjects
            .Select(name => RepoPaths.Find(Path.Combine("tests", name, name + ".csproj")))
            .SelectMany(project => File.ReadLines(project)
                .Where(line => line.Contains("Ostium.", StringComparison.Ordinal)
                    && !allowedIds.Any(id => line.Contains(id, StringComparison.Ordinal)))
                .Select(_ => Relative(project)))
            .Distinct()
            .ToList();

        projectOffenders.Should().BeEmpty();

        var lockOffenders = testProjects
            .Select(name => RepoPaths.Find(Path.Combine("tests", name, "packages.lock.json")))
            .SelectMany(lockFile => OstiumEntries(lockFile)
                .Where(entry => !allowedIds.Contains(entry.Id, StringComparer.Ordinal))
                .Select(entry => $"{entry.File}: {entry.Id}"))
            .ToList();

        lockOffenders.Should().BeEmpty();
    }

    [Fact]
    public void Under_src_only_Decisya_Api_references_an_Ostium_package()
    {
        var referencing = ProjectFiles()
            .Where(project => Relative(project).StartsWith("src" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(project => File.ReadAllText(project).Contains("Ostium.", StringComparison.Ordinal))
            .Select(project => Path.GetFileName(project))
            .ToList();

        referencing.Should().Equal(["Decisya.Api.csproj"]);
    }

    [Fact]
    public void Only_test_projects_reference_the_Ostium_test_kit()
    {
        var referencing = ProjectFiles()
            .Where(project => File.ReadAllText(project).Contains("Ostium.Authentication.Jwt.Testing", StringComparison.Ordinal))
            .Select(Relative)
            .ToList();

        referencing.Should().NotBeEmpty();
        referencing.Should().OnlyContain(path => path.StartsWith("tests" + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    [Fact]
    public void Only_test_projects_reference_the_Ostium_Keycloak_test_kit()
    {
        var referencing = ProjectFiles()
            .Where(project => File.ReadAllText(project).Contains("Ostium.Keycloak.Testing", StringComparison.Ordinal))
            .Select(Relative)
            .ToList();

        referencing.Should().NotBeEmpty();
        referencing.Should().OnlyContain(path => path.StartsWith("tests" + Path.DirectorySeparatorChar, StringComparison.Ordinal));

        var srcLocks = LockFiles()
            .Where(file => Relative(file).StartsWith("src" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("Ostium.Keycloak.Testing", StringComparison.Ordinal))
            .Select(Relative)
            .ToList();

        srcLocks.Should().BeEmpty("the Keycloak test kit never reaches a shipped project");
    }

    private static readonly string[] Roots =["src", "tests"];

    private static List<string> ProjectFiles() => FilesNamed("*.csproj");

    private static List<string> LockFiles() => FilesNamed("packages.lock.json");

    private static List<string> FilesNamed(string pattern) =>
        Roots
            .SelectMany(root => Directory.EnumerateFiles(RepoPaths.Find(root), pattern, SearchOption.AllDirectories))
            .Where(IsSourceFile)
            .ToList();

    private static bool IsSourceFile(string path)
    {
        var relative = Relative(path);
        var separator = Path.DirectorySeparatorChar;
        return !relative.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            && !relative.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
            && !ScanExclusions.IsExcluded(RepoPaths.Find(string.Empty), path);
    }

    private static string Relative(string path) => Path.GetRelativePath(RepoPaths.Find(string.Empty), path);

    private static IEnumerable<(string File, string Id, string Resolved, string ContentHash)> OstiumEntries(string lockFile)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(lockFile));
        foreach (var target in document.RootElement.GetProperty("dependencies").EnumerateObject())
        {
            foreach (var package in target.Value.EnumerateObject()
                .Where(p => p.Name.StartsWith("Ostium.", StringComparison.Ordinal)))
            {
                yield return (
                    Relative(lockFile),
                    package.Name,
                    package.Value.GetProperty("resolved").GetString()!,
                    package.Value.GetProperty("contentHash").GetString()!);
            }
        }
    }
}
