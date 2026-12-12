using System.Reflection;
using Decisya.Api.Tests.Authentication;
using Ostium.Keycloak.Testing;

namespace Decisya.Api.Tests.Architecture;

/// <summary>
/// G2 (mirrors <c>Decisya.Identity.Tests/IntegrationCategoryTraitGuardTests</c>): every class
/// that takes <see cref="KeycloakApiFixture"/> or <see cref="TenancyDatabaseFixture"/> (via
/// assembly-fixture constructor injection) needs Docker and must carry
/// <c>[Trait("Category", "Integration")]</c>, so ci.yml's unit step excludes it.
/// #374 (T374-15): <see cref="KeycloakApiFixture"/> is now Decisya's declaration over Ostium's
/// <see cref="KeycloakFixture"/>; the guard matches the declaration, the package's base type and the
/// database fixture.
/// </summary>
[Trait("Category", "Unit")]
public class IntegrationCategoryTraitGuardTests
{
    [Fact]
    public void Every_class_that_takes_a_Docker_needing_fixture_carries_the_Integration_category_trait()
    {
        var assembly = typeof(IntegrationCategoryTraitGuardTests).Assembly;

        var fixtureConsumers = assembly.GetTypes()
            .Where(type => type.IsPublic && type != typeof(IntegrationCategoryTraitGuardTests))
            .Where(UsesADockerNeedingFixture)
            .ToList();

        fixtureConsumers.Should().NotBeEmpty(
            "this project should contain at least one class that consumes a Docker-needing fixture for this guard to check");

        var classesMissingTheTrait = fixtureConsumers
            .Where(type => !HasIntegrationCategoryTrait(type))
            .Select(type => type.FullName)
            .ToList();

        classesMissingTheTrait.Should().BeEmpty(
            "every class constructed with a Docker-needing fixture must carry " +
            "[Trait(\"Category\", \"Integration\")] to stay excluded from ci.yml's unit step");
    }

    [Fact]
    public void The_Keycloak_API_fixture_is_a_declaration_over_the_Ostium_fixture_and_has_a_consumer()
    {
        typeof(KeycloakApiFixture).BaseType.Should().Be<KeycloakFixture>();
        typeof(IntegrationCategoryTraitGuardTests).Assembly.GetTypes()
            .Where(type => type.IsPublic)
            .Where(type => type.GetConstructors().Any(constructor => constructor.GetParameters()
                .Any(parameter => parameter.ParameterType == typeof(KeycloakApiFixture))))
            .Should().NotBeEmpty("at least one class must consume the Keycloak fixture for the guard above to bind to it");
    }

    private static bool UsesADockerNeedingFixture(Type type) =>
        type.GetConstructors()
            .Any(constructor => constructor.GetParameters()
                .Any(parameter => typeof(KeycloakFixture).IsAssignableFrom(parameter.ParameterType)
                    || parameter.ParameterType == typeof(TenancyDatabaseFixture)));

    private static bool HasIntegrationCategoryTrait(Type type) =>
        type.GetCustomAttributes<TraitAttribute>(inherit: true)
            .Any(trait => trait.Name == "Category" && trait.Value == "Integration");
}
