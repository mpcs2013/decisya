using System.Reflection;
using Ostium.Keycloak.Realm;

namespace Decisya.Identity.Tests;

/// <summary>
/// #375 G3 M-4: the pinned rule-status map, its coverage of Ostium's catalogue, and the WebAuthn
/// tripwire. No Docker. The catalogue is read from the package itself (the public rule-id class
/// <c>RealmRuleIds</c>, by reflection on the assembly, so no rule id is typed twice); the README table
/// lists the same ids and is the fallback source if the class ever stops exposing them.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OstiumRealmRuleMapTests
{
    public static TheoryData<string> Files() => DecisyaRealmFiles.TheoryFiles();

    [Fact]
    public void The_map_covers_exactly_the_rule_ids_Ostium_exposes()
    {
        var catalogue = OstiumRuleCatalogue();

        catalogue.Should().NotBeEmpty("the catalogue is read from the package; an empty read would make this test vacuous");
        catalogue.Count.Should().BeGreaterThan(40, "0.7.0 exposes 45 rule ids");
        RealmRuleStatusMap.Rules.Keys.Order(StringComparer.Ordinal).Should().Equal(
            catalogue,
            "a rule id added or removed by an Ostium version must be classified here before the build is green");
    }

    [Fact]
    public void Every_rule_that_is_not_enforced_states_a_reason()
    {
        foreach (var (ruleId, classification) in RealmRuleStatusMap.Rules)
        {
            if (classification.Dev != RuleStatus.Enforced || classification.Production != RuleStatus.Enforced)
            {
                classification.Reason.Should().NotBeNullOrWhiteSpace($"{ruleId} is not enforced and needs a reason");
            }
        }
    }

    /// <summary>"Enforced" means a mutation case reports the rule: the map and the cases cannot drift apart.</summary>
    [Theory]
    [MemberData(nameof(Files))]
    public void The_enforced_rules_are_exactly_the_rules_a_mutation_case_covers(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);

        var enforced = RealmRuleStatusMap.Rules
            .Where(rule => rule.Value.For(kind) == RuleStatus.Enforced)
            .Select(rule => rule.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        var covered = DecisyaRealmMutations.All
            .Select(mutation => mutation.RuleId)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        enforced.Should().Equal(covered, $"{file}: enforced = has a mutation case");
    }

    /// <summary>Only <c>webauthn.undeclared</c> runs while no WebAuthn concept is declared; the other eight are pending #337.</summary>
    [Theory]
    [MemberData(nameof(Files))]
    public void Among_the_webauthn_rules_only_undeclared_is_enforced_and_the_rest_are_pending_337(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);

        var webAuthnRules = RealmRuleStatusMap.Rules
            .Where(rule => rule.Key.StartsWith("webauthn.", StringComparison.Ordinal))
            .ToList();

        webAuthnRules.Should().HaveCount(9);
        webAuthnRules.Single(rule => rule.Key == "webauthn.undeclared").Value.For(kind).Should().Be(RuleStatus.Enforced);
        webAuthnRules.Where(rule => rule.Key != "webauthn.undeclared")
            .Select(rule => RealmRuleStatusMap.Display(rule.Value.For(kind)))
            .Should().OnlyContain(status => status == "pending-#337");
    }

    /// <summary>
    /// The tripwire itself. It is silent while neither the realm file nor the profile declares WebAuthn,
    /// and it fails the build the moment #337 adds a WebAuthn element or concept while any rule is still
    /// off. Fixing it means moving each rule to <see cref="RuleStatus.Enforced"/> with a mutation case.
    /// </summary>
    [Theory]
    [MemberData(nameof(Files))]
    public void The_tripwire_is_silent_only_while_no_WebAuthn_is_declared_in_the_file_or_the_profile(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);

        var violations = RealmWebAuthnTripwire.Violations(
            kind,
            RealmWebAuthnTripwire.ProfileDeclaresWebAuthn(DecisyaRealmProfiles.For(kind)),
            DecisyaRealmFiles.ReadRaw(kind));

        violations.Should().BeEmpty(
            $"the {file} realm file or profile declares WebAuthn while these rules are still off: {string.Join(", ", violations)}");
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_tripwire_is_not_vacuous_it_lists_every_pending_rule_once_WebAuthn_is_declared(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);
        var rawText = DecisyaRealmFiles.ReadRaw(kind);

        var pending = RealmRuleStatusMap.Rules
            .Where(rule => rule.Value.For(kind) == RuleStatus.PendingIssue337)
            .Select(rule => rule.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        pending.Should().NotBeEmpty();

        RealmWebAuthnTripwire.Violations(kind, profileDeclaresWebAuthn: true, rawText).Should().Contain(pending);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void The_tripwire_fires_on_each_realm_copy_that_holds_a_WebAuthn_element(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);
        var rawText = DecisyaRealmFiles.ReadRaw(kind);

        foreach (var caseName in new[] { "webauthn-registration-action-is-a-default", "webauthn-authenticator-in-a-bound-flow" })
        {
            var mutation = DecisyaRealmMutations.All.Single(candidate => candidate.Name == caseName);
            var mutatedText = DecisyaRealmMutations.Apply(rawText, mutation);

            RealmWebAuthnTripwire.RealmTextHoldsWebAuthn(rawText).Should().BeFalse($"{file} holds no WebAuthn element today");
            RealmWebAuthnTripwire.RealmTextHoldsWebAuthn(mutatedText).Should().BeTrue($"{caseName} adds one");
            RealmWebAuthnTripwire.Violations(kind, profileDeclaresWebAuthn: false, mutatedText).Should().NotBeEmpty(caseName);
        }
    }

    [Fact]
    public void The_tripwire_detects_a_WebAuthn_policy_key_and_a_WebAuthn_credential_type()
    {
        RealmWebAuthnTripwire.RealmTextHoldsWebAuthn("""{"webAuthnPolicyRpEntityName":"x"}""").Should().BeTrue();
        RealmWebAuthnTripwire.RealmTextHoldsWebAuthn("""{"users":[{"credentials":[{"type":"webauthn-passwordless"}]}]}""").Should().BeTrue();
        RealmWebAuthnTripwire.RealmTextHoldsWebAuthn("""{"realm":"decisya","displayName":"Decisya"}""").Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Rules_are_off_one_id_at_a_time_never_for_a_category(string file)
    {
        var kind = DecisyaRealmFiles.Parse(file);

        // Every id has its own entry; no wildcard or prefix entry exists, and no status is shared by a pattern.
        RealmRuleStatusMap.Rules.Keys.Should().OnlyContain(id => !id.Contains('*', StringComparison.Ordinal));
        RealmWebAuthnTripwire.RulesStillOff(kind).Should().OnlyContain(id => RealmRuleStatusMap.Rules.ContainsKey(id));
    }

    private static List<string> OstiumRuleCatalogue()
    {
        var type = typeof(RealmChecks).Assembly.GetType("Ostium.Keycloak.Realm.RealmRuleIds", throwOnError: true)!;
        var ids = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType == typeof(string) && field.GetValue(null) is string id)
            {
                ids.Add(id);
            }
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            if (property.PropertyType == typeof(string) && property.GetValue(null) is string id)
            {
                ids.Add(id);
            }
        }

        return [.. ids];
    }
}
