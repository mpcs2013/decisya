using System.Text.RegularExpressions;
using Ostium.Keycloak.Realm;
using DecisyaSecretRules = Decisya.AppHost.RealmSecretRules;

namespace Decisya.Identity.Tests;

/// <summary>
/// #375 stage 1 (ADR-0019 decision 3, G3 M-3 and M-4): Ostium's realm rules run next to Decisya's own
/// realm tests, on both committed realm files, with <see cref="DecisyaRealmProfiles"/>. Nothing of
/// Decisya's is deleted here. Each mutation case edits an in-memory copy of a realm file (never the
/// file) and the rule that owns the violation must report it, which is the proof stage 2 needs
/// before a Decisya test is removed. No Docker. Findings hold rule ids, subjects and fixed texts,
/// never a value.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OstiumRealmFileTests
{
    public static TheoryData<string> Files() => DecisyaRealmFiles.TheoryFiles();

    public static TheoryData<string, string> MutationCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var mutation in DecisyaRealmMutations.All)
        {
            foreach (var kind in new[] { RealmFileKind.Dev, RealmFileKind.Production })
            {
                data.Add(mutation.Name, DecisyaRealmFiles.Label(kind));
            }
        }

        return data;
    }

    public static TheoryData<string> ProbeViolations() => new()
    {
        nameof(ProbeVariant.ClientAdminApiMapper),
        nameof(ProbeVariant.ClientAudienceMapper),
        nameof(ProbeVariant.DefaultAudienceScope),
        nameof(ProbeVariant.DefaultAdminApiScope),
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void Today_realm_file_passes_every_Ostium_export_rule_with_Decisya_profile(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);
        var rawText = DecisyaRealmFiles.ReadRaw(kind);

        DecisyaRealmFiles.FindingRuleIds(kind, rawText).Should().BeEmpty(DecisyaRealmFiles.Describe(kind, rawText));
    }

    [Theory]
    [MemberData(nameof(MutationCases))]
    public void Ostium_rule_reports_the_mutated_copy_and_not_the_committed_file(string caseName, string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);
        var mutation = DecisyaRealmMutations.All.Single(candidate => candidate.Name == caseName);
        var rawText = DecisyaRealmFiles.ReadRaw(kind);

        // Causality: the committed file has no finding of this rule, so a finding below is the mutation's.
        DecisyaRealmFiles.FindingRuleIds(kind, rawText).Should().NotContain(mutation.RuleId);

        var mutatedText = DecisyaRealmMutations.Apply(rawText, mutation);

        mutatedText.Should().NotBe(rawText, "a mutation case that changes nothing proves nothing");
        DecisyaRealmFiles.FindingRuleIds(kind, mutatedText).Should().Contain(
            mutation.RuleId,
            $"case '{caseName}' on the {file} file must be reported by {mutation.RuleId}; got: "
            + DecisyaRealmFiles.Describe(kind, mutatedText));
    }

    [Fact]
    public void Mutation_case_names_are_unique_and_every_case_names_a_catalogue_rule()
    {
        DecisyaRealmMutations.All.Select(mutation => mutation.Name).Should().OnlyHaveUniqueItems();
        DecisyaRealmMutations.All.Select(mutation => mutation.RuleId).Distinct().Should().BeSubsetOf(
            RealmRuleStatusMap.Rules.Keys);
    }

    /// <summary>
    /// Under Decisya's empty allow-list <c>service-account.audience-must-be-optional</c> never meets a
    /// client, so the rule cannot be proven on a Decisya realm file. This probe declares one
    /// service-account client and proves the engine reports each form, the Admin API audience mapper
    /// (#223) among them. It is engine evidence, not coverage of a realm file (see the rule map).
    /// </summary>
    [Fact]
    public void Probe_profile_with_an_optional_audience_scope_has_no_audience_finding()
    {
        var findings = RealmChecks.CheckExport(
            DecisyaRealmMutations.ProbeDocument(ProbeVariant.Clean),
            DecisyaRealmProfiles.ServiceAccountProbe);

        findings.Findings.Select(finding => finding.RuleId).Should().NotContain(
            "service-account.audience-must-be-optional",
            DecisyaRealmFiles.Escape(findings.ToString()));
    }

    [Theory]
    [MemberData(nameof(ProbeViolations))]
    public void The_audience_rule_reports_each_probe_variant_including_the_Admin_API_audience_mapper(string variantName)
    {
        var variant = Enum.Parse<ProbeVariant>(variantName);

        var result = RealmChecks.CheckExport(
            DecisyaRealmMutations.ProbeDocument(variant),
            DecisyaRealmProfiles.ServiceAccountProbe);

        result.Findings.Select(finding => finding.RuleId).Should().Contain(
            "service-account.audience-must-be-optional",
            DecisyaRealmFiles.Escape($"probe variant {variantName}: {result}"));
    }

    /// <summary>
    /// G3 M-3: the profile is pinned as an exact set, like the exemption list and the parity allow-list,
    /// so widening it is a reviewed diff of this file. Every value is checked against the realm files
    /// or the constants it must equal.
    /// </summary>
    [Fact]
    public void The_profile_is_exactly_the_reviewed_declaration()
    {
        foreach (var (kind, redirect, postLogout, secondPlaceholder) in new[]
        {
            (RealmFileKind.Dev, DecisyaRealmProfiles.DevRedirectUri, DecisyaRealmProfiles.DevPostLogoutRedirectUri, "DECISYA_DEV_USER_PASSWORD"),
            (RealmFileKind.Production, "https://app.example.com/signin-oidc", "https://app.example.com/signout-callback-oidc", "DECISYA_REALM_APP_ORIGIN"),
        })
        {
            var profile = DecisyaRealmProfiles.For(kind);
            var label = DecisyaRealmFiles.Label(kind);

            profile.RealmName.Should().Be("decisya", label);

            var client = profile.Clients.Should().ContainSingle(label).Subject;
            client.ClientId.Should().Be("decisya-bff", label);
            client.Kind.Should().Be(ClientKind.Bff, label);
            client.RedirectUris.Should().Equal([redirect], label);
            client.PostLogoutRedirectUris.Should().Equal([postLogout], label);
            client.WebOrigins.Should().BeEmpty(label);
            client.SecretPlaceholder.Should().Be("DECISYA_BFF_CLIENT_SECRET", label);

            profile.ServiceAccounts.Should().BeEmpty($"{label}: no client may have a service account");
            profile.Placeholders.Should().Equal(["DECISYA_BFF_CLIENT_SECRET", secondPlaceholder], label);
            profile.ProtectedAudiences.Should().Equal(["decisya-api"], label);

            DescribeWriters(profile).Should().Equal(
                [
                    "roles|decisya-bff||realm-roles-id-token|oidc-usermodel-realm-role-mapper",
                    "roles|decisya-bff||realm-roles-access-token|oidc-usermodel-realm-role-mapper",
                    "tenant_id|decisya-bff||tenant_id|oidc-usermodel-attribute-mapper",
                ],
                $"{label}: the claim writers are exactly the three mappers RealmExportFileTests pins");

            profile.WebAuthn.Should().BeNull($"{label}: no WebAuthn concept before #337");
            profile.StepUp.Should().BeNull($"{label}: no step-up concept before #337");
            profile.ClosedSelfService.Should().BeNull($"{label}: no closed self-service concept before #337");
        }
    }

    [Fact]
    public void The_profile_placeholder_names_are_the_ones_RealmSecretRules_names()
    {
        // One source: the fixture's constants. The AppHost's literals (linked source) must spell the same names.
        DecisyaSecretRules.BffClientSecretPlaceholderLiteral.Should().Be("${" + KeycloakRealmFixture.ClientSecretVariable + "}");
        DecisyaSecretRules.DevUserPasswordPlaceholderLiteral.Should().Be("${" + KeycloakRealmFixture.DevUserPasswordVariable + "}");
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_profile_placeholders_equal_the_placeholders_the_realm_file_uses(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);
        var used = Regex.Matches(DecisyaRealmFiles.ReadRaw(kind), @"\$\{([^}]*)\}", RegexOptions.None, TimeSpan.FromSeconds(2))
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        used.Should().Equal(
            DecisyaRealmProfiles.For(kind).Placeholders.Order(StringComparer.Ordinal).ToList(),
            $"the {file} realm file uses exactly the placeholders its profile declares");
    }

    private static List<string> DescribeWriters(RealmProfile profile) =>
        profile.ClaimOwners
            .SelectMany(owner => owner.Writers.Select(writer =>
                $"{owner.ClaimName}|{writer.ClientId}|{writer.ClientScope}|{writer.MapperName}|{writer.MapperType}"))
            .ToList();
}
