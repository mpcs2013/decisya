using Decisya.Modules.Audit.Contracts;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #402, G2 rule R-P07 (ADR-0013: the writer reads the actor itself; G1 Story 3): <c>AuditEntry</c> has no member of type
/// <c>PersonId</c> and none named <c>Actor*</c>; <c>IAuditWriter.AppendAsync</c> has no such parameter; <c>AuditWriter</c> reads
/// <c>ICurrentCaller.get_PersonId</c> and nothing in Audit.Contracts offers a caller a way to name the actor. Red fixture: a
/// synthetic Audit type that is not the writer is not credited as a reader.
/// </summary>
[Trait("Category", "Architecture")]
public class AuditActorRuleTests
{
    private static readonly MemberTarget[] CallerPerson = [new("Decisya.SharedKernel.Tenancy.ICurrentCaller", "get_PersonId")];

    [Fact]
    public void AuditEntry_has_no_PersonId_member_and_no_Actor_member()
    {
        var members = typeof(AuditEntry).GetMembers(
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly);

        members.Select(m => m.Name).Should().NotContain(n => n.Contains("Actor", StringComparison.OrdinalIgnoreCase));
        typeof(AuditEntry).GetProperties().Select(p => p.PropertyType).Should().NotContain([typeof(PersonId), typeof(PersonId?)]);
        typeof(AuditEntry).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType)
            .Should().NotContain(t => t == typeof(PersonId) || t == typeof(PersonId?));
    }

    [Fact]
    public void IAuditWriter_AppendAsync_takes_no_person_and_no_actor_parameter()
    {
        var parameters = typeof(IAuditWriter).GetMethods().SelectMany(m => m.GetParameters()).ToList();

        parameters.Should().NotBeEmpty();
        parameters.Select(p => p.ParameterType).Should().NotContain(t => t == typeof(PersonId) || t == typeof(PersonId?));
        parameters.Select(p => p.Name!).Should().NotContain(n => n.Contains("actor", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AuditWriter_reads_ICurrentCaller_PersonId_itself_and_no_other_Audit_type_does()
    {
        var writer = MemberReaderRule.Key("Decisya.Modules.Audit", "Decisya.Modules.Audit.Application.AuditWriter");

        var readers = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths.Where(p => Path.GetFileName(p).StartsWith("Decisya.Modules.Audit", StringComparison.Ordinal)),
            assemblies => MemberReaderRule.ReadersOf(assemblies, CallerPerson));

        readers.Should().Equal([writer]);
    }

    [Fact]
    public void Red_another_Audit_type_that_reads_the_caller_person_is_not_the_writer()
    {
        var getter = typeof(ICurrentCaller).GetProperty(nameof(ICurrentCaller.PersonId))!.GetMethod!;
        using var red = SyntheticAssembly.Referencing("Decisya.Modules.Audit", "Decisya.Modules.Audit.Application.ForgesAnActor", getter);

        MemberReaderRule.ReadersOf([red], CallerPerson).Should().ContainSingle().Which.Should().EndWith("ForgesAnActor");
    }
}
