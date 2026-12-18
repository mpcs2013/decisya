using Decisya.SharedKernel.Identity;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401, G2 rule R-P24 (G1 Story 4 scenario 4), extended by #402: <c>PersonId.Value</c> and
/// <c>PersonId.ToCanonicalString()</c> are referenced only by <c>PersonId</c>, <c>PersonIdJsonConverter</c>,
/// <c>PersonIdValueConverter</c>, <c>EnvelopeTenantStamp</c> and <c>UserIdHasher</c>. Red: a DTO member set from each;
/// green: the same reference from a pinned reader.
/// </summary>
[Trait("Category", "Architecture")]
public class PersonIdValueReaderRuleTests
{
    private const string PersonIdType = "Decisya.SharedKernel.Identity.PersonId";

    private static readonly MemberTarget[] Targets = [new(PersonIdType, "get_Value"), new(PersonIdType, "ToCanonicalString")];

    private static readonly string[] Pinned =
    [
        MemberReaderRule.Key("Decisya.SharedKernel", PersonIdType),
        MemberReaderRule.Key("Decisya.SharedKernel", "Decisya.SharedKernel.Identity.PersonIdJsonConverter"),
        MemberReaderRule.Key("Decisya.Infrastructure.Persistence", "Decisya.Infrastructure.Persistence.PersonIdValueConverter"),

        // #402 (G2 R-P24, I-1b step): the envelope stamp writes the canonical id into the header, and the log hash reads it as its input.
        MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Messaging.EnvelopeTenantStamp"),
        MemberReaderRule.Key("Decisya.ServiceDefaults", "Decisya.ServiceDefaults.Logging.UserIdHasher"),
    ];

    private static List<string> Failures(IEnumerable<Mono.Cecil.AssemblyDefinition> assemblies) =>
        [.. MemberReaderRule.Evaluate(assemblies, Targets, new HashSet<string>(Pinned))];

    [Fact]
    public void PersonId_Value_and_ToCanonicalString_are_referenced_only_by_the_five_pinned_types()
    {
        LogScope.Problems.Should().BeEmpty(string.Join("; ", LogScope.Problems));

        var failures = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, Failures);
        var readers = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, Targets));

        failures.Should().BeEmpty(string.Join("; ", failures));
        readers.Should().Contain(Pinned.Skip(1), "each pinned reader still reads, or its entry is stale");
    }

    [Theory]
    [InlineData(nameof(PersonId.ToCanonicalString))]
    [InlineData("Value")]
    public void Red_a_DTO_member_set_from_a_pinned_reader_is_reported(string member)
    {
        System.Reflection.MethodBase target = member == "Value"
            ? typeof(PersonId).GetProperty(nameof(PersonId.Value))!.GetMethod!
            : typeof(PersonId).GetMethod(nameof(PersonId.ToCanonicalString))!;
        using var dto = SyntheticAssembly.Referencing("Decisya.Modules.Ledger", "Decisya.Modules.Ledger.Endpoints.AccountDto", target);

        Failures([dto]).Should().ContainSingle().Which.Should().Contain("AccountDto");
    }

    [Fact]
    public void Green_the_same_reference_from_the_value_converter_passes()
    {
        using var converter = SyntheticAssembly.Referencing(
            "Decisya.Infrastructure.Persistence",
            "Decisya.Infrastructure.Persistence.PersonIdValueConverter",
            typeof(PersonId).GetMethod(nameof(PersonId.ToCanonicalString))!);

        Failures([converter]).Should().BeEmpty();
    }
}
