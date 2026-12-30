using System.Reflection;
using Mono.Cecil;
using NetArchTest.Rules;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #341, G6-341-05 (c), G3 M341-02 (c), threat T341-02; changed by issue #413 (R-413-1). A bulk statement
/// (<c>ExecuteUpdate(Async)</c>, <c>ExecuteDelete(Async)</c>) bypasses <c>SaveChanges</c> and its guards, so the Ledger
/// module is allowed exactly the named sites: the three row locks (<c>AccountBookLock.TakeAsync</c>,
/// <c>AccountLock.TakeAsync</c>, <c>CategoryBookLock.TakeAsync</c>), the purge
/// (<c>ExpiredTransactionPurge.RunAsync</c>) and the clears and deletes of <c>CategoryRemoval</c> (#460). The rule collects every
/// call site of the two bulk-update names and the two bulk-delete names in the types it covers (including
/// compiler-generated closures and async state machines, credited to the method a human wrote) and fails when:
/// <list type="bullet">
/// <item><description>the <c>ExecuteUpdate(Async)</c> sites are not exactly the expected set (an extra site, a moved
/// site or a missing site all fail);</description></item>
/// <item><description>the <c>ExecuteDelete(Async)</c> sites are not exactly the expected set (an empty expected set means no delete is allowed).</description></item>
/// </list>
/// </summary>
public static class BulkStatementCallSiteRule
{
    /// <summary>A permitted bulk-update site in the Ledger module (the book-row lock), as <c>Namespace.Type.Method</c>.</summary>
    public const string LedgerLockSite = "Decisya.Modules.Ledger.Application.AccountBookLock.TakeAsync";

    /// <summary>A permitted bulk-update site in the Ledger module (the account-row lock), as <c>Namespace.Type.Method</c>.</summary>
    public const string LedgerAccountLockSite = "Decisya.Modules.Ledger.Application.AccountLock.TakeAsync";

    /// <summary>The one permitted bulk-delete site in the Ledger module (the purge of expired deletions), as <c>Namespace.Type.Method</c>.</summary>
    public const string LedgerPurgeSite = "Decisya.Modules.Ledger.Application.ExpiredTransactionPurge.RunAsync";

    private const string CategoryRemovalType = "Decisya.Modules.Ledger.Application.CategoryRemoval.";

    /// <summary>The Ledger's exact bulk-update set (R-413-1, extended by #460 R-460-1).</summary>
    public static IReadOnlyCollection<string> LedgerUpdateSites { get; } =
    [
        LedgerLockSite,
        LedgerAccountLockSite,
        "Decisya.Modules.Ledger.Application.CategoryBookLock.TakeAsync",
        CategoryRemovalType + "ClearCategoryAsync",
        CategoryRemovalType + "ClearSubcategoryAsync",
    ];

    /// <summary>The Ledger's exact bulk-delete set (R-413-1, extended by #460 R-460-1 and #463 R-463-2).</summary>
    public static IReadOnlyCollection<string> LedgerDeleteSites { get; } =
    [
        LedgerPurgeSite,
        CategoryRemovalType + "DeleteFavouritesOfCategoryAsync",
        CategoryRemovalType + "DeleteFavouritesOfSubcategoryAsync",
        CategoryRemovalType + "DeleteCategoryAsync",
        CategoryRemovalType + "DeleteSubcategoriesOfAsync",
        CategoryRemovalType + "DeleteSubcategoryAsync",
    ];

    private static readonly HashSet<string> UpdateNames = ["ExecuteUpdate", "ExecuteUpdateAsync"];
    private static readonly HashSet<string> DeleteNames = ["ExecuteDelete", "ExecuteDeleteAsync"];

    /// <summary>The outcome: the sites found and one line per violation.</summary>
    public sealed record Outcome(IReadOnlyList<string> UpdateSites, IReadOnlyList<string> DeleteSites, IReadOnlyList<string> Violations)
    {
        public bool IsSuccessful => Violations.Count == 0;
    }

    public static Outcome Evaluate(
        IReadOnlyCollection<string> expectedUpdateSites, IReadOnlyCollection<string> expectedDeleteSites, params Assembly[] assemblies) =>
        EvaluateIn(null, expectedUpdateSites, expectedDeleteSites, assemblies);

    /// <summary>The rule over the types in <paramref name="namespacePrefix"/> (any when <see langword="null"/>); used by the fixture tests.</summary>
    public static Outcome EvaluateIn(
        string? namespacePrefix,
        IReadOnlyCollection<string> expectedUpdateSites,
        IReadOnlyCollection<string> expectedDeleteSites,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(expectedUpdateSites);
        ArgumentNullException.ThrowIfNull(expectedDeleteSites);

        var collector = new Collector();
        var types = Types.InAssemblies(assemblies);

        // The collector never fails a type: the verdict is over the whole set of sites below.
        _ = (namespacePrefix is null ? types.Should() : types.That().ResideInNamespace(namespacePrefix).Should())
            .MeetCustomRule(collector)
            .GetResult();

        var updates = collector.UpdateSites.Distinct().Order(StringComparer.Ordinal).ToList();
        var deletes = collector.DeleteSites.Distinct().Order(StringComparer.Ordinal).ToList();
        var violations = new List<string>();

        AddViolations(violations, "ExecuteUpdate", updates, expectedUpdateSites);
        AddViolations(violations, "ExecuteDelete", deletes, expectedDeleteSites);

        return new Outcome(updates, deletes, violations);
    }

    private static void AddViolations(List<string> violations, string statement, List<string> found, IReadOnlyCollection<string> expected)
    {
        violations.AddRange(found
            .Where(site => !expected.Contains(site, StringComparer.Ordinal))
            .Select(site => $"{site}: an unexpected {statement} site (the expected set is exactly: {string.Join(", ", expected.Order(StringComparer.Ordinal))})"));
        violations.AddRange(expected
            .Where(site => !found.Contains(site, StringComparer.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(site => $"{site}: an expected {statement} site was not found (moved, renamed or removed)"));
    }

    private sealed class Collector : ICustomRule
    {
        public List<string> UpdateSites { get; } = [];

        public List<string> DeleteSites { get; } = [];

        public bool MeetsRule(TypeDefinition type)
        {
            foreach (var (containing, method) in CompilerGeneratedTypeWalk.MethodsIncludingCompilerGeneratedDescendants(type))
            {
                if (!method.HasBody)
                {
                    continue;
                }

                foreach (var instruction in method.Body.Instructions)
                {
                    var reference = instruction.Operand switch
                    {
                        GenericInstanceMethod generic => generic.ElementMethod,
                        MethodReference direct => direct,
                        _ => null,
                    };

                    if (reference is null || reference.DeclaringType.FullName is not { } declaring
                        || !declaring.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (UpdateNames.Contains(reference.Name))
                    {
                        UpdateSites.Add(SiteName(type, containing, method));
                    }
                    else if (DeleteNames.Contains(reference.Name))
                    {
                        DeleteSites.Add(SiteName(type, containing, method));
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// <c>Namespace.Type.Method</c> of the method a human wrote: a lambda in a closure is named
        /// <c>&lt;Method&gt;b__0_0</c> and an async body lives in <c>MoveNext</c> of <c>&lt;Method&gt;d__N</c>.
        /// </summary>
        private static string SiteName(TypeDefinition credited, TypeDefinition containing, MethodDefinition method)
        {
            var raw = method.Name == "MoveNext" ? containing.Name : method.Name;
            var name = raw.StartsWith('<') && raw.IndexOf('>', StringComparison.Ordinal) is var close and > 1
                ? raw[1..close]
                : raw;
            return $"{MethodReferenceScan.ReflectionName(credited)}.{name}";
        }
    }
}
