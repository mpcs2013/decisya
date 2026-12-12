using System.Text.Json.Nodes;
using Ostium.Keycloak.Realm;

namespace Decisya.Identity.Tests;

/// <summary>The status of one Ostium rule for one realm file (G3 M-4).</summary>
internal enum RuleStatus
{
    /// <summary>The rule runs on the file with Decisya's profile and has met a mutation case in <see cref="DecisyaRealmMutations"/>.</summary>
    Enforced,

    /// <summary>The rule needs a concept the realm does not have today; it passes (or never runs) for that reason. Recorded, not counted as a control.</summary>
    NotApplicableToday,

    /// <summary>The rule is off for a stated reason and #337's realm step turns it on.</summary>
    PendingIssue337,
}

/// <summary>A rule's status for each realm file and the reason for anything but <see cref="RuleStatus.Enforced"/>.</summary>
internal sealed record RuleClassification(RuleStatus Dev, RuleStatus Production, string Reason)
{
    internal RuleStatus For(RealmFileKind kind) => kind switch
    {
        RealmFileKind.Dev => Dev,
        RealmFileKind.Production => Production,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

/// <summary>
/// #375 G3 M-4: the pinned rule-status map. Its keys must equal the rule ids <c>Ostium.Keycloak.Realm</c>
/// 0.7.0 exposes (<c>RealmRuleIds</c>; the test enumerates them by reflection), so a rule added by a
/// later Ostium version fails the build until someone classifies it here. A rule is never switched
/// off for a category: every entry is one id with one status per file and a reason.
/// </summary>
internal static class RealmRuleStatusMap
{
    private const string EnforcedReason = "runs on the file; a mutation case in DecisyaRealmMutations makes it report";

    private const string LiveOnlyReason =
        "live-only rule: the file check never reports it. Decisya runs no live flow in stage 1 (running check skipped)";

    private const string NoBrowserClientReason =
        "no browser (public) client is declared; the concept is absent from both realm files, not a WebAuthn rule";

    private const string EmptyAllowListReason =
        "the service-account allow-list is empty (no client may have a service account); the rule never meets a client. "
        + "service-account.not-allowed is the enforced control. The engine is proven separately on a probe profile";

    private const string Pending337Reason =
        "needs the WebAuthn profile (and for two rules the StepUp or ClosedSelfService profile); "
        + "Decisya declares none until #337's realm step, which turns it on";

    internal static Dictionary<string, RuleClassification> Rules { get; } =
        new Dictionary<string, RuleClassification>(StringComparer.Ordinal)
        {
            ["client.password-grant-off"] = Enforced(),
            ["client.implicit-flow-off"] = Enforced(),
            ["client.service-accounts-off"] = Enforced(),
            ["client.device-grant-off"] = Enforced(),
            ["client.ciba-off"] = Enforced(),
            ["client.pkce-s256-required"] = Enforced(),
            ["client.redirect-uris-exact"] = Enforced(),
            ["client.web-origins-empty"] = Enforced(),
            ["client.web-origins-exact"] = NotApplicable(NoBrowserClientReason),
            ["client.confidential-required"] = Enforced(),
            ["client.public-required"] = NotApplicable(NoBrowserClientReason),
            ["client.full-scope-off"] = Enforced(),
            ["client.signature-algorithm"] = Enforced(),
            ["client.access-token-lifetime"] = Enforced(),
            ["client.secret-checked"] = NotApplicable(LiveOnlyReason),
            ["realm.client-undeclared"] = Enforced(),
            ["realm.client-missing"] = Enforced(),
            ["realm.admin-cli-password-grant"] = NotApplicable(LiveOnlyReason),
            ["realm.refresh-token-rotation"] = Enforced(),
            ["realm.access-token-lifetime"] = Enforced(),
            ["realm.signature-algorithm"] = Enforced(),
            ["realm.ssl-required"] = Enforced(),
            ["service-account.not-allowed"] = Enforced(),
            ["service-account.listed-client-missing"] = NotApplicable(EmptyAllowListReason),
            ["service-account.confidential-required"] = NotApplicable(EmptyAllowListReason),
            ["service-account.client-credentials-only"] = NotApplicable(EmptyAllowListReason),
            ["service-account.no-redirect-uris"] = NotApplicable(EmptyAllowListReason),
            ["service-account.audience-must-be-optional"] = NotApplicable(EmptyAllowListReason),
            ["service-account.audience-scope-missing"] = NotApplicable(EmptyAllowListReason),
            ["claim.single-writer"] = Enforced(),
            ["claim.writer-changed"] = Enforced(),
            ["export.placeholder-undeclared"] = Enforced(),
            ["export.secret-undeclared"] = Enforced(),
            ["export.secret-not-placeholder"] = Enforced(),
            ["export.credential-not-placeholder"] = Enforced(),
            ["export.key-material"] = Enforced(),
            ["webauthn.undeclared"] = Enforced(),
            ["webauthn.policy"] = Pending(),
            ["webauthn.authenticators"] = Pending(),
            ["webauthn.required-actions"] = Pending(),
            ["webauthn.no-email"] = Pending(),
            ["webauthn.events"] = Pending(),
            ["webauthn.level-map"] = Pending(),
            ["webauthn.step-up-flow"] = Pending(),
            ["webauthn.self-service"] = Pending(),
        };

    internal static string Display(RuleStatus status) => status switch
    {
        RuleStatus.Enforced => "enforced",
        RuleStatus.NotApplicableToday => "not-applicable-today",
        RuleStatus.PendingIssue337 => "pending-#337",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static RuleClassification Enforced() => new(RuleStatus.Enforced, RuleStatus.Enforced, EnforcedReason);

    private static RuleClassification NotApplicable(string reason) =>
        new(RuleStatus.NotApplicableToday, RuleStatus.NotApplicableToday, reason);

    private static RuleClassification Pending() =>
        new(RuleStatus.PendingIssue337, RuleStatus.PendingIssue337, Pending337Reason);
}

/// <summary>
/// #375 G3 M-4 tripwire: #337 cannot add WebAuthn to a realm file or to the profile while an Ostium
/// rule is still off. "Off" is <see cref="RuleStatus.PendingIssue337"/> for any rule, and
/// <see cref="RuleStatus.NotApplicableToday"/> for any <c>webauthn.*</c> rule. The other
/// not-applicable rules (live-only, browser client, service-account allow-list) are recorded with
/// their reason and do not depend on WebAuthn, so they do not trip the wire.
/// </summary>
internal static class RealmWebAuthnTripwire
{
    private const string WebAuthnRulePrefix = "webauthn.";

    internal static bool ProfileDeclaresWebAuthn(RealmProfile profile) =>
        profile.WebAuthn is not null || profile.StepUp is not null || profile.ClosedSelfService is not null;

    /// <summary>True when the realm document holds a WebAuthn policy key, execution, required action or credential type.</summary>
    internal static bool RealmTextHoldsWebAuthn(string rawText) => Holds(JsonNode.Parse(rawText));

    /// <summary>The rule ids that are off for the file (ordinal order).</summary>
    internal static List<string> RulesStillOff(RealmFileKind kind) =>
        RealmRuleStatusMap.Rules
            .Where(rule => IsOff(rule.Key, rule.Value.For(kind)))
            .Select(rule => rule.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Empty while WebAuthn is not declared; otherwise the rules that are still off (a non-empty list fails the tripwire test).</summary>
    internal static List<string> Violations(RealmFileKind kind, bool profileDeclaresWebAuthn, string rawText) =>
        profileDeclaresWebAuthn || RealmTextHoldsWebAuthn(rawText)
            ? RulesStillOff(kind)
            : [];

    private static bool IsOff(string ruleId, RuleStatus status) =>
        status == RuleStatus.PendingIssue337
        || (status == RuleStatus.NotApplicableToday && ruleId.StartsWith(WebAuthnRulePrefix, StringComparison.Ordinal));

    private static bool Holds(JsonNode? node) => node switch
    {
        JsonObject obj => obj.Any(property =>
            property.Key.StartsWith("webAuthnPolicy", StringComparison.OrdinalIgnoreCase) || Holds(property.Value)),
        JsonArray array => array.Any(Holds),
        JsonValue value => value.TryGetValue<string>(out var text) && text is not null && IsWebAuthnName(text),
        _ => false,
    };

    private static bool IsWebAuthnName(string text) =>
        string.Equals(text, "webauthn", StringComparison.OrdinalIgnoreCase)
        || text.StartsWith("webauthn-", StringComparison.OrdinalIgnoreCase);
}
