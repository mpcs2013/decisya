using Decisya.AppHost;

namespace Decisya.Identity.Tests;

/// <summary>
/// #374 M-3 (T374-04, T374-05, T374-08), no Docker: what <see cref="KeycloakRealmFixture"/> declares to
/// Ostium.Keycloak.Testing. The image is the pinned reference from <see cref="ContainerImages"/>
/// (digest included), the realm file is Decisya's committed export and nothing else, the realm and the
/// placeholders are Decisya's, and Keycloak's data directory is not a volume.
/// </summary>
[Trait("Category", "Unit")]
public class KeycloakFixtureDeclarationTests
{
    [Fact]
    public void The_configured_image_is_the_pinned_ContainerImages_reference_with_a_digest()
    {
        var options = KeycloakRealmFixture.CreateOptions();

        options.ImageReference.Should().Be(ContainerImages.Reference(
            ContainerImages.KeycloakRegistry, ContainerImages.KeycloakImage,
            ContainerImages.KeycloakTag, ContainerImages.KeycloakSha256));
        options.ImageReference.Should().Contain("@sha256:");
    }

    [Fact]
    public void The_realm_is_the_committed_decisya_export_only_and_no_data_volume_is_used()
    {
        var options = KeycloakRealmFixture.CreateOptions();

        options.RealmFilePath.Should().Be(RepoPaths.Find(Path.Combine("deploy", "keycloak", "decisya-realm.json")));
        Path.IsPathFullyQualified(options.RealmFilePath).Should().BeTrue();
        options.RealmName.Should().Be("decisya");
        options.UseDataVolume.Should().BeFalse();
    }

    [Fact]
    public async Task Constructing_the_fixture_accepts_the_declaration_and_starts_nothing()
    {
        // The constructor checks the options' shape only (README): a wrong image, path, realm name or
        // placeholder fails here, and nothing else runs. Resolving a secret or starting a container
        // happens only in EnsureStartedAsync, which this test never calls. Run with CI=true and the
        // two DECISYA_* variables unset, the unit lane proves the same for every run (G6-01).
        await using var fixture = new KeycloakRealmFixture();

        fixture.Should().NotBeNull();
    }
}
