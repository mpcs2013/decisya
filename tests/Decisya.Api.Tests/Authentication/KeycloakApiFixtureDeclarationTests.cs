using Decisya.AppHost;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// #374 M-3 (T374-04, T374-07), no Docker: what <see cref="KeycloakApiFixture"/> declares to
/// Ostium.Keycloak.Testing. The image is the pinned reference from <see cref="ContainerImages"/> (digest
/// included), the realm file is the committed export only, no data volume, and the two placeholders keep
/// the names and a rule that rejects an empty value and a value outside the realm-safe charset.
/// </summary>
[Trait("Category", "Unit")]
public class KeycloakApiFixtureDeclarationTests
{
    [Fact]
    public void The_configured_image_is_the_pinned_ContainerImages_reference_with_a_digest()
    {
        var options = KeycloakApiFixture.CreateOptions();

        options.ImageReference.Should().Be(ContainerImages.Reference(
            ContainerImages.KeycloakRegistry, ContainerImages.KeycloakImage,
            ContainerImages.KeycloakTag, ContainerImages.KeycloakSha256));
        options.ImageReference.Should().Contain("@sha256:");
    }

    [Fact]
    public void The_realm_is_the_committed_decisya_export_only_and_no_data_volume_is_used()
    {
        var options = KeycloakApiFixture.CreateOptions();

        options.RealmFilePath.Should().Be(RepoPaths.Find(Path.Combine("deploy", "keycloak", "decisya-realm.json")));
        Path.IsPathFullyQualified(options.RealmFilePath).Should().BeTrue();
        options.RealmName.Should().Be("decisya");
        options.UseDataVolume.Should().BeFalse();
    }

    [Fact]
    public void The_placeholders_keep_Decisyas_variable_names_and_their_fallbacks_satisfy_the_rule()
    {
        var placeholders = KeycloakApiFixture.CreateOptions().Placeholders.ToList();

        placeholders.Select(p => p.Name).Should().Equal("DECISYA_BFF_CLIENT_SECRET", "DECISYA_DEV_USER_PASSWORD");
        foreach (var placeholder in placeholders)
        {
            placeholder.IsValid(placeholder.GenerateFallback()).Should().BeTrue();
            placeholder.IsValid(string.Empty).Should().BeFalse();
            placeholder.IsValid(null!).Should().BeFalse();
            placeholder.IsValid("a\"b").Should().BeFalse("a quote could break the realm JSON");
        }
    }

    [Fact]
    public async Task Constructing_the_fixture_accepts_the_declaration_and_starts_nothing()
    {
        await using var fixture = new KeycloakApiFixture();

        fixture.Should().NotBeNull();
    }
}
