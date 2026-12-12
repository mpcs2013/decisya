using Decisya.ServiceDefaults.Logging;
using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #402, G2 rule R-P14 (static part; G3 F402-04). (a) No type in a <c>Decisya.*</c> assembly of <see cref="LogScope"/>
/// except <c>Decisya.Bff</c> and <c>Decisya.ServiceDefaults</c> references <c>ILogEnrichmentContext.Begin(String,String)</c>:
/// every other caller uses <c>BeginForPerson</c>, so an identity id can never become the Api's <c>user_id</c>.
/// <c>CallerIdentity.get_UserId</c> is read only by <c>CallerIdentity</c>, <c>CallerContextMiddleware</c> and the whoami endpoint.
/// (b) The three domain labels used under the one hash key are pairwise distinct and none is a prefix of another.
/// Each has a red fixture.
/// </summary>
[Trait("Category", "Architecture")]
public class PersonIdLogInputRuleTests
{
    private const string EnrichmentType = "Decisya.ServiceDefaults.Logging.ILogEnrichmentContext";
    private const string CallerIdentityType = "Decisya.Api.Authentication.CallerIdentity";

    private static readonly MemberTarget[] BeginTargets = [new(EnrichmentType, "Begin")];

    private static readonly MemberTarget[] IdentityIdTargets = [new(CallerIdentityType, "get_UserId")];

    private static readonly HashSet<string> IdentityIdReaders =
    [
        MemberReaderRule.Key("Decisya.Api", CallerIdentityType),
        MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Authentication.CallerContextMiddleware"),
        MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Authentication.WhoAmIEndpointRouteBuilderExtensions"),
    ];

    private static bool OutsideBffAndServiceDefaults(string assembly, string type) =>
        assembly is not ("Decisya.Bff" or "Decisya.ServiceDefaults");

    [Fact]
    public void Begin_with_two_strings_is_referenced_only_by_the_Bff_and_ServiceDefaults()
    {
        LogScope.Problems.Should().BeEmpty(string.Join("; ", LogScope.Problems));

        var failures = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths,
            assemblies => MemberReaderRule.Evaluate(assemblies, BeginTargets, new HashSet<string>(), OutsideBffAndServiceDefaults));
        var readers = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, BeginTargets));

        failures.Should().BeEmpty(string.Join("; ", failures));
        readers.Should().Contain(r => r.StartsWith("Decisya.Bff:", StringComparison.Ordinal), "the rule is not vacuous: the BFF still calls Begin");
    }

    [Fact]
    public void Red_a_type_in_the_Api_that_calls_Begin_is_reported()
    {
        var begin = typeof(ILogEnrichmentContext).GetMethod(nameof(ILogEnrichmentContext.Begin))!;
        using var red = SyntheticAssembly.Referencing("Decisya.Api", "Decisya.Api.Authentication.BeginsWithAnIdentityId", begin);

        MemberReaderRule.Evaluate([red], BeginTargets, new HashSet<string>(), OutsideBffAndServiceDefaults)
            .Should().ContainSingle().Which.Should().Contain("BeginsWithAnIdentityId");
    }

    [Fact]
    public void Green_the_BFF_may_call_Begin()
    {
        var begin = typeof(ILogEnrichmentContext).GetMethod(nameof(ILogEnrichmentContext.Begin))!;
        using var green = SyntheticAssembly.Referencing("Decisya.Bff", "Decisya.Bff.Authentication.Begins", begin);

        MemberReaderRule.Evaluate([green], BeginTargets, new HashSet<string>(), OutsideBffAndServiceDefaults).Should().BeEmpty();
    }

    [Fact]
    public void CallerIdentity_UserId_is_read_only_by_CallerIdentity_CallerContextMiddleware_and_the_whoami_endpoint()
    {
        var failures = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths, assemblies => MemberReaderRule.Evaluate(assemblies, IdentityIdTargets, IdentityIdReaders));
        var readers = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, IdentityIdTargets));

        failures.Should().BeEmpty(string.Join("; ", failures));
        readers.Should().Contain(MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Authentication.CallerContextMiddleware"))
            .And.Contain(MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Authentication.WhoAmIEndpointRouteBuilderExtensions"), "a stale entry fails");
    }

    [Fact]
    public void Red_a_new_reader_of_CallerIdentity_UserId_is_reported()
    {
        var getter = Type.GetType(CallerIdentityType + ", Decisya.Api")!.GetProperty("UserId")!.GetMethod!;
        using var red = SyntheticAssembly.Referencing("Decisya.Modules.Ledger", "Decisya.Modules.Ledger.Application.ReadsSub", getter);

        MemberReaderRule.Evaluate([red], IdentityIdTargets, IdentityIdReaders)
            .Should().ContainSingle().Which.Should().Contain("ReadsSub");
    }

    // ---- (b) the three labels ----

    private static string[] LabelsOf(IReadOnlyList<AssemblyDefinition> assemblies)
    {
        string Constant(string assembly, string type, string field)
        {
            var definition = assemblies.Single(a => a.Name.Name == assembly).MainModule.GetType(type);
            return (string)definition.Fields.Single(f => f.Name == field).Constant;
        }

        return
        [
            Constant("Decisya.ServiceDefaults", "Decisya.ServiceDefaults.Logging.UserIdHasher", "DomainLabel"),
            Constant("Decisya.ServiceDefaults", "Decisya.ServiceDefaults.Logging.UserIdHasher", "PersonDomainLabel"),
            Constant("Decisya.Bff", "Decisya.Bff.RateLimiting.SessionPartitionHasher", "DomainLabel"),
        ];
    }

    private static List<string> LabelProblems(string[] labels)
    {
        var problems = new List<string>();
        for (var i = 0; i < labels.Length; i++)
        {
            for (var j = 0; j < labels.Length; j++)
            {
                if (i != j && labels[j].StartsWith(labels[i], StringComparison.Ordinal))
                {
                    problems.Add($"label {i} is equal to or a prefix of label {j}");
                }
            }
        }

        return problems;
    }

    [Fact]
    public void The_three_hash_labels_are_the_pinned_texts_pairwise_distinct_and_none_is_a_prefix_of_another()
    {
        var labels = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths.Where(p => Path.GetFileName(p) is "Decisya.ServiceDefaults.dll" or "Decisya.Bff.dll"), LabelsOf);

        labels.Should().Equal("decisya.user_id.v1\0", "decisya.person_id.v1\0", "decisya.bff.ratelimit.session.v1\0");
        LabelProblems(labels).Should().BeEmpty();
    }

    [Theory]
    [InlineData("a\0", "a\0", "b\0")]
    [InlineData("a\0", "a\0b", "c\0")]
    public void Red_a_duplicate_or_a_prefix_label_is_reported(string first, string second, string third)
    {
        LabelProblems([first, second, third]).Should().NotBeEmpty();
    }
}
