using System.Reflection;
using Ostium.Keycloak.Testing;

namespace Decisya.Bff.Tests;

/// <summary>
/// Every test class that takes <see cref="KeycloakBffFixture"/> or <see cref="RedisFixture"/>
/// via assembly-fixture constructor injection needs Docker and must carry
/// <c>[Trait("Category", "Integration")]</c>, so ci.yml's unit step
/// (<c>--filter-not-trait "Category=Integration"</c>) excludes it. Mirrors
/// <c>Decisya.Identity.Tests/IntegrationCategoryTraitGuardTests</c>. #374 (T374-15):
/// <see cref="KeycloakBffFixture"/> is now Decisya's declaration over Ostium's
/// <see cref="KeycloakFixture"/>; the guard matches the declaration, the package's base type and the
/// Redis fixture.
/// </summary>
[Trait("Category", "Unit")]
public class IntegrationCategoryTraitGuardTests
{
    [Fact]
    public void Every_class_that_takes_a_container_fixture_carries_the_Integration_category_trait()
    {
        var assembly = typeof(IntegrationCategoryTraitGuardTests).Assembly;

        var fixtureConsumers = assembly.GetTypes()
            .Where(type => type.IsPublic && type != typeof(IntegrationCategoryTraitGuardTests))
            .Where(UsesAContainerFixture)
            .ToList();

        fixtureConsumers.Should().NotBeEmpty(
            "this project should contain at least one class that consumes a container fixture " +
            "for this reflection guard to check");

        var classesMissingTheTrait = fixtureConsumers
            .Where(type => !HasIntegrationCategoryTrait(type))
            .Select(type => type.FullName)
            .ToList();

        classesMissingTheTrait.Should().BeEmpty(
            "every class constructed with a container fixture needs Docker, so it must carry " +
            "[Trait(\"Category\", \"Integration\")] to stay excluded from ci.yml's unit step");
    }

    [Fact]
    public void The_Keycloak_BFF_fixture_is_a_declaration_over_the_Ostium_fixture_and_has_a_consumer()
    {
        typeof(KeycloakBffFixture).BaseType.Should().Be<KeycloakFixture>();
        typeof(IntegrationCategoryTraitGuardTests).Assembly.GetTypes()
            .Where(type => type.IsPublic)
            .Where(type => type.GetConstructors().Any(constructor => constructor.GetParameters()
                .Any(parameter => parameter.ParameterType == typeof(KeycloakBffFixture))))
            .Should().NotBeEmpty("at least one class must consume the Keycloak fixture for the guard above to bind to it");
    }

    private static bool UsesAContainerFixture(Type type) =>
        type.GetConstructors().Any(constructor => constructor.GetParameters().Any(parameter =>
            typeof(KeycloakFixture).IsAssignableFrom(parameter.ParameterType) || parameter.ParameterType == typeof(RedisFixture)));

    private static bool HasIntegrationCategoryTrait(Type type) =>
        type.GetCustomAttributes<TraitAttribute>(inherit: true)
            .Any(trait => trait.Name == "Category" && trait.Value == "Integration");
}
