using Decisya.SharedKernel.Identity;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401, G2 rule R-P01 and G1 Story 1 scenario 3 (last bullet): <c>PersonId.New()</c> is referenced only by
/// types in <c>Decisya.Modules.IdentityOps</c>, over every <c>src</c> assembly (<see cref="LogScope"/>), with a red
/// fixture (a type in another assembly that mints) and a green one (the same reference from the module's assembly).
/// </summary>
[Trait("Category", "Architecture")]
public class PersonIdMintRuleTests
{
    private const string ModuleAssembly = "Decisya.Modules.IdentityOps";

    private static readonly MemberTarget[] Mint = [new("Decisya.SharedKernel.Identity.PersonId", "New")];

    private static readonly System.Reflection.MethodBase NewMethod = typeof(PersonId).GetMethod(nameof(PersonId.New))!;

    private static List<string> OutsideTheModule(IEnumerable<Mono.Cecil.AssemblyDefinition> assemblies) =>
        [.. MemberReaderRule.Evaluate(assemblies, Mint, new HashSet<string>())
            .Where(failure => !failure.StartsWith(ModuleAssembly + ":", StringComparison.Ordinal))];

    [Fact]
    public void PersonId_New_is_referenced_only_by_types_in_Decisya_Modules_IdentityOps()
    {
        LogScope.Problems.Should().BeEmpty(string.Join("; ", LogScope.Problems));

        var failures = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, OutsideTheModule);

        failures.Should().BeEmpty(string.Join("; ", failures));
    }

    [Fact]
    public void The_mint_rule_is_not_vacuous_the_resolver_does_mint()
    {
        var readers = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, Mint));

        readers.Should().Contain(MemberReaderRule.Key(ModuleAssembly, "Decisya.Modules.IdentityOps.Application.PersonResolver"));
    }

    [Fact]
    public void Red_a_type_outside_the_module_that_mints_a_person_id_is_reported()
    {
        using var other = SyntheticAssembly.Referencing("Decisya.Modules.Ledger", "Decisya.Modules.Ledger.Application.MintsAPerson", NewMethod);

        var failures = OutsideTheModule([other]);

        failures.Should().ContainSingle().Which.Should().Contain("MintsAPerson").And.Contain("PersonId.New");
    }

    [Fact]
    public void Green_the_same_reference_from_a_module_type_passes()
    {
        using var module = SyntheticAssembly.Referencing(ModuleAssembly, "Decisya.Modules.IdentityOps.Application.Mints", NewMethod);

        OutsideTheModule([module]).Should().BeEmpty();
    }
}
