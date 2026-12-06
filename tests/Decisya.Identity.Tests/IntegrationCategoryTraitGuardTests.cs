using System.Reflection;
using Ostium.Keycloak.Testing;

namespace Decisya.Identity.Tests;

/// <summary>
/// G2: every test class that uses <see cref="KeycloakRealmFixture"/> (via assembly-fixture
/// constructor injection) needs Docker and must carry <c>[Trait("Category", "Integration")]</c>,
/// so ci.yml's unit step (<c>--filter-not-trait "Category=Integration"</c>) excludes it.
/// #374 (T374-15): the fixture type is now Decisya's declaration over Ostium's
/// <see cref="KeycloakFixture"/>; the guard matches both the declaration and the package's base
/// type, so a class that takes either needs the trait.
/// Mirrors <c>Decisya.AppHost.Tests/AppHostCategoryTraitGuardTests</c>.
/// </summary>
[Trait("Category", "Unit")]
public class IntegrationCategoryTraitGuardTests
{
    [Fact]
    public void Every_class_that_takes_the_Keycloak_realm_fixture_carries_the_Integration_category_trait()
    {
        var assembly = typeof(IntegrationCategoryTraitGuardTests).Assembly;

        var fixtureConsumers = assembly.GetTypes()
            .Where(type => type.IsPublic && type != typeof(IntegrationCategoryTraitGuardTests))
            .Where(UsesKeycloakRealmFixture)
            .ToList();

        // A guard that silently passes because it found nothing to guard is not a guard.
        fixtureConsumers.Should().NotBeEmpty(
            "this project should contain at least one class that consumes KeycloakRealmFixture " +
            "(e.g. RealmConfigurationTests) for this reflection guard to check");

        var classesMissingTheTrait = fixtureConsumers
            .Where(type => !HasIntegrationCategoryTrait(type))
            .Select(type => type.FullName)
            .ToList();

        classesMissingTheTrait.Should().BeEmpty(
            "every class constructed with KeycloakRealmFixture needs Docker, so it must carry " +
            "[Trait(\"Category\", \"Integration\")] to stay excluded from ci.yml's unit step");
    }

    [Fact]
    public void The_Keycloak_realm_fixture_is_a_declaration_over_the_Ostium_fixture()
    {
        // The guard above matches the declaration by type; this keeps that type the Ostium one.
        typeof(KeycloakRealmFixture).BaseType.Should().Be<KeycloakFixture>();
    }

    private static bool UsesKeycloakRealmFixture(Type type) =>
        type.GetConstructors()
            .Any(constructor => constructor.GetParameters()
                .Any(parameter => typeof(KeycloakFixture).IsAssignableFrom(parameter.ParameterType)));

    private static bool HasIntegrationCategoryTrait(Type type) =>
        type.GetCustomAttributes<TraitAttribute>(inherit: true)
            .Any(trait => trait.Name == "Category" && trait.Value == "Integration");
}
