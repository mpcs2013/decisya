using Decisya.AppHost;

namespace Decisya.Identity.Tests;

/// <summary>
/// G3 "Changes to the G2 design" item 1 / G4-17-02 / G6-01, retargeted for #374 (T374-07, T374-15):
/// the two realm-placeholder secrets are now resolved by Ostium.Keycloak.Testing's start order
/// (step 5), from the placeholders <see cref="KeycloakRealmFixture"/> declares. The three
/// branches:
/// <list type="bullet">
/// <item>host fallback: each declared placeholder's generator yields a value its own rule accepts
/// (the resolver itself runs only inside a start, which would start a container, so the unset-on-host
/// branch is held by this declaration check plus the package's own tests);</item>
/// <item>unset in CI: <c>EnsureStartedAsync</c> fails naming the variable, before any container exists;</item>
/// <item>set but invalid: it fails everywhere, and the value never reaches the message or <c>ToString()</c>.</item>
/// </list>
/// Both failing branches throw in step 5, before the container is built, so no test here uses Docker.
/// </summary>
/// <remarks>
/// Saves and restores every environment variable it touches. xUnit does not run the methods of one
/// class in parallel. The shared <see cref="KeycloakRealmFixture"/> reads the same variables when an
/// Integration test first starts it; that exposure is the one the previous resolver test had.
/// </remarks>
[Trait("Category", "Unit")]
public sealed class KeycloakRealmFixtureSecretResolutionTests
{
    private const string VariableName = KeycloakRealmFixture.ClientSecretVariable;
    private const string CiVariable = "CI";
    private const string GitHubActionsVariable = "GITHUB_ACTIONS";

    [Theory]
    [InlineData(KeycloakRealmFixture.ClientSecretVariable)]
    [InlineData(KeycloakRealmFixture.DevUserPasswordVariable)]
    public void On_the_host_with_the_variable_unset_the_declared_fallback_is_valid_under_the_declared_rule(string variableName)
    {
        var placeholder = KeycloakRealmFixture.CreateOptions().Placeholders.Single(p => p.Name == variableName);

        var value = placeholder.GenerateFallback();

        placeholder.IsValid(value).Should().BeTrue();
        placeholder.RuleName.Should().Be(nameof(RealmSecretRules));
        value.Should().NotBe(placeholder.GenerateFallback(), "a fallback is random per call");
    }

    [Fact]
    public void The_declared_placeholders_are_exactly_the_two_realm_variables_with_the_RealmSecretRules_rules()
    {
        var placeholders = KeycloakRealmFixture.CreateOptions().Placeholders.ToList();

        placeholders.Select(p => p.Name).Should().Equal(
            "DECISYA_BFF_CLIENT_SECRET", "DECISYA_DEV_USER_PASSWORD");
        placeholders.Single(p => p.Name == "DECISYA_BFF_CLIENT_SECRET")
            .IsValid(new string('a', RealmSecretRules.ClientSecretMinLength - 1) + "!").Should().BeFalse();
        placeholders.Single(p => p.Name == "DECISYA_DEV_USER_PASSWORD")
            .IsValid(new string('a', RealmSecretRules.DevPasswordMinLength - 1)).Should().BeFalse();
    }

    [Theory]
    [InlineData(CiVariable)]
    [InlineData(GitHubActionsVariable)]
    public async Task With_the_variable_unset_in_CI_resolution_fails_naming_that_variable(string ciSignalVariable)
    {
        using var scope = new EnvironmentScope();
        scope.Clear(VariableName, CiVariable, GitHubActionsVariable);
        scope.Set(ciSignalVariable, "true");

        var exception = await Record.ExceptionAsync(ResolveClientSecretAsync);

        exception.Should().NotBeNull().And.BeOfType<InvalidOperationException>();
        exception!.Message.Should().Contain(VariableName);
    }

    [Fact]
    public async Task A_set_but_charset_invalid_value_fails_even_on_the_host_with_CI_unset_and_the_value_never_reaches_the_message()
    {
        using var scope = new EnvironmentScope();
        scope.Clear(VariableName, CiVariable, GitHubActionsVariable);
        // Long enough to pass the length rule, but "!" is outside RealmSecretRules' charset,
        // so this is "set but invalid", not "unset" (G3 item 1's third branch).
        var invalidValue = new string('a', RealmSecretRules.ClientSecretMinLength - 1) + "!";
        scope.Set(VariableName, invalidValue);

        var exception = await Record.ExceptionAsync(ResolveClientSecretAsync);

        exception.Should().NotBeNull().And.BeOfType<InvalidOperationException>();
        exception!.Message.Should().Contain(VariableName);
        exception.Message.Should().Contain(nameof(RealmSecretRules));
        // G6-07b: the invalid value itself must never reach the message or ToString().
        exception.Message.Should().NotContain(invalidValue);
        exception.ToString().Should().NotContain(invalidValue);
    }

    /// <summary>
    /// Starts a private instance only to reach the resolution step. Both callers arrange a failing
    /// resolution, which throws before the container is built (README, start order step 5).
    /// </summary>
    private static async Task ResolveClientSecretAsync()
    {
        await using var fixture = new KeycloakRealmFixture();
        await fixture.EnsureStartedAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Saves the prior value of each named variable and restores it on dispose.</summary>
    private sealed class EnvironmentScope : IDisposable
    {
        private readonly Dictionary<string, string?> _originalValues = [];

        public void Clear(params string[] variableNames)
        {
            foreach (var name in variableNames)
            {
                Remember(name);
                Environment.SetEnvironmentVariable(name, null);
            }
        }

        public void Set(string variableName, string value)
        {
            Remember(variableName);
            Environment.SetEnvironmentVariable(variableName, value);
        }

        private void Remember(string variableName)
        {
            if (!_originalValues.ContainsKey(variableName))
            {
                _originalValues[variableName] = Environment.GetEnvironmentVariable(variableName);
            }
        }

        public void Dispose()
        {
            foreach (var (name, value) in _originalValues)
            {
                Environment.SetEnvironmentVariable(name, value);
            }
        }
    }
}
