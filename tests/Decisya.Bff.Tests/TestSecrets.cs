using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Decisya.Bff.Tests;

/// <summary>
/// The rule and the host fallback for the two realm-placeholder secrets of <see cref="KeycloakBffFixture"/>
/// (testcontainers skill: "generated per run... a fixture-generated value on the host... In CI a missing
/// value fails the test"). The resolution policy itself (host fallback, unset-in-CI failure, invalid-value
/// failure, never a value in a message) is Ostium.Keycloak.Testing's start order, step 5 (#374). This
/// project does not link <c>RealmSecretRules</c> (G2's csproj table links only <c>ContainerImages.cs</c>),
/// so the rule is a small, self-contained copy: a value must be set (this project's previous rule) and
/// use only letters, digits, <c>_</c> and <c>-</c>, so it can never break or inject into the realm JSON
/// (G3 T-04).
/// </summary>
internal static class TestSecrets
{
    private static readonly Regex Charset =
        new("^[A-Za-z0-9_-]+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal const string RuleName = "BffTestSecretRule";

    internal static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value) && Charset.IsMatch(value);

    internal static string GenerateFallback() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))[..32];
}
