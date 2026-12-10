using Decisya.Modules.IdentityOps.Contracts;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401, G2 rules R-P02 and R-P11 (platform-scope readers). <c>IPersonResolver.ResolveOrProvisionAsync</c> and
/// <c>IdentitySubject.TryCreate</c> are referenced only by <c>CallerContextMiddleware</c>; <c>IdentitySubject.Value</c> only by
/// <c>IdentitySubject</c> and types in <c>Decisya.Modules.IdentityOps</c>; <c>IdentityOpsScopes.Platform</c> only by
/// <c>CallerContextMiddleware</c>, <c>ReservedScopes</c> and <c>IdentityOpsScopes</c>. Each has a red fixture. The
/// minting of <c>TenantResolution.For(Platform)</c> by exactly two types stays pinned by
/// <c>ApiBoundaryTests.Only_CallerContextMiddleware_and_EnvelopeTenantMiddleware_mint_a_tenant_resolution_in_Decisya_Api</c>.
/// </summary>
[Trait("Category", "Architecture")]
public class PersonResolverReachabilityTests
{
    private const string ContractsNamespace = "Decisya.Modules.IdentityOps.Contracts";
    private const string ModuleAssembly = "Decisya.Modules.IdentityOps";

    private static readonly string Middleware = MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Authentication.CallerContextMiddleware");
    private static readonly string Reserved = MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Authentication.ReservedScopes");
    private static readonly string ScopesType = MemberReaderRule.Key(ContractsNamespace, ContractsNamespace + ".IdentityOpsScopes");
    private static readonly string SubjectType = MemberReaderRule.Key(ContractsNamespace, ContractsNamespace + ".IdentitySubject");

    private static readonly MemberTarget[] Resolve =
    [
        new(ContractsNamespace + ".IPersonResolver", "ResolveOrProvisionAsync"),
        new(ContractsNamespace + ".IdentitySubject", "TryCreate"),
    ];

    private static readonly MemberTarget[] SubjectValue = [new(ContractsNamespace + ".IdentitySubject", "get_Value")];

    private static readonly MemberTarget[] Platform = [new(ContractsNamespace + ".IdentityOpsScopes", "get_Platform")];

    private static readonly System.Reflection.MethodBase ResolveMethod = typeof(IPersonResolver).GetMethod(nameof(IPersonResolver.ResolveOrProvisionAsync))!;
    private static readonly System.Reflection.MethodBase TryCreateMethod = typeof(IdentitySubject).GetMethod(nameof(IdentitySubject.TryCreate))!;
    private static readonly System.Reflection.MethodBase ValueGetter = typeof(IdentitySubject).GetProperty(nameof(IdentitySubject.Value))!.GetMethod!;
    private static readonly System.Reflection.MethodBase PlatformGetter = typeof(IdentityOpsScopes).GetProperty(nameof(IdentityOpsScopes.Platform))!.GetMethod!;

    private static List<string> ResolveFailures(IEnumerable<Mono.Cecil.AssemblyDefinition> assemblies) =>
        [.. MemberReaderRule.Evaluate(assemblies, Resolve, new HashSet<string> { Middleware })];

    private static List<string> SubjectValueFailures(IEnumerable<Mono.Cecil.AssemblyDefinition> assemblies) =>
        [.. MemberReaderRule.Evaluate(assemblies, SubjectValue, new HashSet<string> { SubjectType })
            .Where(failure => !failure.StartsWith(ModuleAssembly + ":", StringComparison.Ordinal))];

    private static List<string> PlatformFailures(IEnumerable<Mono.Cecil.AssemblyDefinition> assemblies) =>
        [.. MemberReaderRule.Evaluate(assemblies, Platform, new HashSet<string> { Middleware, Reserved, ScopesType })];

    [Fact]
    public void ResolveOrProvisionAsync_and_IdentitySubject_TryCreate_are_referenced_only_by_CallerContextMiddleware()
    {
        LogScope.Problems.Should().BeEmpty(string.Join("; ", LogScope.Problems));

        var failures = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, ResolveFailures);
        var readers = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, Resolve));

        failures.Should().BeEmpty(string.Join("; ", failures));
        readers.Should().Contain(Middleware, "the rule is not vacuous: the middleware does call both");
    }

    [Fact]
    public void IdentitySubject_Value_is_read_only_by_IdentitySubject_and_types_in_the_IdentityOps_module()
    {
        var failures = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, SubjectValueFailures);
        var readers = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, SubjectValue));

        failures.Should().BeEmpty(string.Join("; ", failures));
        readers.Should().Contain(MemberReaderRule.Key(ModuleAssembly, "Decisya.Modules.IdentityOps.Application.PersonResolver"));
    }

    [Fact]
    public void IdentityOpsScopes_Platform_is_read_only_by_CallerContextMiddleware_ReservedScopes_and_IdentityOpsScopes()
    {
        var failures = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, PlatformFailures);
        var readers = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, Platform));

        failures.Should().BeEmpty(string.Join("; ", failures));
        readers.Should().Contain(Middleware).And.Contain(Reserved, "an entry that no longer reads is stale");
    }

    [Theory]
    [InlineData("resolve")]
    [InlineData("trycreate")]
    public void Red_a_second_caller_of_the_resolver_or_TryCreate_is_reported(string which)
    {
        using var other = SyntheticAssembly.Referencing(
            "Decisya.Api", "Decisya.Api.Endpoints.SecondCaller", which == "resolve" ? ResolveMethod : TryCreateMethod);

        ResolveFailures([other]).Should().ContainSingle().Which.Should().Contain("SecondCaller");
    }

    [Fact]
    public void Red_a_type_outside_the_module_that_reads_the_subject_value_is_reported_and_one_inside_the_module_passes()
    {
        using var outside = SyntheticAssembly.Referencing("Decisya.Api", "Decisya.Api.Authentication.ReadsSubject", ValueGetter);
        using var inside = SyntheticAssembly.Referencing(ModuleAssembly, "Decisya.Modules.IdentityOps.Application.ReadsSubject", ValueGetter);

        SubjectValueFailures([outside]).Should().ContainSingle().Which.Should().Contain("ReadsSubject");
        SubjectValueFailures([inside]).Should().BeEmpty();
    }

    [Fact]
    public void Red_a_type_that_reads_the_platform_scope_outside_the_three_is_reported()
    {
        using var other = SyntheticAssembly.Referencing("Decisya.Modules.Tenancy", "Decisya.Modules.Tenancy.Application.ReadsPlatform", PlatformGetter);

        PlatformFailures([other]).Should().ContainSingle().Which.Should().Contain("ReadsPlatform");
    }
}
