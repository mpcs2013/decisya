using System.Security.Cryptography;
using Decisya.AppHost;
using Ostium.Keycloak.Testing;

namespace Decisya.Identity.Tests;

/// <summary>
/// Decisya's declaration of the throwaway Keycloak for this project: the pinned image
/// (<see cref="ContainerImages"/>, linked source), the committed
/// <c>deploy/keycloak/decisya-realm.json</c>, the realm name and the two realm placeholders.
/// The container, the admin password, the secret resolution and the start order are
/// Ostium.Keycloak.Testing's (#374, ADR-0019 block 2); this class holds no start code.
/// </summary>
/// <remarks>
/// <para>
/// One instance is the assembly fixture shared by every read-only <c>Category=Integration</c>
/// class. A test that disturbs the instance (a restart, a state change, a wrong password) creates
/// its own with <c>new KeycloakRealmFixture()</c> and disposes it.
/// </para>
/// <para>
/// Lazy by construction (G6-01): the constructor only checks the options' shape; no container
/// starts and no secret is resolved before the first <c>EnsureStartedAsync</c>, so xUnit v3's
/// unconditional assembly-fixture construction costs the unit lane nothing.
/// </para>
/// </remarks>
public sealed class KeycloakRealmFixture() : KeycloakFixture(CreateOptions())
{
    /// <summary>The realm the committed export defines.</summary>
    public const string RealmName = "decisya";

    /// <summary>The environment variable (and realm placeholder) for the <c>decisya-bff</c> client secret.</summary>
    public const string ClientSecretVariable = "DECISYA_BFF_CLIENT_SECRET";

    /// <summary>The environment variable (and realm placeholder) for the seeded users' password.</summary>
    public const string DevUserPasswordVariable = "DECISYA_DEV_USER_PASSWORD";

    /// <summary>The pinned image: <c>registry/image:tag@sha256:digest</c>, always from <see cref="ContainerImages"/>.</summary>
    internal static string ImageReference { get; } = ContainerImages.Reference(
        ContainerImages.KeycloakRegistry, ContainerImages.KeycloakImage,
        ContainerImages.KeycloakTag, ContainerImages.KeycloakSha256);

    /// <summary>The value supplied to the container as <c>DECISYA_BFF_CLIENT_SECRET</c>. Valid once started.</summary>
    public string ClientSecret => GetValue(ClientSecretVariable);

    /// <summary>The value supplied to the container as <c>DECISYA_DEV_USER_PASSWORD</c>. Valid once started.</summary>
    public string DevUserPassword => GetValue(DevUserPasswordVariable);

    /// <summary>
    /// Everything Decisya owns about this Keycloak. The image is passed explicitly (the package
    /// has no default); the realm file is the committed export and nothing else; no data volume.
    /// </summary>
    internal static KeycloakFixtureOptions CreateOptions() => new()
    {
        ImageReference = ImageReference,
        RealmFilePath = RepoPaths.Find(Path.Combine("deploy", "keycloak", "decisya-realm.json")),
        RealmName = RealmName,
        Placeholders =
        [
            new KeycloakPlaceholder
            {
                Name = ClientSecretVariable,
                IsValid = RealmSecretRules.IsValidClientSecret,
                RuleName = nameof(RealmSecretRules),
                GenerateFallback = () => GenerateHex(RealmSecretRules.ClientSecretMinLength),
            },
            new KeycloakPlaceholder
            {
                Name = DevUserPasswordVariable,
                IsValid = RealmSecretRules.IsValidDevPassword,
                RuleName = nameof(RealmSecretRules),
                GenerateFallback = () => GenerateHex(RealmSecretRules.DevPasswordMinLength),
            },
        ],
    };

    private static string GenerateHex(int length) =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(length))[..length];
}
