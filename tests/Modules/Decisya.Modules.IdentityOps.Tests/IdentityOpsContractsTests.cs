using System.Security.Cryptography;
using System.Text;
using Decisya.Modules.IdentityOps.Contracts;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>
/// Issue #401, G2 rule R-P10 and G3 S401-03 (G1 Story 6 scenario 5, last bullet): the Contracts export exactly five types, the
/// status enum has no zero value, and <c>IdentityOpsScopes.Platform</c> is initialized, a version-4 UUID with the RFC 4122
/// variant, and appears in no text file under <c>src</c> or <c>deploy</c> (including both Keycloak realm files, so no token
/// can carry it) except <c>IdentityOpsScopes.cs</c>, in any case and with or without hyphens. The value is never written in
/// this file: the scan builds both spellings from the property at run time.
/// </summary>
[Trait("Category", "Unit")]
public class IdentityOpsContractsTests
{
    private const string ScopesFile = "src/Modules/IdentityOps/Decisya.Modules.IdentityOps.Contracts/IdentityOpsScopes.cs";

    private static readonly string[] SkippedFolders = ["bin", "obj", "node_modules", ".git", "dist", ".vs"];

    private static readonly string[] TextExtensions =
        [".cs", ".json", ".yaml", ".yml", ".md", ".sql", ".py", ".props", ".targets", ".csproj", ".txt", ".xml", ".sh", ".ps1", ".toml", ".config", ".ts", ".tsx", ".js", ".html"];

    [Fact]
    public void The_Contracts_export_exactly_IPersonResolver_PersonResolution_PersonResolutionStatus_IdentitySubject_and_IdentityOpsScopes()
    {
        var exported = typeof(IPersonResolver).Assembly.GetExportedTypes().Select(t => t.Name).ToList();

        exported.Should().BeEquivalentTo(["IdentityOpsScopes", "IdentitySubject", "IPersonResolver", "PersonResolution", "PersonResolutionStatus"]);
    }

    [Fact]
    public void The_status_enum_has_no_zero_member_so_a_default_value_is_never_a_status()
    {
        Enum.IsDefined(typeof(PersonResolutionStatus), 0).Should().BeFalse();
        Enum.GetValues<PersonResolutionStatus>().Select(v => (int)v).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void The_platform_scope_is_initialized_version_4_with_the_RFC_4122_variant()
    {
        var text = IdentityOpsScopes.Platform.Value.ToString("D");

        IdentityOpsScopes.Platform.Value.Should().NotBe(Guid.Empty);
        IdentityOpsScopes.Platform.Value.Version.Should().Be(4);
        "89ab".Should().Contain(text[19].ToString());
    }

    // G6-401-01: the digest pins the value without writing it out. Changing the value needs an ADR-0028 decision and
    // a migration of the existing platform links, never an edit of this constant alone.
    [Fact]
    public void The_platform_scope_value_is_pinned_by_its_sha256_digest()
    {
        var text = IdentityOpsScopes.Platform.Value.ToString("D");

        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        digest.Should().Be("526f5e3ea7426146157c939ede9189cad82aa0f5a4251ed30d69872af3138afd");
    }

    [Fact]
    public void The_platform_scope_value_appears_only_in_IdentityOpsScopes_cs_under_src_and_deploy()
    {
        var hyphenated = IdentityOpsScopes.Platform.Value.ToString("D");
        var compact = IdentityOpsScopes.Platform.Value.ToString("N");
        var hits = new List<string>();
        var scanned = 0;

        foreach (var root in new[] { RepoPaths.Find("src"), RepoPaths.Find("deploy") })
        {
            foreach (var file in TextFiles(root))
            {
                scanned++;
                var text = File.ReadAllText(file);
                if (text.Contains(hyphenated, StringComparison.OrdinalIgnoreCase) || text.Contains(compact, StringComparison.OrdinalIgnoreCase))
                {
                    hits.Add(Path.GetRelativePath(RepoPaths.Find(string.Empty), file).Replace('\\', '/'));
                }
            }
        }

        scanned.Should().BeGreaterThan(100, "the scan reached the source and deploy trees");
        hits.Should().Equal(ScopesFile);
        File.Exists(RepoPaths.Find(ScopesFile)).Should().BeTrue();
    }

    [Fact]
    public void Both_Keycloak_realm_files_exist_and_hold_no_platform_scope_value()
    {
        var hyphenated = IdentityOpsScopes.Platform.Value.ToString("D");
        var compact = IdentityOpsScopes.Platform.Value.ToString("N");

        foreach (var realm in new[] { "deploy/keycloak/decisya-realm.json", "deploy/keycloak/production/realm-decisya.json" })
        {
            var path = RepoPaths.Find(realm);
            File.Exists(path).Should().BeTrue(realm);
            var text = File.ReadAllText(path);
            text.Should().NotContainEquivalentOf(hyphenated, realm);
            text.Should().NotContainEquivalentOf(compact, realm);
        }
    }

    private static IEnumerable<string> TextFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (!SkippedFolders.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
                {
                    pending.Push(child);
                }
            }

            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if (TextExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
        }
    }
}
