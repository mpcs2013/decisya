using System.Reflection;
using Decisya.TestInfrastructure;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>
/// Testcontainers skill, "Traits and CI": every class of this project that takes the Postgres fixture needs Docker and must
/// carry <c>[Trait("Category", "Integration")]</c>, so the unit step and the pre-push hook exclude it, and CI's integration
/// loop (which fails on "zero tests ran") has tests to run here.
/// </summary>
[Trait("Category", "Unit")]
public class IntegrationCategoryTraitGuardTests
{
    [Fact]
    public void Every_class_that_takes_the_Postgres_fixture_carries_the_Integration_category_trait()
    {
        var consumers = typeof(IntegrationCategoryTraitGuardTests).Assembly.GetTypes()
            .Where(type => type.IsPublic)
            .Where(type => type.GetConstructors().Any(constructor => constructor.GetParameters().Any(parameter => parameter.ParameterType == typeof(PostgresFixture))))
            .ToList();

        consumers.Should().NotBeEmpty("the guard needs at least one container test to bind to");
        consumers
            .Where(type => !type.GetCustomAttributes<TraitAttribute>(inherit: true).Any(trait => trait.Name == "Category" && trait.Value == "Integration"))
            .Select(type => type.FullName)
            .Should().BeEmpty("every container test class must carry [Trait(\"Category\", \"Integration\")]");
    }
}
