using System.Reflection;
using NetArchTest.Rules;

namespace Decisya.Modules.IdentityOps.Tests;

[Trait("Category", "Architecture")]
public class IdentityOpsModuleBoundaryTests
{
    private static readonly Assembly ModuleAssembly = typeof(IdentityOpsModule).Assembly;

    [Fact]
    public void The_IdentityOps_module_references_no_other_modules_implementation()
    {
        var otherModules = ModuleAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(n => n.StartsWith("Decisya.Modules.", StringComparison.Ordinal))
            .Where(n => !n.EndsWith(".Contracts", StringComparison.Ordinal))
            .Where(n => n != ModuleAssembly.GetName().Name);

        otherModules.Should().BeEmpty();
    }

    [Fact]
    public void The_IdentityOps_module_never_reads_the_system_clock_directly()
    {
        var result = Types.InAssembly(ModuleAssembly)
            .Should()
            .NotHaveDependencyOn("NodaTime.SystemClock")
            .GetResult();

        result.IsSuccessful.Should().BeTrue();
    }
}
