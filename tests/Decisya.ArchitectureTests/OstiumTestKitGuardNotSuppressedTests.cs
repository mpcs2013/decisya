using System.Xml.Linq;

namespace Decisya.ArchitectureTests;

/// <summary>
/// #375 G3 M-2: Ostium's test kits warn with <c>OSTIUM0100</c> when a non-test project references them, and
/// Decisya's <c>-warnaserror</c> turns that into an error. Nothing in the repository may switch the guard off:
/// no <c>OstiumTestKitReason</c> property, no <c>OSTIUM0100</c> in <c>NoWarn</c>, <c>WarningsNotAsErrors</c> or
/// <c>MSBuildWarningsAsMessages</c>, and no <c>ExcludeAssets</c> or <c>IncludeAssets</c> on an <c>Ostium.*</c>
/// package reference (which would hide the package's build content). The XML is parsed, never matched by regex.
/// Static, no restore and no network.
/// </summary>
[Trait("Category", "Architecture")]
public class OstiumTestKitGuardNotSuppressedTests
{
    private const string GuardCode = "OSTIUM0100";

    private static readonly string[] SuppressingNames =
        ["NoWarn", "WarningsNotAsErrors", "MSBuildWarningsAsMessages", "MSBuildWarningsNotAsErrors"];
    private static readonly string[] PackageItems = ["PackageReference", "PackageVersion", "GlobalPackageReference"];
    private static readonly string[] AssetFilters = ["ExcludeAssets", "IncludeAssets"];
    private static readonly string[] SkippedFolders = ["artifacts", "bin", "obj", "node_modules", ".git"];

    /// <summary>
    /// The scan reads the repository root's own files and only these top-level folders, which hold every tracked
    /// project, props and targets file (2026-12-05: src/, tests/, the root Directory.* files and the module-scaffold
    /// templates under .claude/). Git-ignored local folders at the root (agent, editor and operator folders) are never
    /// walked: they are not the repository's, and some must never be read (#375 S-2).
    /// </summary>
    private static readonly string[] ScannedTopLevelFolders = ["src", "tests", "deploy", ".claude", ".github"];
    private static readonly string[] Extensions = [".csproj", ".props", ".targets"];

    [Fact]
    public void No_project_props_or_targets_file_suppresses_the_Ostium_test_kit_guard()
    {
        var root = RepoPaths.Find(string.Empty);
        var files = Directory.EnumerateFiles(root)
            .Where(file => Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .Concat(ScannedTopLevelFolders
                .Select(folder => Path.Combine(root, folder))
                .Where(Directory.Exists)
                .SelectMany(BuildFiles))
            .ToList();

        files.Should().NotBeEmpty("the repository holds project and props files");

        // #375 G6 L-1: MSBuild reads Directory.Build.rsp (and other response files) on its own, so a -nowarn or
        // -warnnotaserror there would silence the guard without any project file changing.
        var responseFiles = Directory.EnumerateFiles(root, "*.rsp")
            .Concat(ScannedTopLevelFolders
                .Select(folder => Path.Combine(root, folder))
                .Where(Directory.Exists)
                .SelectMany(folder => FilesWithExtension(folder, ".rsp")))
            .ToList();

        var findings = files
            .SelectMany(file => Scan(File.ReadAllText(file), Path.GetRelativePath(root, file)))
            .Concat(responseFiles.SelectMany(file =>
                ScanResponseFile(File.ReadAllText(file), Path.GetRelativePath(root, file))))
            .ToList();

        findings.Should().BeEmpty("OSTIUM0100 must reach -warnaserror unchanged (#375 M-2)");
    }

    [Fact]
    public void Negative_control_every_forbidden_form_is_reported()
    {
        const string source = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OstiumTestKitReason>because</OstiumTestKitReason>
                <NoWarn>$(NoWarn);CS1591;OSTIUM0100</NoWarn>
                <WarningsNotAsErrors>ostium0100</WarningsNotAsErrors>
                <MSBuildWarningsAsMessages>OSTIUM0100</MSBuildWarningsAsMessages>
                <MSBuildWarningsNotAsErrors>OSTIUM0100</MSBuildWarningsNotAsErrors>
              </PropertyGroup>
              <ItemDefinitionGroup>
                <PackageReference>
                  <ExcludeAssets>buildTransitive</ExcludeAssets>
                </PackageReference>
              </ItemDefinitionGroup>
              <ItemGroup>
                <PackageReference Include="Ostium.Keycloak.Testing" ExcludeAssets="build;buildTransitive" />
                <PackageReference Include="Ostium.Keycloak.Realm">
                  <IncludeAssets>compile</IncludeAssets>
                </PackageReference>
                <PackageVersion Update="Ostium.Authentication.Jwt.Testing" IncludeAssets="runtime" />
              </ItemGroup>
            </Project>
            """;

        var findings = Scan(source, "control.csproj");

        findings.Should().HaveCount(9);
        findings.Should().Contain(f => f.Contains("OstiumTestKitReason", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains("NoWarn", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains(": WarningsNotAsErrors", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains("MSBuildWarningsAsMessages", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains("MSBuildWarningsNotAsErrors", StringComparison.Ordinal));
        findings.Should().Contain(f => f.Contains("default ExcludeAssets", StringComparison.Ordinal));
        findings.Count(f => f.Contains("ExcludeAssets on", StringComparison.Ordinal)).Should().Be(1);
        findings.Count(f => f.Contains("IncludeAssets", StringComparison.Ordinal)).Should().Be(2);
    }

    [Theory]
    [InlineData("-nowarn:OSTIUM0100")]
    [InlineData("/warnnotaserror:CS1591;ostium0100")]
    [InlineData("-warnAsMessage:OSTIUM0100")]
    [InlineData("-p:OstiumTestKitReason=because")]
    [InlineData("-property:NoWarn=OSTIUM0100")]
    public void Negative_control_a_response_file_that_silences_the_guard_is_reported(string line)
    {
        ScanResponseFile("-m\n" + line + "\n", "Directory.Build.rsp").Should().ContainSingle();
    }

    [Fact]
    public void Negative_control_a_response_file_without_the_guard_is_not_reported()
    {
        ScanResponseFile("-m\n-nowarn:CS1591\n-p:Configuration=Release\n", "Directory.Build.rsp").Should().BeEmpty();
    }

    [Fact]
    public void Negative_control_allowed_forms_are_not_reported()
    {
        const string source = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <NoWarn>$(NoWarn);CS1591</NoWarn>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Ostium.Keycloak.Testing" />
                <PackageReference Include="Some.Other.Package" ExcludeAssets="runtime" />
              </ItemGroup>
            </Project>
            """;

        Scan(source, "control.csproj").Should().BeEmpty();
    }

    /// <summary>Findings as "path: rule", never the file's content. Public to the class so the control tests share it.</summary>
    private static List<string> Scan(string xmlText, string path)
    {
        var findings = new List<string>();
        var document = XDocument.Parse(xmlText);

        foreach (var element in document.Descendants())
        {
            var name = element.Name.LocalName;

            if (string.Equals(name, "OstiumTestKitReason", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add($"{path}: property OstiumTestKitReason is set");
            }

            if (SuppressingNames.Contains(name, StringComparer.OrdinalIgnoreCase)
                && element.Value.Contains(GuardCode, StringComparison.OrdinalIgnoreCase))
            {
                findings.Add($"{path}: {name} names {GuardCode}");
            }

            foreach (var attribute in element.Attributes())
            {
                var attributeName = attribute.Name.LocalName;
                if (string.Equals(attributeName, "OstiumTestKitReason", StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add($"{path}: OstiumTestKitReason is set as metadata");
                }

                if (SuppressingNames.Contains(attributeName, StringComparer.OrdinalIgnoreCase)
                    && attribute.Value.Contains(GuardCode, StringComparison.OrdinalIgnoreCase))
                {
                    findings.Add($"{path}: {attributeName} metadata names {GuardCode}");
                }
            }

            // #375 G6 L-1: a default asset filter on every PackageReference (ItemDefinitionGroup, no Include) would
            // also strip the kits' buildTransitive guard.
            if (PackageItems.Contains(name, StringComparer.Ordinal)
                && string.Equals(element.Parent?.Name.LocalName, "ItemDefinitionGroup", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var filter in AssetFilters)
                {
                    if (element.Attributes().Any(a => string.Equals(a.Name.LocalName, filter, StringComparison.OrdinalIgnoreCase))
                        || element.Elements().Any(c => string.Equals(c.Name.LocalName, filter, StringComparison.OrdinalIgnoreCase)))
                    {
                        findings.Add($"{path}: default {filter} for every {name} (ItemDefinitionGroup)");
                    }
                }
            }

            if (PackageItems.Contains(name, StringComparer.Ordinal) && IsOstiumItem(element))
            {
                var id = element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value;
                foreach (var filter in AssetFilters)
                {
                    var onAttribute = element.Attributes()
                        .Any(a => string.Equals(a.Name.LocalName, filter, StringComparison.OrdinalIgnoreCase));
                    var onChild = element.Elements()
                        .Any(c => string.Equals(c.Name.LocalName, filter, StringComparison.OrdinalIgnoreCase));
                    if (onAttribute || onChild)
                    {
                        findings.Add($"{path}: {filter} on {id}");
                    }
                }
            }
        }

        return findings;
    }

    /// <summary>A response file (one MSBuild switch per line) that names the guard's code or its opt-out property.</summary>
    private static List<string> ScanResponseFile(string text, string path)
    {
        var findings = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            if (line.Contains(GuardCode, StringComparison.OrdinalIgnoreCase)
                || line.Contains("OstiumTestKitReason", StringComparison.OrdinalIgnoreCase))
            {
                findings.Add($"{path}: a response-file switch names {GuardCode} or OstiumTestKitReason");
            }
        }

        return findings;
    }

    private static IEnumerable<string> FilesWithExtension(string directory, string extension)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*" + extension))
        {
            yield return file;
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in FilesWithExtension(child, extension))
            {
                yield return file;
            }
        }
    }

    private static bool IsOstiumItem(XElement element)
    {
        var id = element.Attribute("Include")?.Value ?? element.Attribute("Update")?.Value;
        return id is not null && id.StartsWith("Ostium.", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> BuildFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (Extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in BuildFiles(child))
            {
                yield return file;
            }
        }
    }
}
