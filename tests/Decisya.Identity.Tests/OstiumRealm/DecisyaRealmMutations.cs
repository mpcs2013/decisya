using System.Text.Json.Nodes;

namespace Decisya.Identity.Tests;

/// <summary>
/// One in-memory mutation of a realm document and the Ostium rule id that must report it
/// (G3 M-3: a Decisya test is deleted only when a mutation case shows the Ostium rule reports the
/// same violation; M-4: a rule is <c>enforced</c> only when it has met a mutation case).
/// </summary>
internal sealed record RealmMutation(string Name, string RuleId, Action<JsonObject> Apply);

/// <summary>The kinds of probe document for the service-account allow-list rules.</summary>
internal enum ProbeVariant
{
    Clean,
    ClientAdminApiMapper,
    ClientAudienceMapper,
    DefaultAudienceScope,
    DefaultAdminApiScope,
}

/// <summary>
/// The mutation cases, applied to a parsed copy of either realm file. The committed files are never
/// touched. Every case is independent of the file it is applied to (both files hold the
/// <c>decisya-bff</c> and <c>admin-cli</c> clients and the same four protocol mappers).
/// </summary>
internal static class DecisyaRealmMutations
{
    private const string AudienceMapperJson =
        """{"name":"audience","protocol":"openid-connect","protocolMapper":"oidc-audience-mapper","consentRequired":false,"config":{"included.custom.audience":"decisya-api","access.token.claim":"true","id.token.claim":"false"}}""";

    private const string AdminApiMapperJson =
        """{"name":"admin-api-audience","protocol":"openid-connect","protocolMapper":"oidc-admin-api-audience-mapper","consentRequired":false,"config":{}}""";

    internal static RealmMutation[] All { get; } =
    [
        // ---- client rules (decisya-bff)
        new("client-password-grant-enabled", "client.password-grant-off", root => Bff(root)["directAccessGrantsEnabled"] = true),
        new("client-implicit-flow-enabled", "client.implicit-flow-off", root => Bff(root)["implicitFlowEnabled"] = true),
        new("client-service-account-enabled", "client.service-accounts-off", root => Bff(root)["serviceAccountsEnabled"] = true),
        new("client-device-grant-enabled", "client.device-grant-off", root => Attributes(Bff(root))["oauth2.device.authorization.grant.enabled"] = "true"),
        new("client-ciba-enabled", "client.ciba-off", root => Attributes(Bff(root))["oidc.ciba.grant.enabled"] = "true"),
        new("client-pkce-method-plain", "client.pkce-s256-required", root => Attributes(Bff(root))["pkce.code.challenge.method"] = "plain"),
        new("client-extra-redirect-uri", "client.redirect-uris-exact", root => Bff(root)["redirectUris"]!.AsArray().Add("https://attacker.example/callback")),
        new("client-web-origin-added", "client.web-origins-empty", root => Bff(root)["webOrigins"]!.AsArray().Add("https://attacker.example")),
        new("client-made-public", "client.confidential-required", root => Bff(root)["publicClient"] = true),
        new("client-full-scope-allowed", "client.full-scope-off", root => Bff(root)["fullScopeAllowed"] = true),
        new("client-hmac-signature", "client.signature-algorithm", root => Attributes(Bff(root))["access.token.signed.response.alg"] = "HS256"),
        new("client-long-access-token", "client.access-token-lifetime", root => Attributes(Bff(root))["access.token.lifespan"] = "301"),

        // ---- realm rules
        new("realm-undeclared-client", "realm.client-undeclared", root => AddClient(root, Parse(RogueClientJson(serviceAccount: false, mapperJson: null)))),
        new("realm-bff-client-removed", "realm.client-missing", root => RemoveClient(root, DecisyaRealmProfiles.BffClientId)),
        new("realm-rotation-off", "realm.refresh-token-rotation", root => root["revokeRefreshToken"] = false),
        new("realm-long-access-token", "realm.access-token-lifetime", root => root["accessTokenLifespan"] = 301),
        new("realm-hmac-default-signature", "realm.signature-algorithm", root => root["defaultSignatureAlgorithm"] = "HS256"),
        new("realm-tls-not-required", "realm.ssl-required", root => root["sslRequired"] = "none"),

        // ---- service accounts: Decisya's allow-list is empty, so a stray service account is reported
        // by service-account.not-allowed, with or without an Admin API audience mapper (#223)
        new("service-account-client-added", "service-account.not-allowed", root => AddClient(root, Parse(RogueClientJson(serviceAccount: true, mapperJson: null)))),
        new("service-account-client-with-admin-api-audience-mapper", "service-account.not-allowed", root => AddClient(root, Parse(RogueClientJson(serviceAccount: true, mapperJson: AdminApiMapperJson)))),

        // ---- claims (G3 M-4: the roles and tenant_id writers)
        new("claim-roles-written-by-an-attribute-mapper", "claim.single-writer", root => AddMapper(Bff(root), Mapper("roles-from-attribute", "oidc-usermodel-attribute-mapper", "roles"))),
        new("claim-roles-nested-under-by-a-second-mapper", "claim.single-writer", root => AddMapper(Bff(root), Mapper("roles-nested", "oidc-usermodel-attribute-mapper", "roles.extra"))),
        new("claim-tenant-id-written-by-a-second-mapper", "claim.single-writer", root => AddMapper(Bff(root), Mapper("tenant-id-second", "oidc-hardcoded-claim-mapper", "tenant_id"))),
        new("claim-roles-access-token-writer-removed", "claim.writer-changed", root => RemoveMapper(Bff(root), DecisyaRealmProfiles.RolesAccessTokenMapper)),

        // ---- export file rules (secrets and placeholders)
        new("export-third-placeholder", "export.placeholder-undeclared", root => Attributes(Bff(root))["x-third"] = "${DECISYA_THIRD_VALUE}"),
        new("export-secret-on-a-second-client", "export.secret-undeclared", root => Client(root, "admin-cli")["secret"] = "${DECISYA_BFF_CLIENT_SECRET}"),
        new("export-literal-client-secret", "export.secret-not-placeholder", root => Bff(root)["secret"] = "not-a-placeholder"),
        new("export-literal-user-credential", "export.credential-not-placeholder", root => AddUser(root)),
        new("export-private-key-field", "export.key-material", root => root["components"]!.AsObject()["org.keycloak.keys.KeyProvider"] = Parse("""[{"providerId":"rsa","config":{"privateKey":["not-a-real-key"]}}]""")),

        // ---- webauthn.undeclared (stays on while the profile declares no WebAuthn). The README rule reads
        // executions and registration actions, not the policy keys, so these two are the triggers.
        new("webauthn-registration-action-is-a-default", "webauthn.undeclared", root => root["requiredActions"] = Parse("""[{"alias":"webauthn-register","name":"Webauthn Register","providerId":"webauthn-register","enabled":true,"defaultAction":true,"priority":70,"config":{}}]""")),
        new("webauthn-authenticator-in-a-bound-flow", "webauthn.undeclared", root => AddWebAuthnFlowAndBind(root)),
    ];

    /// <summary>Parses <paramref name="rawText"/>, applies the mutation and returns the mutated document as text.</summary>
    internal static string Apply(string rawText, RealmMutation mutation)
    {
        var root = JsonNode.Parse(rawText)!.AsObject();
        mutation.Apply(root);
        return root.ToJsonString();
    }

    /// <summary>
    /// The development realm plus one service-account client (<see cref="DecisyaRealmProfiles.ProbeClientId"/>)
    /// and its audience scope, built for <see cref="DecisyaRealmProfiles.ServiceAccountProbe"/>.
    /// </summary>
    internal static string ProbeDocument(ProbeVariant variant)
    {
        var root = JsonNode.Parse(DecisyaRealmFiles.ReadRaw(RealmFileKind.Dev))!.AsObject();

        var defaultScopes = variant switch
        {
            ProbeVariant.DefaultAudienceScope => Quote(DecisyaRealmProfiles.ProbeAudienceScope),
            ProbeVariant.DefaultAdminApiScope => Quote("kc-admin-api"),
            _ => string.Empty,
        };
        var optionalScopes = variant is ProbeVariant.DefaultAudienceScope or ProbeVariant.DefaultAdminApiScope
            ? string.Empty
            : Quote(DecisyaRealmProfiles.ProbeAudienceScope);
        var clientMappers = variant switch
        {
            ProbeVariant.ClientAdminApiMapper => AdminApiMapperJson,
            ProbeVariant.ClientAudienceMapper => AudienceMapperJson,
            _ => string.Empty,
        };

        var client = $$"""
            {"clientId":"{{DecisyaRealmProfiles.ProbeClientId}}","enabled":true,"protocol":"openid-connect","publicClient":false,
            "clientAuthenticatorType":"client-secret","secret":"${{{DecisyaRealmProfiles.ProbeSecretVariable}}}",
            "standardFlowEnabled":false,"implicitFlowEnabled":false,"directAccessGrantsEnabled":false,"serviceAccountsEnabled":true,
            "fullScopeAllowed":false,"redirectUris":[],"webOrigins":[],
            "attributes":{"oauth2.device.authorization.grant.enabled":"false","oidc.ciba.grant.enabled":"false","access.token.lifespan":"300"},
            "defaultClientScopes":[{{defaultScopes}}],"optionalClientScopes":[{{optionalScopes}}],"protocolMappers":[{{clientMappers}}]}
            """;
        AddClient(root, Parse(client));

        var audienceScope = $$"""{"name":"{{DecisyaRealmProfiles.ProbeAudienceScope}}","protocol":"openid-connect","protocolMappers":[{{AudienceMapperJson}}]}""";
        var adminApiScope = $$"""{"name":"kc-admin-api","protocol":"openid-connect","protocolMappers":[{{AdminApiMapperJson}}]}""";
        root["clientScopes"] = Parse(variant == ProbeVariant.DefaultAdminApiScope
            ? $"[{audienceScope},{adminApiScope}]"
            : $"[{audienceScope}]");

        return root.ToJsonString();
    }

    private static string Quote(string value) => "\"" + value + "\"";

    private static JsonNode Parse(string json) => JsonNode.Parse(json)!;

    private static string RogueClientJson(bool serviceAccount, string? mapperJson) => $$"""
        {"clientId":"rogue-client","enabled":true,"protocol":"openid-connect","publicClient":{{(serviceAccount ? "false" : "true")}},
        "standardFlowEnabled":false,"implicitFlowEnabled":false,"directAccessGrantsEnabled":false,"serviceAccountsEnabled":{{(serviceAccount ? "true" : "false")}},
        "fullScopeAllowed":false,"protocolMappers":[{{mapperJson}}]}
        """;

    private static JsonObject Client(JsonObject root, string clientId) =>
        root["clients"]!.AsArray().Select(client => client!.AsObject())
            .Single(client => client["clientId"]!.GetValue<string>() == clientId);

    private static JsonObject Bff(JsonObject root) => Client(root, DecisyaRealmProfiles.BffClientId);

    private static JsonObject Attributes(JsonObject client) => client["attributes"]!.AsObject();

    private static void AddClient(JsonObject root, JsonNode client) => root["clients"]!.AsArray().Add(client);

    private static void RemoveClient(JsonObject root, string clientId)
    {
        var clients = root["clients"]!.AsArray();
        clients.Remove(Client(root, clientId));
    }

    private static void AddMapper(JsonObject client, JsonObject mapper) => client["protocolMappers"]!.AsArray().Add(mapper);

    private static void RemoveMapper(JsonObject client, string mapperName)
    {
        var mappers = client["protocolMappers"]!.AsArray();
        var target = mappers.Single(mapper => mapper!["name"]!.GetValue<string>() == mapperName);
        mappers.Remove(target);
    }

    private static JsonObject Mapper(string name, string type, string claimName) => new()
    {
        ["name"] = name,
        ["protocol"] = "openid-connect",
        ["protocolMapper"] = type,
        ["consentRequired"] = false,
        ["config"] = new JsonObject
        {
            ["claim.name"] = claimName,
            ["access.token.claim"] = "true",
            ["id.token.claim"] = "true",
        },
    };

    private static void AddUser(JsonObject root)
    {
        var user = Parse("""{"username":"mutant","enabled":true,"credentials":[{"type":"password","value":"not-a-placeholder","temporary":false}]}""");
        if (root["users"] is JsonArray users)
        {
            users.Add(user);
        }
        else
        {
            root["users"] = new JsonArray(user);
        }
    }

    private static void AddWebAuthnFlowAndBind(JsonObject root)
    {
        var flow = Parse("""{"alias":"mutant-webauthn","description":"mutation case","providerId":"basic-flow","topLevel":true,"builtIn":false,"authenticationExecutions":[{"authenticator":"webauthn-authenticator-passwordless","requirement":"REQUIRED","priority":10,"authenticatorFlow":false,"userSetupAllowed":false}]}""");
        if (root["authenticationFlows"] is JsonArray flows)
        {
            flows.Add(flow);
        }
        else
        {
            root["authenticationFlows"] = new JsonArray(flow);
        }

        root["directGrantFlow"] = "mutant-webauthn";
    }
}
