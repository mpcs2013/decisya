using Decisya.Modules.IdentityOps;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Tenancy;
using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401, G2 rule R-P08 parts (a) to (d) (G1 Story 6 scenario 5), read from the built assemblies with Cecil over
/// <see cref="LogScope"/>: only the Api and the Migrator reference the module; in the Api only <c>Program</c> uses the module
/// itself and only <c>Decisya.Api.Authentication</c> types use its Contracts; the module's Decisya references are exactly its
/// Contracts, SharedKernel and Persistence, with no ASP.NET Core; no module type uses <c>ICurrentCaller</c>. Part (e) (the
/// built Api provider cannot resolve the context) is <c>IdentityOpsCompositionTests</c> in Decisya.Api.Tests. Each part has a red
/// fixture. (The <c>ICurrentTenant</c> half of part (d) is not asserted here: the context's constructor parameter makes any
/// signature scan report the resolver as a user, so the existing tenant-scope rules and the module's own tests carry it.)
/// </summary>
[Trait("Category", "Architecture")]
public class IdentityOpsBoundaryTests
{
    private const string Module = "Decisya.Modules.IdentityOps";
    private const string Contracts = "Decisya.Modules.IdentityOps.Contracts";
    private const string AuthenticationNamespace = "Decisya.Api.Authentication";

    private static readonly string[] ModuleDecisyaReferences =
        [Contracts, "Decisya.Infrastructure.Persistence", "Decisya.SharedKernel"];

    private static IEnumerable<TypeReference> TypesUsedBy(TypeDefinition type)
    {
        if (type.BaseType is not null)
        {
            yield return type.BaseType;
        }

        foreach (var implemented in type.Interfaces)
        {
            yield return implemented.InterfaceType;
        }

        foreach (var field in type.Fields)
        {
            yield return field.FieldType;
        }

        foreach (var method in type.Methods)
        {
            yield return method.ReturnType;
            foreach (var parameter in method.Parameters)
            {
                yield return parameter.ParameterType;
            }

            if (!method.HasBody)
            {
                continue;
            }

            foreach (var variable in method.Body.Variables)
            {
                yield return variable.VariableType;
            }

            foreach (var instruction in method.Body.Instructions)
            {
                if (IlScan.TryMemberOperand(instruction.Operand, out var declaring, out _))
                {
                    yield return declaring;
                }

                if (instruction.Operand is MethodReference called)
                {
                    yield return called.ReturnType;
                    foreach (var parameter in called.Parameters)
                    {
                        yield return parameter.ParameterType;
                    }
                }

                if (instruction.Operand is TypeReference typeOperand)
                {
                    yield return typeOperand;
                }
            }
        }
    }

    private static TypeDefinition Outermost(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    /// <summary>Assembly names (and full type names) a type, its nested types and their closures use.</summary>
    private static List<(string Assembly, string Type)> UsedBy(TypeDefinition outermost) =>
        [.. outermost.GetNestedTypesAndSelf()
            .SelectMany(TypesUsedBy)
            .SelectMany(IlScan.Flatten)
            .Select(reference => (Assembly: IlScan.AssemblyNameOf(reference) ?? string.Empty, Type: reference.FullName))];

    /// <summary>The Api's violations: the module used outside <c>Program</c>, or its Contracts used outside Authentication.</summary>
    private static List<string> ApiViolations(IEnumerable<AssemblyDefinition> assemblies) =>
        [.. assemblies
            .SelectMany(assembly => assembly.MainModule.Types)
            .SelectMany(outer => UsedBy(outer)
                .Select(used => (outer, used.Assembly))
                .Where(pair =>
                    (pair.Assembly == Module && pair.outer.Name != "Program")
                    || (pair.Assembly == Contracts && pair.outer.Namespace != AuthenticationNamespace))
                .Select(pair => $"{pair.outer.FullName} uses {pair.Assembly}"))
            .Distinct(StringComparer.Ordinal)];

    private static List<string> ModuleCallerViolations(IEnumerable<AssemblyDefinition> assemblies) =>
        [.. assemblies
            .SelectMany(assembly => assembly.MainModule.Types)
            .SelectMany(outer => UsedBy(outer)
                .Where(used => used.Type == typeof(ICurrentCaller).FullName)
                .Select(_ => $"{outer.FullName} uses ICurrentCaller"))
            .Distinct(StringComparer.Ordinal)];

    private static AssemblyDefinition Read(string name) =>
        AssemblyDefinition.ReadAssembly(LogScope.AssemblyPaths.Single(path => string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.Ordinal)));

    [Fact]
    public void Only_the_Api_and_the_Migrator_reference_the_IdentityOps_module()
    {
        LogScope.Problems.Should().BeEmpty(string.Join("; ", LogScope.Problems));

        var referencing = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths,
            assemblies => assemblies
                .Where(assembly => assembly.MainModule.AssemblyReferences.Any(r => string.Equals(r.Name, Module, StringComparison.Ordinal)))
                .Select(assembly => assembly.Name.Name)
                .Order(StringComparer.Ordinal)
                .ToList());

        referencing.Should().Equal("Decisya.Api", "Decisya.Infrastructure.Migrator");
    }

    [Fact]
    public void In_the_Api_only_Program_uses_the_module_and_only_Authentication_types_use_its_Contracts()
    {
        using var api = Read("Decisya.Api");

        var violations = ApiViolations([api]);

        violations.Should().BeEmpty(string.Join("; ", violations));
        UsedBy(api.MainModule.Types.Single(t => t.Name == "Program")).Should().Contain(used => used.Assembly == Module, "Program registers the module");
    }

    [Theory]
    [InlineData("contracts")]
    [InlineData("module")]
    public void Red_the_Api_using_the_Contracts_outside_Authentication_or_the_module_outside_Program_is_reported(string which)
    {
        System.Reflection.MethodBase member = which == "contracts"
            ? typeof(IdentityOpsScopes).GetProperty(nameof(IdentityOpsScopes.Platform))!.GetMethod!
            : typeof(IdentityOpsModule).GetMethod(nameof(IdentityOpsModule.AddIdentityOpsModule))!;
        using var other = SyntheticAssembly.Referencing("Decisya.Api", "Decisya.Api.Endpoints.Sneaky", member);

        ApiViolations([other]).Should().ContainSingle().Which.Should().Contain("Sneaky");
    }

    [Fact]
    public void The_module_references_exactly_its_Contracts_SharedKernel_and_Persistence_and_no_ASP_NET_Core()
    {
        using var module = Read(Module);
        using var contracts = Read(Contracts);

        var references = module.MainModule.AssemblyReferences.Select(r => r.Name).ToList();

        references.Where(name => name.StartsWith("Decisya.", StringComparison.Ordinal)).Should().BeEquivalentTo(ModuleDecisyaReferences);
        references.Should().NotContain(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        contracts.MainModule.AssemblyReferences.Select(r => r.Name)
            .Where(name => name.StartsWith("Decisya.", StringComparison.Ordinal))
            .Should().BeEquivalentTo(["Decisya.SharedKernel"]);
    }

    [Fact]
    public void No_module_type_uses_ICurrentCaller_and_a_red_fixture_that_does_is_reported()
    {
        using var module = Read(Module);
        using var red = SyntheticAssembly.Referencing(
            Module, "Decisya.Modules.IdentityOps.Application.ReadsCaller", typeof(ICurrentCaller).GetProperty(nameof(ICurrentCaller.PersonId))!.GetMethod!);

        ModuleCallerViolations([module]).Should().BeEmpty();
        ModuleCallerViolations([red]).Should().ContainSingle().Which.Should().Contain("ReadsCaller");
    }

    // ---- #402 (N-3): R-P08 (d) asserted in full, as a signature scan (the #401 watch item) ----

    private const string TenantInterface = "Decisya.SharedKernel.Tenancy.ICurrentTenant";

    private static readonly string[] AllowedTenantImplementers = ["ResolverScope", "DesignTimeCurrentTenant"];

    /// <summary>
    /// (1) only <c>ResolverScope</c> and the design-time stand-in implement <c>ICurrentTenant</c>; (2) the only constructor with an
    /// <c>ICurrentTenant</c> parameter is <c>IdentityOpsDbContext</c>'s; (3) no field or property of any type is of that type.
    /// </summary>
    private static List<string> TenantViolations(IEnumerable<TypeDefinition> types) =>
    [
        .. types.SelectMany(type => type.GetNestedTypesAndSelf()).SelectMany(type =>
        {
            var found = new List<string>();
            if (type.Interfaces.Any(i => i.InterfaceType.FullName == TenantInterface) && !AllowedTenantImplementers.Contains(type.Name))
            {
                found.Add($"{type.FullName} implements ICurrentTenant");
            }

            if (type.Name != "IdentityOpsDbContext"
                && type.Methods.Any(m => m.IsConstructor && m.Parameters.Any(p => p.ParameterType.FullName == TenantInterface)))
            {
                found.Add($"{type.FullName} takes ICurrentTenant in a constructor");
            }

            if (type.Fields.Any(f => f.FieldType.FullName == TenantInterface) || type.Properties.Any(p => p.PropertyType.FullName == TenantInterface))
            {
                found.Add($"{type.FullName} holds an ICurrentTenant member");
            }

            return found;
        }).Distinct(StringComparer.Ordinal),
    ];

    [Fact]
    public void No_IdentityOps_type_takes_holds_or_implements_the_ambient_ICurrentTenant_outside_the_two_pinned_places()
    {
        using var module = Read(Module);

        TenantViolations(module.MainModule.Types).Should().BeEmpty();
        module.MainModule.GetTypes().Should().Contain(t => t.Name == "IdentityOpsDbContext" && t.Methods.Any(m => m.IsConstructor
            && m.Parameters.Any(p => p.ParameterType.FullName == TenantInterface)), "the one allowed constructor exists, so the scan is not vacuous");
        module.MainModule.GetTypes().Should().Contain(t => t.Name == "ResolverScope");
    }

    [Theory]
    [InlineData(typeof(TenantCtorFixture), "takes ICurrentTenant in a constructor")]
    [InlineData(typeof(TenantFieldFixture), "holds an ICurrentTenant member")]
    [InlineData(typeof(TenantImplementerFixture), "implements ICurrentTenant")]
    public void Red_a_type_that_takes_holds_or_implements_ICurrentTenant_is_reported(Type fixture, string expected)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(fixture.Assembly.Location);
        var definition = assembly.MainModule.GetType(fixture.FullName!);

        TenantViolations([definition]).Should().Contain(v => v.Contains(fixture.Name, StringComparison.Ordinal) && v.EndsWith(expected, StringComparison.Ordinal));
    }
}

internal sealed class TenantCtorFixture(ICurrentTenant tenant)
{
    public bool Has => tenant is not null;
}

internal sealed class TenantFieldFixture
{
    public ICurrentTenant? Tenant { get; set; }

#pragma warning disable CS0649
    private ICurrentTenant? _tenant;
#pragma warning restore CS0649

    public bool Has => _tenant is not null;
}

internal sealed class TenantImplementerFixture : ICurrentTenant
{
    public TenantResolution Resolution => TenantResolution.NoTenant;
}

internal static class TypeDefinitionExtensions
{
    /// <summary>The type and every nested type, recursively (closures and state machines included).</summary>
    public static IEnumerable<TypeDefinition> GetNestedTypesAndSelf(this TypeDefinition type)
    {
        yield return type;

        foreach (var nested in type.NestedTypes.SelectMany(GetNestedTypesAndSelf))
        {
            yield return nested;
        }
    }
}
