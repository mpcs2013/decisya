using Ostium.Keycloak.Realm;

namespace Decisya.Identity.Tests;

/// <summary>Which of the two committed realm files a check runs on.</summary>
internal enum RealmFileKind
{
    Dev,
    Production,
}

/// <summary>
/// #375 (ADR-0019 decision 3, G3 M-3/M-4): Decisya's declaration for <c>Ostium.Keycloak.Realm</c>.
/// Ostium has no defaults, so every literal and every list is written out here once. One profile
/// per realm file, because the two files differ in their placeholder set and in their redirect
/// addresses (the production file holds <c>${DECISYA_REALM_APP_ORIGIN}</c>, which the structural
/// check sees only after the origin is substituted, see <see cref="DecisyaRealmFiles"/>).
/// </summary>
/// <remarks>
/// <para>What an empty list means, for each list this profile leaves empty (README, "Declare a profile"):</para>
/// <list type="bullet">
/// <item><c>ServiceAccounts = []</c>: no client may have a service account. It is strict, not
/// "unchecked": <c>service-account.not-allowed</c> reports any client with one. Both realm files
/// have none today (G3 search, 2026-12-05).</item>
/// <item><c>WebOrigins = []</c> on the BFF client: <c>client.web-origins-empty</c> requires that the
/// client states no web origin. Strict.</item>
/// </list>
/// <para>Lists that are NOT empty here, and what empty would have meant: <c>ClaimOwners</c> (empty: no
/// claim ownership is checked at all), <c>Placeholders</c> (empty: no <c>${...}</c> allowed),
/// <c>ProtectedAudiences</c> (empty: the live admin-cli check compares no audience; it is read by
/// <c>RealmChecks.CheckRunningRealmAsync</c> and the live flows only, which stage 1 does not run).</para>
/// <para><c>WebAuthn</c>, <c>StepUp</c> and <c>ClosedSelfService</c> are <c>null</c>: today's realm uses
/// none of them (#337 adds them). With <c>WebAuthn = null</c> the five <c>webauthn.*</c> rules do not
/// run, but <c>webauthn.undeclared</c> still reports a realm that uses WebAuthn anyway. The tripwire
/// in <see cref="RealmWebAuthnTripwire"/> fails as soon as this changes while a rule is still off.</para>
/// <para>Values that already exist elsewhere are referenced, not retyped: the realm name and the two
/// placeholder names come from <see cref="KeycloakRealmFixture"/>, whose constants
/// <c>RealmSecretRules</c> (linked from the AppHost) is checked against by a test.</para>
/// </remarks>
internal static class DecisyaRealmProfiles
{
    internal const string RealmName = KeycloakRealmFixture.RealmName;

    internal const string BffClientId = "decisya-bff";

    /// <summary>The audience the BFF's audience mapper adds (the Api's <c>aud</c>).</summary>
    internal const string ApiAudience = "decisya-api";

    internal const string RolesClaim = "roles";

    internal const string TenantClaim = "tenant_id";

    internal const string RolesIdTokenMapper = "realm-roles-id-token";

    internal const string RolesAccessTokenMapper = "realm-roles-access-token";

    internal const string TenantMapper = "tenant_id";

    internal const string RealmRoleMapperType = "oidc-usermodel-realm-role-mapper";

    internal const string UserAttributeMapperType = "oidc-usermodel-attribute-mapper";

    /// <summary>The production file's origin placeholder (not a Decisya fixture variable: the wrapper derives it).</summary>
    internal const string ProductionOriginVariable = "DECISYA_REALM_APP_ORIGIN";

    /// <summary>
    /// The origin the production check substitutes for the placeholder, in memory only. A neutral
    /// example host: the committed file is never rewritten, and the origin is not a deployment value.
    /// </summary>
    internal const string ProductionOriginSubstitute = "https://app.example.com";

    internal const string DevRedirectUri = "https://localhost:7200/signin-oidc";

    internal const string DevPostLogoutRedirectUri = "https://localhost:7200/signout-callback-oidc";

    internal const string ProbeClientId = "probe-service-account";

    internal const string ProbeAudienceScope = "probe-audience";

    internal const string ProbeSecretVariable = "PROBE_SA_CLIENT_SECRET";

    /// <summary>The profile for <c>deploy/keycloak/decisya-realm.json</c>. Placeholders: the BFF secret and the dev password.</summary>
    internal static RealmProfile Dev { get; } = Create(
        DevRedirectUri,
        DevPostLogoutRedirectUri,
        KeycloakRealmFixture.DevUserPasswordVariable);

    /// <summary>
    /// The profile for <c>deploy/keycloak/production/realm-decisya.json</c>. Placeholders: the BFF
    /// secret and the app origin. The redirect addresses are the origin-substituted ones.
    /// </summary>
    internal static RealmProfile Production { get; } = Create(
        ProductionOriginSubstitute + "/signin-oidc",
        ProductionOriginSubstitute + "/signout-callback-oidc",
        ProductionOriginVariable);

    /// <summary>
    /// A test-only variant of <see cref="Dev"/> that declares ONE service-account client, so the
    /// allow-list rules (<c>service-account.audience-must-be-optional</c> and the others) meet a
    /// client at all. Decisya's real profiles have an empty allow-list, under which those rules
    /// never run. This probe proves the engine reports the Admin API audience mapper (#223); it is
    /// not coverage of a Decisya realm file.
    /// </summary>
    internal static RealmProfile ServiceAccountProbe { get; } = new()
    {
        RealmName = RealmName,
        Clients =
        [
            new ClientProfile
            {
                ClientId = BffClientId,
                Kind = ClientKind.Bff,
                RedirectUris = [DevRedirectUri],
                PostLogoutRedirectUris = [DevPostLogoutRedirectUri],
                WebOrigins = [],
                SecretPlaceholder = KeycloakRealmFixture.ClientSecretVariable,
            },
        ],
        ServiceAccounts =
        [
            new ServiceAccountProfile
            {
                ClientId = ProbeClientId,
                AudienceScopes = [new AudienceScope { ScopeName = ProbeAudienceScope, Audience = ApiAudience }],
                SecretPlaceholder = ProbeSecretVariable,
            },
        ],
        ClaimOwners =
        [
            new ClaimOwnership
            {
                ClaimName = RolesClaim,
                Writers =
                [
                    ClaimWriter.OnClient(BffClientId, RolesIdTokenMapper, RealmRoleMapperType),
                    ClaimWriter.OnClient(BffClientId, RolesAccessTokenMapper, RealmRoleMapperType),
                ],
            },
        ],
        Placeholders =
        [
            KeycloakRealmFixture.ClientSecretVariable,
            KeycloakRealmFixture.DevUserPasswordVariable,
            ProbeSecretVariable,
        ],
        ProtectedAudiences = [ApiAudience],
    };

    internal static RealmProfile For(RealmFileKind kind) => kind switch
    {
        RealmFileKind.Dev => Dev,
        RealmFileKind.Production => Production,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static RealmProfile Create(string redirectUri, string postLogoutRedirectUri, string secondPlaceholder) => new()
    {
        RealmName = RealmName,
        Clients =
        [
            new ClientProfile
            {
                ClientId = BffClientId,
                Kind = ClientKind.Bff,
                RedirectUris = [redirectUri],
                PostLogoutRedirectUris = [postLogoutRedirectUri],
                WebOrigins = [],
                SecretPlaceholder = KeycloakRealmFixture.ClientSecretVariable,
            },
        ],
        ServiceAccounts = [],
        ClaimOwners =
        [
            // G3 M-4: exactly the two realm-role mappers of decisya-bff write "roles" (one per token
            // type), and exactly one attribute mapper writes "tenant_id". This is what
            // RealmExportFileTests.Only_the_two_realm_role_mappers_write_the_roles_claim pins.
            new ClaimOwnership
            {
                ClaimName = RolesClaim,
                Writers =
                [
                    ClaimWriter.OnClient(BffClientId, RolesIdTokenMapper, RealmRoleMapperType),
                    ClaimWriter.OnClient(BffClientId, RolesAccessTokenMapper, RealmRoleMapperType),
                ],
            },
            new ClaimOwnership
            {
                ClaimName = TenantClaim,
                Writers = [ClaimWriter.OnClient(BffClientId, TenantMapper, UserAttributeMapperType)],
            },
        ],
        Placeholders = [KeycloakRealmFixture.ClientSecretVariable, secondPlaceholder],
        ProtectedAudiences = [ApiAudience],
    };
}
