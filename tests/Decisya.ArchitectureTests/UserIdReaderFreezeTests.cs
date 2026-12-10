namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #401, G2 rule R-P23 (G1 Story 6 scenario 4): until #402 switches the readers to <c>ICurrentCaller.PersonId</c>,
/// <c>ICurrentCaller.UserId</c> and <c>RequestCaller.UserId</c> are read only by the types pinned at merge. A new reader fails; a
/// pinned type that no longer reads fails as stale (<c>RequestCaller</c> itself is pinned and is not required to read).
/// #402 deletes this rule.
/// </summary>
[Trait("Category", "Architecture")]
public class UserIdReaderFreezeTests
{
    private static readonly MemberTarget[] Targets =
    [
        new("Decisya.SharedKernel.Tenancy.ICurrentCaller", "get_UserId"),
        new("Decisya.Api.Authentication.RequestCaller", "get_UserId"),
    ];

    private static readonly string RequestCallerKey = MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Authentication.RequestCaller");

    /// <summary>The readers that must still read (a stale entry fails).</summary>
    private static readonly string[] Readers =
    [
        MemberReaderRule.Key("Decisya.Modules.Tenancy", "Decisya.Modules.Tenancy.Application.TenantMembershipGate"),
        MemberReaderRule.Key("Decisya.Modules.Tenancy", "Decisya.Modules.Tenancy.Application.CallerTenantRole"),
        MemberReaderRule.Key("Decisya.Modules.Tenancy", "Decisya.Modules.Tenancy.Endpoints.TenancyEndpoints"),
        MemberReaderRule.Key("Decisya.Modules.Tenancy", "Decisya.Modules.Tenancy.Endpoints.TenantOwnerAuthorizationHandler"),
        MemberReaderRule.Key("Decisya.Modules.Audit", "Decisya.Modules.Audit.Application.AuditWriter"),
        MemberReaderRule.Key("Decisya.Modules.Entitlements", "Decisya.Modules.Entitlements.Application.CallerActor"),
        MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Messaging.EnvelopeTenantStamp"),
        MemberReaderRule.Key("Decisya.Api", "Decisya.Api.Messaging.EnvelopeTenantMiddleware"),
    ];

    private static HashSet<string> Allowed() => [.. Readers, RequestCallerKey];

    private static List<string> Stale(IEnumerable<string> actualReaders) =>
        [.. Readers.Where(entry => !actualReaders.Contains(entry))];

    [Fact]
    public void UserId_is_read_only_by_the_types_pinned_at_merge_and_none_of_them_is_stale()
    {
        LogScope.Problems.Should().BeEmpty(string.Join("; ", LogScope.Problems));

        var failures = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, assemblies => MemberReaderRule.Evaluate(assemblies, Targets, Allowed()));
        var actual = MemberReaderRule.OverPaths(LogScope.AssemblyPaths, assemblies => MemberReaderRule.ReadersOf(assemblies, Targets));

        failures.Should().BeEmpty(string.Join("; ", failures));
        Stale(actual).Should().BeEmpty("a pinned reader that no longer reads UserId is stale and must leave the list");
    }

    [Theory]
    [InlineData("Decisya.SharedKernel.Tenancy.ICurrentCaller")]
    [InlineData("Decisya.Api.Authentication.RequestCaller")]
    public void Red_a_new_reader_of_either_UserId_getter_is_reported(string declaring)
    {
        var getter = declaring.EndsWith("RequestCaller", StringComparison.Ordinal)
            ? Type.GetType("Decisya.Api.Authentication.RequestCaller, Decisya.Api")!.GetProperty("UserId")!.GetMethod!
            : typeof(Decisya.SharedKernel.Tenancy.ICurrentCaller).GetProperty("UserId")!.GetMethod!;
        using var assembly = SyntheticAssembly.Referencing("Decisya.Modules.Ledger", "Decisya.Modules.Ledger.Application.NewReader", getter);

        var failures = MemberReaderRule.Evaluate([assembly], Targets, Allowed());

        failures.Should().ContainSingle().Which.Should().Contain("NewReader");
    }

    [Fact]
    public void Red_a_pinned_type_that_does_not_read_is_reported_as_stale()
    {
        Stale([]).Should().HaveCount(Readers.Length);
        Stale(Readers.Skip(1)).Should().ContainSingle().Which.Should().Be(Readers[0]);
    }
}
