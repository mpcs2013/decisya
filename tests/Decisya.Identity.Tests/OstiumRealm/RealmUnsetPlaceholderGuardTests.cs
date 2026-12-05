using Decisya.AppHost;
using Ostium.Keycloak.Testing;

namespace Decisya.Identity.Tests;

/// <summary>
/// #375 item 7, reduced to the public API. The package's refusal of an unset or invalid placeholder
/// (start order step 5) can not be driven here without Docker: the only public inputs are process
/// environment variables, which parallel tests must not change, and the injectable lookup is internal.
/// That behaviour stays covered by <see cref="KeycloakRealmFixtureSecretResolutionTests"/> (dev file, the
/// Ostium fixture itself), by the Docker test <c>ProductionUnsetPlaceholderTests</c> and by the wrapper
/// tests. What this class adds, with no environment and no container: the Ostium fixture accepts a
/// declaration for each realm file whose placeholders are exactly the ones the profile and the file use
/// (the constructor checks the shape of the options only).
/// </summary>
[Trait("Category", "Unit")]
public sealed class RealmUnsetPlaceholderGuardTests
{
    private const string SecretVariable = KeycloakRealmFixture.ClientSecretVariable;

    private const string PasswordVariable = KeycloakRealmFixture.DevUserPasswordVariable;

    private const string OriginVariable = DecisyaRealmProfiles.ProductionOriginVariable;

    [Fact]
    public async Task The_Ostium_fixture_accepts_the_dev_declaration_and_names_exactly_the_profile_placeholders()
    {
        var options = DevOptions();

        await using var fixture = new ProbeFixture(options);

        options.Placeholders.Select(placeholder => placeholder.Name).Order(StringComparer.Ordinal).ToList().Should().Equal(
            DecisyaRealmProfiles.Dev.Placeholders.Order(StringComparer.Ordinal).ToList());
    }

    [Fact]
    public async Task The_Ostium_fixture_accepts_the_production_declaration_and_names_exactly_the_profile_placeholders()
    {
        var options = ProductionOptions();

        await using var fixture = new ProbeFixture(options);

        options.Placeholders.Select(placeholder => placeholder.Name).Order(StringComparer.Ordinal).ToList().Should().Equal(
            DecisyaRealmProfiles.Production.Placeholders.Order(StringComparer.Ordinal).ToList());
    }

    [Theory]
    [InlineData("not-an-origin")]
    [InlineData("http://app.example.com")]
    [InlineData("https://app.example.com/")]
    [InlineData("https://app.example.com/path")]
    [InlineData("")]
    public void The_production_origin_rule_rejects_values_that_are_not_a_bare_https_origin(string value)
    {
        ProductionOptions().Placeholders.Single(placeholder => placeholder.Name == OriginVariable)
            .IsValid(value).Should().BeFalse();
    }

    [Fact]
    public void The_production_origin_rule_accepts_the_origin_the_check_substitutes()
    {
        ProductionOptions().Placeholders.Single(placeholder => placeholder.Name == OriginVariable)
            .IsValid(DecisyaRealmProfiles.ProductionOriginSubstitute).Should().BeTrue();
    }

    private static KeycloakFixtureOptions DevOptions() => new()
    {
        ImageReference = KeycloakRealmFixture.ImageReference,
        RealmFilePath = DecisyaRealmFiles.FilePath(RealmFileKind.Dev),
        RealmName = KeycloakRealmFixture.RealmName,
        Placeholders =
        [
            new KeycloakPlaceholder
            {
                Name = SecretVariable,
                IsValid = RealmSecretRules.IsValidClientSecret,
                RuleName = nameof(RealmSecretRules),
                GenerateFallback = () => Canaries.SecretShaped(RealmSecretRules.ClientSecretMinLength),
            },
            new KeycloakPlaceholder
            {
                Name = PasswordVariable,
                IsValid = RealmSecretRules.IsValidDevPassword,
                RuleName = nameof(RealmSecretRules),
                GenerateFallback = () => Canaries.SecretShaped(RealmSecretRules.DevPasswordMinLength),
            },
        ],
    };

    private static KeycloakFixtureOptions ProductionOptions() => new()
    {
        ImageReference = KeycloakRealmFixture.ImageReference,
        RealmFilePath = DecisyaRealmFiles.FilePath(RealmFileKind.Production),
        RealmName = KeycloakRealmFixture.RealmName,
        Placeholders =
        [
            new KeycloakPlaceholder
            {
                Name = SecretVariable,
                IsValid = RealmSecretRules.IsValidClientSecret,
                RuleName = nameof(RealmSecretRules),
                GenerateFallback = () => Canaries.SecretShaped(RealmSecretRules.ClientSecretMinLength),
            },
            new KeycloakPlaceholder
            {
                Name = OriginVariable,
                IsValid = IsValidOrigin,
                RuleName = nameof(IsValidOrigin),
                GenerateFallback = () => DecisyaRealmProfiles.ProductionOriginSubstitute,
            },
        ],
    };

    /// <summary>An absolute https origin with no path, query or trailing slash: what the production wrapper derives.</summary>
    private static bool IsValidOrigin(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsolutePath == "/"
        && string.IsNullOrEmpty(uri.Query)
        && !value.EndsWith('/');

    private sealed class ProbeFixture : KeycloakFixture
    {
        public ProbeFixture(KeycloakFixtureOptions options)
            : base(options)
        {
        }
    }
}
