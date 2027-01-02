using System.Reflection;
using Decisya.Modules.Audit.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #477, G2 R-477-1, R-477-2 and R-477-7 (G3 M477-01, M477-02 (c), M477-04 (a)): the transaction search only reads
/// (no write, purge, audit record, explicit transaction, filter bypass, raw SQL or person id), takes everything from the
/// body (no query string, route value or header). Issue #478, R-478-1: category names fold with <c>TextKey.Fold</c> and
/// the payee filter with <c>PayeeSearchFold.Fold</c>. The scans are the repository's IL model; the red fixtures are
/// in-memory assemblies naming the real members.
/// </summary>
[Trait("Category", "Architecture")]
public class LedgerSearchRuleTests
{
    private const string LedgerAssembly = "Decisya.Modules.Ledger";
    private const string Queries = "Decisya.Modules.Ledger.Application.TransactionSearchQueries";
    private const string Input = "Decisya.Modules.Ledger.Endpoints.TransactionSearchInput";
    private const string Endpoints = "Decisya.Modules.Ledger.Endpoints.LedgerEndpoints";
    private const string Delegate = "SearchTransactionsAsync";
    private const string TextKey = "Decisya.Modules.Ledger.Domain.TextKey";
    private const string PayeeFold = "Decisya.Modules.Ledger.Domain.PayeeSearchFold";
    private const string CategoryNameType = "Decisya.Modules.Ledger.Domain.CategoryName";
    private const string PayeeSearchTextType = "Decisya.Modules.Ledger.Domain.PayeeSearchText";

    private static readonly Assembly Ledger = typeof(Decisya.Modules.Ledger.LedgerModule).Assembly;

    private static readonly HashSet<string> WritingMembers =
    [
        "SaveChanges", "SaveChangesAsync", "ExecuteUpdate", "ExecuteUpdateAsync", "ExecuteDelete", "ExecuteDeleteAsync",
        "BeginTransaction", "BeginTransactionAsync", "IgnoreQueryFilters",
    ];

    private static readonly string[] RawSqlPrefixes = ["FromSql", "SqlQuery", "ExecuteSql"];

    private static readonly string[] ChangePrefixes = ["Add", "Remove", "Update", "Attach"];

    private static readonly string[] ForbiddenTypes =
    [
        ".IAuditWriter", ".ICurrentCaller", ".ITenantMemberSet", ".ExpiredTransactionPurge",
    ];

    private static bool IsWrite(string declaring, string member) =>
        WritingMembers.Contains(member)
        || RawSqlPrefixes.Any(p => member.StartsWith(p, StringComparison.Ordinal))
        || ForbiddenTypes.Any(t => declaring.EndsWith(t, StringComparison.Ordinal))
        || ((declaring == "Microsoft.EntityFrameworkCore.DbContext"
                || declaring.StartsWith("Microsoft.EntityFrameworkCore.DbSet`", StringComparison.Ordinal))
            && ChangePrefixes.Any(p => member.StartsWith(p, StringComparison.Ordinal)));

    private static bool IsRequestRead(string declaring, string member) =>
        (declaring == "Microsoft.AspNetCore.Http.HttpRequest"
            && member is "get_Query" or "get_QueryString" or "get_RouteValues" or "get_Headers" or "get_Cookies")
        || declaring == "Microsoft.AspNetCore.Http.IQueryCollection"
        || member is "GetRouteValue" or "GetRouteData";

    /// <summary>Every member the methods of one type reference, closures and state machines included.</summary>
    private static List<(string Declaring, string Member)> ReferencesOf(
        AssemblyDefinition assembly, string typeName, Func<MethodDefinition, bool>? methods = null)
    {
        var type = assembly.MainModule.GetTypes().Single(t => MethodReferenceScan.ReflectionName(t) == typeName);
        var references = new List<(string Declaring, string Member)>();
        foreach (var (_, method) in CompilerGeneratedTypeWalk.MethodsIncludingCompilerGeneratedDescendants(type))
        {
            if (!method.HasBody || (methods is not null && !methods(method)))
            {
                continue;
            }

            foreach (var instruction in method.Body.Instructions)
            {
                if (IlScan.TryMemberOperand(instruction.Operand, out var declaring, out var member))
                {
                    references.Add((IlScan.ElementOf(declaring).FullName, member));
                }
            }
        }

        return references;
    }

    private static List<string> Violations(
        IEnumerable<(string Declaring, string Member)> references, Func<string, string, bool> forbidden) =>
        [.. references.Where(r => forbidden(r.Declaring, r.Member)).Select(r => $"{r.Declaring}.{r.Member}").Distinct(StringComparer.Ordinal)];

    private static bool IsTheDelegate(MethodDefinition method) =>
        method.Name == Delegate || method.DeclaringType.Name.StartsWith($"<{Delegate}>", StringComparison.Ordinal);

    // ---- R-477-1: read only ----

    [Fact]
    public void The_search_query_writes_nothing_and_bypasses_no_filter()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Ledger.Location);
        var references = ReferencesOf(assembly, Queries);

        references.Should().Contain(r => r.Member == "ToListAsync", "the scan sees the query");
        Violations(references, IsWrite).Should().BeEmpty();
    }

    [Fact]
    public void The_search_query_takes_the_context_the_tenant_and_a_logger_and_nothing_else()
    {
        var constructor = Ledger.GetType(Queries, throwOnError: true)!
            .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Single();

        constructor.GetParameters().Select(p => p.ParameterType.Name)
            .Should().Equal("LedgerDbContext", "ICurrentTenant", "ILogger`1");
    }

    [Fact]
    public void The_explicit_transaction_list_stays_at_25_types_without_the_search()
    {
        ExplicitTransactionRule.AllowedTypes.Should().HaveCount(25).And.NotContainKey(Queries);
    }

    public static TheoryData<string> Writes => new() { "save", "audit", "ignore-filters", "add" };

    [Theory]
    [MemberData(nameof(Writes))]
    public void Red_a_search_query_that_writes_audits_or_bypasses_the_filter_is_reported(string shape)
    {
        MethodBase member = shape switch
        {
            "save" => typeof(DbContext).GetMethod(nameof(DbContext.SaveChangesAsync), [typeof(CancellationToken)])!,
            "audit" => typeof(IAuditWriter).GetMethods().First(m => m.Name == "AppendAsync"),
            "ignore-filters" => typeof(EntityFrameworkQueryableExtensions).GetMethods().First(m => m.Name == "IgnoreQueryFilters"),
            _ => typeof(DbContext).GetMethod(nameof(DbContext.Add), [typeof(object)])!,
        };
        using var assembly = SyntheticAssembly.Referencing(LedgerAssembly, Queries, member);

        Violations(ReferencesOf(assembly, Queries), IsWrite).Should().ContainSingle().Which.Should().EndWith("." + member.Name);
    }

    // ---- R-477-2: body only ----

    [Fact]
    public void The_search_endpoint_and_its_input_read_no_query_string_route_value_or_header()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Ledger.Location);
        var endpoint = ReferencesOf(assembly, Endpoints, IsTheDelegate);
        var input = ReferencesOf(assembly, Input);

        // Not vacuous: the delegate reads the body and hands it to the input checks.
        endpoint.Should().Contain(r => r.Member == "ReadBodyAsync").And.Contain(r => r.Declaring == Input && r.Member == "Read");
        input.Should().NotBeEmpty();
        Violations(endpoint.Concat(input), IsRequestRead).Should().BeEmpty();
    }

    [Fact]
    public void The_search_delegate_binds_no_query_route_or_header_parameter()
    {
        var method = Ledger.GetType(Endpoints, throwOnError: true)!
            .GetMethod(Delegate, BindingFlags.NonPublic | BindingFlags.Static)!;

        method.GetParameters().Select(p => p.ParameterType.Name)
            .Should().Equal("HttpContext", "TransactionSearchQueries", "ILogger`1", "CancellationToken");
        method.GetParameters().SelectMany(p => p.GetCustomAttributesData())
            .Should().NotContain(a => a.AttributeType.Name.StartsWith("From", StringComparison.Ordinal));
    }

    [Fact]
    public void Red_a_delegate_reading_the_query_string_is_reported()
    {
        var query = typeof(HttpRequest).GetProperty(nameof(HttpRequest.Query))!.GetMethod!;
        using var assembly = SyntheticAssembly.Referencing(LedgerAssembly, Endpoints, query);

        Violations(ReferencesOf(assembly, Endpoints), IsRequestRead)
            .Should().ContainSingle().Which.Should().EndWith(".get_Query");
    }

    // ---- R-478-1 (amends R-477-7): two folds, kept apart ----

    private static readonly MemberTarget[] Folding =
    [
        new("System.String", "Normalize"), new("System.String", "ToLowerInvariant"), new("System.String", "ToLower"),
    ];

    private static readonly string[] FoldTypes = [TextKey, PayeeFold];

    private static HashSet<string> LedgerReadersOf(params MemberTarget[] targets) =>
        [.. MemberReaderRule.OverPaths([Ledger.Location], assemblies => MemberReaderRule.ReadersOf(assemblies, targets))];

    private static string[] Keys(params string[] types) => [.. types.Select(t => MemberReaderRule.Key(LedgerAssembly, t))];

    private static IReadOnlyList<string> FoldCallerViolations(AssemblyDefinition assembly, string fold, string caller) =>
        MemberReaderRule.Evaluate([assembly], [new MemberTarget(fold, "Fold")], Keys(caller).ToHashSet(StringComparer.Ordinal));

    [Fact]
    public void Only_the_two_folds_normalise_or_lowercase_a_string_in_the_Ledger()
    {
        LedgerReadersOf(Folding).Should().BeEquivalentTo(Keys(FoldTypes));
    }

    [Fact]
    public void Category_names_alone_fold_through_TextKey()
    {
        LedgerReadersOf(new MemberTarget(TextKey, "Fold")).Should().BeEquivalentTo(Keys(CategoryNameType));
    }

    [Fact]
    public void The_payee_filter_alone_folds_through_PayeeSearchFold()
    {
        LedgerReadersOf(new MemberTarget(PayeeFold, "Fold")).Should().BeEquivalentTo(Keys(PayeeSearchTextType));
    }

    [Fact]
    public void Red_a_category_name_folding_with_the_payee_fold_is_reported()
    {
        var fold = Ledger.GetType(PayeeFold, throwOnError: true)!.GetMethod("Fold", BindingFlags.NonPublic | BindingFlags.Static)!;
        using var assembly = SyntheticAssembly.Referencing(LedgerAssembly, CategoryNameType, fold);

        FoldCallerViolations(assembly, PayeeFold, PayeeSearchTextType)
            .Should().ContainSingle().Which.Should().Contain(CategoryNameType);
    }

    [Fact]
    public void Red_a_third_type_normalising_a_string_is_reported()
    {
        var normalize = typeof(string).GetMethod(nameof(string.Normalize), [typeof(System.Text.NormalizationForm)])!;
        using var assembly = SyntheticAssembly.Referencing(LedgerAssembly, Queries, normalize);

        MemberReaderRule.Evaluate([assembly], Folding, Keys(FoldTypes).ToHashSet(StringComparer.Ordinal))
            .Should().ContainSingle().Which.Should().Contain(Queries);
    }

    [Fact]
    public void Green_the_payee_filter_folding_with_the_payee_fold_passes()
    {
        var fold = Ledger.GetType(PayeeFold, throwOnError: true)!.GetMethod("Fold", BindingFlags.NonPublic | BindingFlags.Static)!;
        using var assembly = SyntheticAssembly.Referencing(LedgerAssembly, PayeeSearchTextType, fold);

        FoldCallerViolations(assembly, PayeeFold, PayeeSearchTextType).Should().BeEmpty();
    }
}
