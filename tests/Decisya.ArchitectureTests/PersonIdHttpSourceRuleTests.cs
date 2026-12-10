using System.Text.Json;
using System.Text.Json.Serialization;
using Decisya.SharedKernel.Identity;
using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401, G2 rule R-P12 parts 2 and 3 (G1 Story 4 scenario 3), the source side of
/// <c>PersonIdHttpBoundaryTests</c> (Decisya.Api.Tests, which proves the three options instances throw). Part 2: no member of
/// type <c>PersonId</c> (or <c>PersonId?</c>) carries a <c>[JsonConverter]</c> attribute, anywhere under <c>src</c>. Part 3: endpoint
/// code (every <c>Endpoints</c> type of a module, and <c>Decisya.Api</c> outside <c>Program</c>) never builds a
/// <c>JsonSerializerOptions</c>, never reads <c>JsonSerializerOptions.Default</c> or <c>Web</c> and never calls
/// <c>JsonSerializer</c> directly; the two holders that do build options (<c>AdminJson</c>, <c>LedgerJson</c>) are
/// proven to carry the refusing converter by the Api tests. <c>ReadFromJsonAsync</c> and <c>WriteAsJsonAsync</c> with explicit
/// options therefore take them from those holders only. Every bullet has a red fixture (an in-memory assembly).
/// </summary>
[Trait("Category", "Architecture")]
public class PersonIdHttpSourceRuleTests
{
    private const string Json = "System.Text.Json.JsonSerializer";
    private const string Options = "System.Text.Json.JsonSerializerOptions";

    private static readonly MemberTarget[] Targets =
    [
        new(Options, ".ctor"),
        new(Options, "get_Default"),
        new(Options, "get_Web"),
        new(Json, "Serialize"),
        new(Json, "Deserialize"),
        new(Json, "SerializeAsync"),
        new(Json, "DeserializeAsync"),
        new(Json, "SerializeToUtf8Bytes"),
        new(Json, "SerializeToElement"),
        new(Json, "SerializeToDocument"),
        new(Json, "SerializeToNode"),
        new(Json, "DeserializeAsyncEnumerable"),
    ];

    private static readonly string[] Holders =
    [
        MemberReaderRule.Key("Decisya.Modules.Admin", "Decisya.Modules.Admin.Endpoints.AdminJson"),
        MemberReaderRule.Key("Decisya.Modules.Ledger", "Decisya.Modules.Ledger.Endpoints.LedgerJson"),
    ];

    private static bool IsEndpointCode(string assembly, string type) =>
        type.Contains(".Endpoints.", StringComparison.Ordinal)
        || (string.Equals(assembly, "Decisya.Api", StringComparison.Ordinal)
            && !type.StartsWith("Program", StringComparison.Ordinal)
            && !type.StartsWith("Decisya.Api.Messaging.", StringComparison.Ordinal)); // the bus's own serializer, not HTTP

    private static List<string> Failures(IEnumerable<AssemblyDefinition> assemblies) =>
        [.. MemberReaderRule.Evaluate(assemblies, Targets, new HashSet<string>(Holders), IsEndpointCode)];

    private static List<string> ConverterAttributeViolations(IEnumerable<AssemblyDefinition> assemblies)
    {
        var personId = typeof(PersonId).FullName!;
        var found = new List<string>();

        foreach (var type in assemblies.SelectMany(a => a.MainModule.GetTypes()))
        {
            foreach (var field in type.Fields.Where(f => IsPersonId(f.FieldType, personId) && HasJsonConverter(f.CustomAttributes)))
            {
                found.Add($"{type.FullName}.{field.Name}");
            }

            foreach (var property in type.Properties.Where(p => IsPersonId(p.PropertyType, personId) && HasJsonConverter(p.CustomAttributes)))
            {
                found.Add($"{type.FullName}.{property.Name}");
            }
        }

        return found;
    }

    private static bool IsPersonId(TypeReference type, string personId) =>
        IlScan.Flatten(type).Any(t => string.Equals(t.FullName, personId, StringComparison.Ordinal));

    private static bool HasJsonConverter(IEnumerable<CustomAttribute> attributes) =>
        attributes.Any(a => string.Equals(a.AttributeType.FullName, typeof(JsonConverterAttribute).FullName, StringComparison.Ordinal));

    [Fact]
    public void Endpoint_code_never_builds_options_reads_Default_or_Web_or_calls_JsonSerializer_outside_the_two_holders()
    {
        LogScope.Problems.Should().BeEmpty(string.Join("; ", LogScope.Problems));

        var failures = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, Failures);
        var readers = MemberReaderRule.OverPaths(
            LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, Targets, IsEndpointCode));

        failures.Should().BeEmpty(string.Join("; ", failures));
        readers.Should().Contain(Holders, "each holder still builds its options, or its entry is stale");
    }

    [Theory]
    [InlineData("new")]
    [InlineData("Default")]
    [InlineData("Web")]
    [InlineData("Serialize")]
    public void Red_endpoint_code_that_builds_options_reads_Default_or_Web_or_calls_JsonSerializer_is_reported(string shape)
    {
        System.Reflection.MethodBase member = shape switch
        {
            "new" => typeof(JsonSerializerOptions).GetConstructor(Type.EmptyTypes)!,
            "Default" => typeof(JsonSerializerOptions).GetProperty(nameof(JsonSerializerOptions.Default))!.GetMethod!,
            "Web" => typeof(JsonSerializerOptions).GetProperty(nameof(JsonSerializerOptions.Web))!.GetMethod!,
            _ => typeof(JsonSerializer).GetMethods()
                .First(m => m.Name == "Serialize" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(object)),
        };
        using var other = SyntheticAssembly.Referencing("Decisya.Modules.Ledger", "Decisya.Modules.Ledger.Endpoints.OwnOptions", member);

        Failures([other]).Should().ContainSingle().Which.Should().Contain("OwnOptions");
    }

    [Fact]
    public void No_member_of_type_PersonId_carries_a_JsonConverter_attribute_and_PersonIdJsonConverter_is_not_public()
    {
        var violations = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, ConverterAttributeViolations);

        violations.Should().BeEmpty(string.Join("; ", violations));
        typeof(PersonId).Assembly.GetType("Decisya.SharedKernel.Identity.PersonIdJsonConverter")!.IsPublic.Should().BeFalse();
    }

    [Fact]
    public void Red_a_PersonId_field_with_a_JsonConverter_attribute_is_reported()
    {
        using var assembly = SyntheticAssembly.Referencing("Decisya.Modules.Ledger", "Decisya.Modules.Ledger.Endpoints.Dto");
        var module = assembly.MainModule;
        var field = new FieldDefinition("Person", Mono.Cecil.FieldAttributes.Public, module.ImportReference(typeof(PersonId)));
        var attribute = new CustomAttribute(module.ImportReference(typeof(JsonConverterAttribute).GetConstructor([typeof(Type)])!));
        attribute.ConstructorArguments.Add(
            new CustomAttributeArgument(module.ImportReference(typeof(Type)), module.ImportReference(typeof(PersonIdRefusingJsonConverter))));
        field.CustomAttributes.Add(attribute);
        module.GetType("Decisya.Modules.Ledger.Endpoints.Dto").Fields.Add(field);

        ConverterAttributeViolations([assembly]).Should().ContainSingle().Which.Should().Contain("Dto.Person");
    }
}
