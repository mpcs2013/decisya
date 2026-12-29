using System.Reflection;
using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #460, G2 R-460-2 (the order half), R-460-11 and G3 M460-02 (b) and M460-03 (a): every category write takes the
/// category book (class 0) before it counts, reads, saves or appends; a delete then takes the account book (1) and every
/// account (2) before any <c>CategoryRemoval</c> statement; and the two limits are written down once and read in one
/// place. The order scan is the repository's IL model; its red fixtures are in-memory assemblies.
/// </summary>
[Trait("Category", "Architecture")]
public class LedgerCategoryRuleTests
{
    private const string LedgerAssembly = "Decisya.Modules.Ledger";
    private const string Application = "Decisya.Modules.Ledger.Application.";
    private const string Fixture = Application + "DeleteCategoryHandler";

    private static readonly Assembly Ledger = typeof(Decisya.Modules.Ledger.LedgerModule).Assembly;

    private static readonly string[] WriteHandlers =
    [
        "CreateCategoryHandler", "RenameCategoryHandler", "DeleteCategoryHandler",
        "CreateSubcategoryHandler", "RenameSubcategoryHandler", "MoveSubcategoryHandler", "DeleteSubcategoryHandler",
        "AcceptStarterSetHandler", "DeclineStarterSetHandler", "SetFavouriteHandler",
    ];

    private static readonly HashSet<string> GuardedMembers =
        ["CountAsync", "AnyAsync", "SingleOrDefaultAsync", "SingleAsync", "SaveChangesAsync", "AppendAsync"];

    /// <summary>The member references of every method of one type, async state machines included, in instruction order.</summary>
    private static List<List<(string Declaring, string Member)>> ReferencesOf(AssemblyDefinition assembly, string typeName)
    {
        var type = assembly.MainModule.GetTypes().Single(t => MethodReferenceScan.ReflectionName(t) == typeName);
        var methods = new List<List<(string Declaring, string Member)>>();
        foreach (var (_, method) in CompilerGeneratedTypeWalk.MethodsIncludingCompilerGeneratedDescendants(type))
        {
            if (!method.HasBody)
            {
                continue;
            }

            var references = new List<(string Declaring, string Member)>();
            foreach (var instruction in method.Body.Instructions)
            {
                if (IlScan.TryMemberOperand(instruction.Operand, out var declaring, out var member))
                {
                    references.Add((IlScan.ElementOf(declaring).FullName, member));
                }
            }

            methods.Add(references);
        }

        return methods;
    }

    private static bool IsBookLock((string Declaring, string Member) r) => r.Declaring == Application + "CategoryBookLock" && r.Member == "TakeAsync";

    private static List<string> ClassZeroViolations(AssemblyDefinition assembly, string typeName)
    {
        var violations = new List<string>();
        var methods = ReferencesOf(assembly, typeName);
        if (!methods.Exists(m => m.Exists(IsBookLock)))
        {
            violations.Add($"{typeName} never takes the category book");
        }

        foreach (var references in methods)
        {
            var first = references.FindIndex(IsBookLock);
            var early = (first < 0 ? references : references.Take(first)).Where(r => GuardedMembers.Contains(r.Member));
            violations.AddRange(early.Select(r => $"{typeName} references {r.Member} without or before the category book"));
        }

        return violations;
    }

    private static List<string> DeleteOrderViolations(AssemblyDefinition assembly, string typeName)
    {
        var references = ReferencesOf(assembly, typeName)
            .FirstOrDefault(m => m.Exists(r => r.Declaring == Application + "CategoryRemoval"));
        if (references is null)
        {
            return [$"{typeName} references no CategoryRemoval statement"];
        }

        var classZero = references.FindIndex(IsBookLock);
        var accountBook = references.FindIndex(r => r.Declaring == Application + "AccountBookLock" && r.Member == "TakeAsync");
        var accounts = references.FindIndex(r => r.Declaring == LedgerLockOrderRule.AccountLockType && r.Member == "TakeAllInOrderAsync");
        var removal = references.FindIndex(r => r.Declaring == Application + "CategoryRemoval");

        return classZero >= 0 && classZero < accountBook && accountBook < accounts && accounts < removal
            ? []
            : [$"{typeName} order is class 0 at {classZero}, account book at {accountBook}, accounts at {accounts}, removal at {removal}"];
    }

    [Fact]
    public void Every_category_write_takes_the_category_book_before_it_reads_counts_saves_or_appends()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Ledger.Location);

        var violations = WriteHandlers.SelectMany(h => ClassZeroViolations(assembly, Application + h)).ToList();

        violations.Should().BeEmpty(string.Join("; ", violations));
    }

    [Theory]
    [InlineData("DeleteCategoryHandler")]
    [InlineData("DeleteSubcategoryHandler")]
    public void A_delete_takes_class_0_the_account_book_and_every_account_before_it_removes(string handler)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Ledger.Location);

        var violations = DeleteOrderViolations(assembly, Application + handler);

        violations.Should().BeEmpty(string.Join("; ", violations));
    }

    /// <summary>Issue #463, R-463-2 and G3 M463-03 (b): the marks go before the rows they reference.</summary>
    [Theory]
    [InlineData("DeleteCategoryHandler", "DeleteFavouritesOfCategoryAsync", "DeleteSubcategoriesOfAsync", "DeleteCategoryAsync")]
    [InlineData("DeleteSubcategoryHandler", "DeleteFavouritesOfSubcategoryAsync", "DeleteSubcategoryAsync", "DeleteSubcategoryAsync")]
    public void A_delete_removes_the_marks_after_every_account_lock_and_before_the_rows(
        string handler, string favourites, string firstRowDelete, string lastRowDelete)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Ledger.Location);
        var references = ReferencesOf(assembly, Application + handler)
            .Single(m => m.Exists(r => r.Declaring == Application + "CategoryRemoval"));
        int Removal(string member) => references.FindIndex(r => r.Declaring == Application + "CategoryRemoval" && r.Member == member);

        int[] order =
        [
            references.FindIndex(r => r.Declaring == LedgerLockOrderRule.AccountLockType && r.Member == "TakeAllInOrderAsync"),
            Removal(favourites),
            Removal(firstRowDelete),
        ];

        order.Should().OnlyContain(i => i >= 0).And.BeInAscendingOrder();
        Removal(lastRowDelete).Should().BeGreaterThan(Removal(favourites));
    }

    /// <summary>Issue #463, G3 M463-02 (a): lock, the entry's check, the own-mark lookup, the write, the audit record.</summary>
    [Fact]
    public void The_favourite_handler_locks_checks_the_entry_looks_up_the_own_mark_writes_and_then_appends()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Ledger.Location);
        var references = ReferencesOf(assembly, Application + "SetFavouriteHandler").Single(m => m.Exists(IsBookLock));

        int[] order =
        [
            references.FindIndex(r => r.Member == "BeginTransactionAsync"),
            references.FindIndex(IsBookLock),
            references.FindIndex(r => r.Member == "AnyAsync"),
            references.FindIndex(r => r.Member == "SingleOrDefaultAsync"),
            references.FindIndex(r => r.Member == "SaveChangesAsync"),
            references.FindIndex(r => r.Member == "AppendAsync"),
            references.FindIndex(r => r.Member == "CommitAsync"),
        ];

        order.Should().OnlyContain(i => i >= 0).And.BeInAscendingOrder();
        references.Should().NotContain(r => r.Member == "EnsureAsync" || r.Declaring == Application + "AccountBookLock"
            || r.Declaring == LedgerLockOrderRule.AccountLockType);
    }

    /// <summary>Issue #462, G3 M462-04 (a): both answers ensure, lock, load the book, count, then ask the offer rule.</summary>
    [Theory]
    [InlineData("AcceptStarterSetHandler")]
    [InlineData("DeclineStarterSetHandler")]
    public void A_starter_set_answer_ensures_the_book_locks_loads_counts_and_then_asks_the_offer_rule(string handler)
    {
        using var assembly = AssemblyDefinition.ReadAssembly(Ledger.Location);
        var references = ReferencesOf(assembly, Application + handler).Single(m => m.Exists(IsBookLock));

        int[] order =
        [
            references.FindIndex(r => r.Declaring == Application + "CategoryBooks" && r.Member == "EnsureAsync"),
            references.FindIndex(IsBookLock),
            references.FindIndex(r => r.Member == "SingleAsync"),
            references.FindIndex(r => r.Member == "CountAsync"),
            references.FindIndex(r => r.Declaring == "Decisya.Modules.Ledger.Domain.StarterOfferRule" && r.Member == "IsOpen"),
        ];

        order.Should().OnlyContain(i => i >= 0).And.BeInAscendingOrder();
    }

    private static MethodInfo Member(string type, string method) => Ledger.GetType(Application + type, throwOnError: true)!.GetMethod(method)!;

    [Fact]
    public void Green_the_delete_order_in_a_fixture_passes()
    {
        using var assembly = SyntheticAssembly.Referencing(
            LedgerAssembly, Fixture,
            Member("CategoryBookLock", "TakeAsync"),
            Member("AccountBookLock", "TakeAsync"),
            Member("AccountLock", "TakeAllInOrderAsync"),
            Member("CategoryRemoval", "DeleteCategoryAsync"));

        DeleteOrderViolations(assembly, Fixture).Should().BeEmpty();
        ClassZeroViolations(assembly, Fixture).Should().BeEmpty();
    }

    [Fact]
    public void Red_a_removal_before_every_account_is_locked_is_reported()
    {
        using var assembly = SyntheticAssembly.Referencing(
            LedgerAssembly, Fixture,
            Member("CategoryBookLock", "TakeAsync"),
            Member("AccountBookLock", "TakeAsync"),
            Member("CategoryRemoval", "DeleteCategoryAsync"),
            Member("AccountLock", "TakeAllInOrderAsync"));

        DeleteOrderViolations(assembly, Fixture).Should().ContainSingle().Which.Should().Contain("order is");
    }

    [Fact]
    public void Red_a_save_before_the_category_book_is_reported()
    {
        var save = typeof(Microsoft.EntityFrameworkCore.DbContext).GetMethod(
            nameof(Microsoft.EntityFrameworkCore.DbContext.SaveChangesAsync), [typeof(CancellationToken)])!;
        using var assembly = SyntheticAssembly.Referencing(LedgerAssembly, Fixture, save, Member("CategoryBookLock", "TakeAsync"));

        ClassZeroViolations(assembly, Fixture).Should().ContainSingle().Which.Should().Contain("SaveChangesAsync");
    }

    // ---- R-460-11: the limits ----

    [Fact]
    public void CategoryLimits_holds_exactly_five_categories_and_five_sub_categories()
    {
        var type = Ledger.GetType("Decisya.Modules.Ledger.Domain.CategoryLimits", throwOnError: true)!;
        var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        fields.Should().OnlyContain(f => f.IsLiteral);
        fields.Select(f => $"{f.Name}={f.GetRawConstantValue()}")
            .Should().BeEquivalentTo("CategoriesPerSpace=5", "SubcategoriesPerCategory=5");
    }

    // A const is copied into its reader by the compiler, so this half of the rule reads the sources.
    [Fact]
    public void Only_CategoryLimitCheck_reads_the_limits_and_no_category_code_reads_a_feature_key()
    {
        var files = AuditActionFamilyRule.SourceFiles()
            .Where(f => f.RelativePath.StartsWith("src/Modules/Ledger/", StringComparison.Ordinal))
            .Select(f => (f.RelativePath, Code: string.Join(
                "\n", f.Text.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)))))
            .ToList();

        files.Where(f => f.Code.Contains("CategoryLimits.", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f.RelativePath))
            .Should().Equal("CategoryLimitCheck.cs");

        var categoryFiles = files.Where(f => Path.GetFileName(f.RelativePath).Contains("Categor", StringComparison.Ordinal)).ToList();
        categoryFiles.Should().NotBeEmpty();
        categoryFiles.Where(f => f.Code.Contains("FeatureKeys", StringComparison.Ordinal))
            .Select(f => f.RelativePath).Should().BeEmpty("no plan lifts a category limit before EP-03");
    }
}
