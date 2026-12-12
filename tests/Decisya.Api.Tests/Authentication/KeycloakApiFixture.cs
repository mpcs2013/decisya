using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Decisya.AppHost;
using Ostium.Keycloak.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Harness B (G2): Decisya's declaration of the throwaway Keycloak for this project, shared by every
/// <c>Category=Integration</c> class that needs a real login. The pinned image
/// (<see cref="ContainerImages"/>, linked source), the committed <c>deploy/keycloak/decisya-realm.json</c>,
/// the realm name and the two placeholders are Decisya's; the container, the admin password, the secret
/// resolution and the start order are Ostium.Keycloak.Testing's (#374, ADR-0019 block 2).
/// </summary>
/// <remarks>
/// Lazy by construction (G6-01): the constructor only checks the options' shape; no container starts
/// and no secret is resolved before the first <c>EnsureStartedAsync</c>.
/// </remarks>
public sealed class KeycloakApiFixture() : KeycloakFixture(CreateOptions())
{
    private const string ClientSecretVariable = "DECISYA_BFF_CLIENT_SECRET";
    private const string DevUserPasswordVariable = "DECISYA_DEV_USER_PASSWORD";
    private const string RuleName = "ApiTestSecretRule";

    /// <summary>The pinned image: <c>registry/image:tag@sha256:digest</c>, always from <see cref="ContainerImages"/>.</summary>
    internal static string ImageReference { get; } = ContainerImages.Reference(
        ContainerImages.KeycloakRegistry, ContainerImages.KeycloakImage,
        ContainerImages.KeycloakTag, ContainerImages.KeycloakSha256);

    /// <summary>The value supplied to the container as <c>DECISYA_BFF_CLIENT_SECRET</c>. Valid once started.</summary>
    public string ClientSecret => GetValue(ClientSecretVariable);

    /// <summary>The value supplied to the container as <c>DECISYA_DEV_USER_PASSWORD</c>. Valid once started.</summary>
    public string DevUserPassword => GetValue(DevUserPasswordVariable);

    /// <summary>Everything Decisya owns about this Keycloak: the pinned image, the committed realm file, no data volume.</summary>
    internal static KeycloakFixtureOptions CreateOptions() => new()
    {
        ImageReference = ImageReference,
        RealmFilePath = RepoPaths.Find(Path.Combine("deploy", "keycloak", "decisya-realm.json")),
        RealmName = "decisya",
        Placeholders =
        [
            new KeycloakPlaceholder
            {
                Name = ClientSecretVariable,
                IsValid = IsValidSecret,
                RuleName = RuleName,
                GenerateFallback = GenerateSecret,
            },
            new KeycloakPlaceholder
            {
                Name = DevUserPasswordVariable,
                IsValid = IsValidSecret,
                RuleName = RuleName,
                GenerateFallback = GenerateSecret,
            },
        ],
    };

    /// <summary>
    /// The rule this project's resolver applied before (a value must be set), plus the charset of
    /// <c>RealmSecretRules</c> (letters, digits, <c>_</c> and <c>-</c>) so a value can never break or
    /// inject into the realm JSON (G3 T-04). <c>RealmSecretRules</c> itself is not linked into this
    /// project (its csproj links only <c>ContainerImages.cs</c>).
    /// </summary>
    internal static bool IsValidSecret(string? value) =>
        !string.IsNullOrEmpty(value) && SecretCharset.IsMatch(value);

    internal static string GenerateSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))[..32];

    private static readonly Regex SecretCharset =
        new("^[A-Za-z0-9_-]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
}
