using Decisya.AppHost;
using Ostium.Keycloak.Testing;

namespace Decisya.Bff.Tests;

/// <summary>
/// Decisya's declaration of the throwaway Keycloak for this project, shared by every
/// <c>Category=Integration</c> class that needs a real login. The pinned image
/// (<see cref="ContainerImages"/>, linked source), the committed <c>deploy/keycloak/decisya-realm.json</c>,
/// the realm name and the two placeholders are Decisya's; the container, the admin password, the secret
/// resolution and the start order are Ostium.Keycloak.Testing's (#374, ADR-0019 block 2).
/// </summary>
/// <remarks>
/// Lazy by construction (xUnit v3 constructs an assembly fixture for every run, the unit lane included):
/// the constructor only checks the options' shape; no container starts and no secret is resolved before
/// the first <c>EnsureStartedAsync</c>. This project runs its Integration classes serialized
/// (<c>ParallelMode.None</c>, see AssemblyInfo.cs) because of Keycloak login races.
/// </remarks>
public sealed class KeycloakBffFixture() : KeycloakFixture(CreateOptions())
{
    private const string ClientSecretVariable = "DECISYA_BFF_CLIENT_SECRET";
    private const string DevUserPasswordVariable = "DECISYA_DEV_USER_PASSWORD";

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
                IsValid = TestSecrets.IsValid,
                RuleName = TestSecrets.RuleName,
                GenerateFallback = TestSecrets.GenerateFallback,
            },
            new KeycloakPlaceholder
            {
                Name = DevUserPasswordVariable,
                IsValid = TestSecrets.IsValid,
                RuleName = TestSecrets.RuleName,
                GenerateFallback = TestSecrets.GenerateFallback,
            },
        ],
    };
}
