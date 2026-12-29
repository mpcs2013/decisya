using System.Reflection;
using Mono.Cecil;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #413, G2 R-413-2 (Q-3 C), threat M413-03: the Ledger's write serialization is structural. Every write to a
/// transaction row and every write to an account row happens under the account row lock, and an expired deletion is purged
/// only by a write to its own account, after the lock and before that write's checks. The rule is over the Ledger assembly's
/// IL (the repository's reader model, <see cref="MemberReaderRule"/>): who references <c>AccountLock.TakeAsync</c>,
/// <c>AccountLock.TakeInOrderAsync</c>, <c>AccountBookLock.TakeAsync</c> and <c>ExpiredTransactionPurge.RunAsync</c>, and in
/// what order. Red fixtures are in-memory assemblies whose one method names the real members (<see cref="SyntheticAssembly"/>);
/// the pinned sets are exact, so a query type, an endpoint or a new handler that purges or locks fails, and so does a
/// handler that stops doing so. The lock-order comparison needs a database and is an Integration case.
/// </summary>
[Trait("Category", "Architecture")]
public class LedgerLockRuleTests
{
    private const string LedgerAssembly = "Decisya.Modules.Ledger";
    private const string Application = "Decisya.Modules.Ledger.Application.";
    private const string BookLockType = Application + "AccountBookLock";

    private static readonly string LedgerPath = typeof(Decisya.Modules.Ledger.LedgerModule).Assembly.Location;

    private static readonly string[] TransactionHandlers =
    [
        "CreateTransactionHandler", "EditTransactionHandler", "DeleteTransactionHandler",
        "UndoTransactionDeleteHandler", "ExtendTransactionUndoHandler", "CreateBalanceAdjustmentHandler",
    ];

    private static readonly string[] AccountCommands =
    [
        "RenameAccountHandler", "ChangeAccountCurrencyHandler", "CorrectOpeningBalanceHandler", "DeleteAccountHandler",
    ];

    private static IReadOnlySet<string> NineKeys { get; } = KeysOf([.. TransactionHandlers, .. AccountCommands]);

    private static HashSet<string> KeysOf(IEnumerable<string> types) =>
        [.. types.Select(t => MemberReaderRule.Key(LedgerAssembly, Application + t))];

    private static IReadOnlySet<string> Readers(string declaringType, params string[] members) =>
        MemberReaderRule.OverPaths(
            [LedgerPath],
            assemblies => MemberReaderRule.ReadersOf(assemblies, [.. members.Select(m => new MemberTarget(declaringType, m))]));

    private static IReadOnlyList<string> Unlisted(AssemblyDefinition synthetic, string declaringType, string member, IReadOnlySet<string> allowed) =>
        MemberReaderRule.Evaluate([synthetic], [new MemberTarget(declaringType, member)], allowed);

    private static MethodInfo Method(string typeName, string method) =>
        typeof(Decisya.Modules.Ledger.LedgerModule).Assembly.GetType(typeName, throwOnError: true)!.GetMethod(method)!;

    private static MethodInfo SaveChangesAsync() =>
        typeof(Microsoft.EntityFrameworkCore.DbContext).GetMethod(nameof(Microsoft.EntityFrameworkCore.DbContext.SaveChangesAsync), new[] { typeof(CancellationToken) })!;

    // ---- R-413-2: who takes the account lock ----

    [Fact]
    public void AccountLock_TakeAsync_is_referenced_only_by_AccountLock_the_six_transaction_handlers_and_the_four_account_commands()
    {
        var readers = Readers(LedgerLockOrderRule.AccountLockType, "TakeAsync");

        readers.Should().Contain(MemberReaderRule.Key(LedgerAssembly, LedgerLockOrderRule.AccountLockType), "TakeInOrderAsync calls it");
        readers.Should().BeSubsetOf(NineKeys.Append(MemberReaderRule.Key(LedgerAssembly, LedgerLockOrderRule.AccountLockType)));
    }

    [Fact]
    public void Every_account_writing_handler_takes_the_account_lock_one_way_or_the_other()
    {
        var readers = Readers(LedgerLockOrderRule.AccountLockType, "TakeAsync", "TakeInOrderAsync");

        readers.Should().Contain(NineKeys, "a handler that stops locking is a lost update or a deadlock waiting to happen");
    }

    [Fact]
    public void A_move_takes_both_accounts_through_TakeInOrderAsync_and_no_other_type_does()
    {
        var inOrder = Readers(LedgerLockOrderRule.AccountLockType, "TakeInOrderAsync");
        var single = Readers(LedgerLockOrderRule.AccountLockType, "TakeAsync");

        inOrder.Should().BeEquivalentTo(KeysOf(["EditTransactionHandler"]));
        single.Should().NotContain(
            MemberReaderRule.Key(LedgerAssembly, Application + "EditTransactionHandler"),
            "an edit that locked one account at a time could lock them in the wrong order");
    }

    [Fact]
    public void AccountBookLock_TakeAsync_is_referenced_only_by_the_account_create_and_delete_and_the_two_category_deletes()
    {
        Readers(BookLockType, "TakeAsync").Should().BeEquivalentTo(
            KeysOf(["CreateAccountHandler", "DeleteAccountHandler", "DeleteCategoryHandler", "DeleteSubcategoryHandler"]));
    }

    // ---- issue #460, R-460-2: the category book and the category delete ----

    [Fact]
    public void CategoryBookLock_TakeAsync_is_referenced_by_exactly_the_seven_category_write_two_starter_set_and_the_favourite_handler()
    {
        Readers(Application + "CategoryBookLock", "TakeAsync").Should().BeEquivalentTo(KeysOf(
        [
            "CreateCategoryHandler", "RenameCategoryHandler", "DeleteCategoryHandler",
            "CreateSubcategoryHandler", "RenameSubcategoryHandler", "MoveSubcategoryHandler", "DeleteSubcategoryHandler",
            "AcceptStarterSetHandler", "DeclineStarterSetHandler", "SetFavouriteHandler",
        ]));
    }

    /// <summary>Issue #463, R-463-2: each favourite delete belongs to the delete of its own level.</summary>
    [Theory]
    [InlineData("DeleteFavouritesOfCategoryAsync", "DeleteCategoryHandler")]
    [InlineData("DeleteFavouritesOfSubcategoryAsync", "DeleteSubcategoryHandler")]
    public void Each_favourite_delete_is_referenced_by_its_own_delete_handler_only(string member, string handler)
    {
        Readers(Application + "CategoryRemoval", member).Should().BeEquivalentTo(KeysOf([handler]));
    }

    // ---- issue #462, R-462-1 and R-462-3: the starter set's callers ----

    [Fact]
    public void CategoryBooks_EnsureAsync_is_referenced_by_exactly_the_two_creates_and_the_two_starter_set_handlers()
    {
        Readers(Application + "CategoryBooks", "EnsureAsync").Should().BeEquivalentTo(KeysOf(
            ["CreateCategoryHandler", "CreateSubcategoryHandler", "AcceptStarterSetHandler", "DeclineStarterSetHandler"]));
    }

    [Fact]
    public void StarterOfferRule_IsOpen_is_referenced_by_exactly_the_list_query_and_the_two_starter_set_handlers()
    {
        Readers("Decisya.Modules.Ledger.Domain.StarterOfferRule", "IsOpen").Should().BeEquivalentTo(
            KeysOf(["CategoryQueries", "AcceptStarterSetHandler", "DeclineStarterSetHandler"]));
    }

    [Theory]
    [InlineData("Accept", "AcceptStarterSetHandler")]
    [InlineData("Decline", "DeclineStarterSetHandler")]
    [InlineData("Withdraw", "CreateCategoryHandler")]
    public void Each_CategoryBook_transition_is_referenced_by_its_own_handler_only(string member, string handler)
    {
        Readers("Decisya.Modules.Ledger.Domain.CategoryBook", member).Should().BeEquivalentTo(KeysOf([handler]));
    }

    [Fact]
    public void TakeAllInOrderAsync_and_every_CategoryRemoval_member_are_referenced_by_exactly_the_two_category_deletes()
    {
        var deletes = KeysOf(["DeleteCategoryHandler", "DeleteSubcategoryHandler"]);

        Readers(LedgerLockOrderRule.AccountLockType, "TakeAllInOrderAsync").Should().BeEquivalentTo(deletes);
        Readers(
                Application + "CategoryRemoval",
                "ClearCategoryAsync", "ClearSubcategoryAsync", "DeleteSubcategoriesOfAsync", "DeleteSubcategoryAsync", "DeleteCategoryAsync")
            .Should().BeEquivalentTo(deletes);
    }

    [Fact]
    public void ExpiredTransactionPurge_RunAsync_is_referenced_by_exactly_the_ten_handlers_and_by_no_query_endpoint_or_other_type()
    {
        var readers = Readers(LedgerLockOrderRule.PurgeType, "RunAsync");

        readers.Should().BeEquivalentTo(NineKeys, "each handler purges, and nothing that only reads does (reads never purge)");
    }

    // ---- R-413-2: the order inside each handler ----

    [Fact]
    public void Each_handler_takes_the_account_lock_before_it_purges_saves_appends_or_runs_the_balance_guard()
    {
        var types = new HashSet<string>(
            TransactionHandlers.Concat(AccountCommands).Select(t => Application + t), StringComparer.Ordinal);

        var violations = MemberReaderRule.OverPaths([LedgerPath], assemblies => LedgerLockOrderRule.Violations(assemblies[0], types));

        violations.Should().BeEmpty(string.Join("; ", violations));
    }

    // ---- red and green fixtures, proven over in-memory assemblies ----

    private static readonly HashSet<string> OneHandler = [Application + "CreateTransactionHandler"];

    private static IReadOnlyList<string> OrderOf(params MethodBase[] referencesInOrder)
    {
        using var assembly = SyntheticAssembly.Referencing(LedgerAssembly, Application + "CreateTransactionHandler", referencesInOrder);
        return LedgerLockOrderRule.Violations(assembly, OneHandler);
    }

    [Fact]
    public void Green_the_lock_then_the_purge_then_the_save_passes()
    {
        OrderOf(
            Method(LedgerLockOrderRule.AccountLockType, "TakeAsync"),
            Method(LedgerLockOrderRule.PurgeType, "RunAsync"),
            SaveChangesAsync())
            .Should().BeEmpty();
    }

    [Fact]
    public void Green_the_ordered_two_account_lock_then_the_purge_passes()
    {
        OrderOf(Method(LedgerLockOrderRule.AccountLockType, "TakeInOrderAsync"), Method(LedgerLockOrderRule.PurgeType, "RunAsync"))
            .Should().BeEmpty();
    }

    [Fact]
    public void Red_a_purge_before_the_lock_is_reported()
    {
        OrderOf(Method(LedgerLockOrderRule.PurgeType, "RunAsync"), Method(LedgerLockOrderRule.AccountLockType, "TakeAsync"))
            .Should().ContainSingle().Which.Should().Contain("RunAsync before it takes the account lock");
    }

    [Fact]
    public void Red_a_save_before_the_lock_is_reported()
    {
        OrderOf(
            SaveChangesAsync(),
            Method(LedgerLockOrderRule.AccountLockType, "TakeAsync"),
            Method(LedgerLockOrderRule.PurgeType, "RunAsync"))
            .Should().ContainSingle().Which.Should().Contain("SaveChangesAsync before it takes the account lock");
    }

    [Fact]
    public void Red_a_purge_with_no_lock_at_all_is_reported()
    {
        var violations = OrderOf(Method(LedgerLockOrderRule.PurgeType, "RunAsync"));

        violations.Should().Contain(v => v.Contains("without taking the account lock", StringComparison.Ordinal));
        violations.Should().Contain(v => v.Contains("never takes the account lock", StringComparison.Ordinal));
    }

    [Fact]
    public void Red_a_lock_with_no_purge_is_reported()
    {
        OrderOf(Method(LedgerLockOrderRule.AccountLockType, "TakeAsync"))
            .Should().ContainSingle().Which.Should().Contain("never purges");
    }

    [Fact]
    public void Red_a_handler_type_that_is_missing_is_reported()
    {
        using var other = SyntheticAssembly.Referencing(LedgerAssembly, Application + "SomethingElse", Method(LedgerLockOrderRule.AccountLockType, "TakeAsync"));

        LedgerLockOrderRule.Violations(other, OneHandler).Should().ContainSingle().Which.Should().Contain("was not found");
    }

    [Fact]
    public void Red_a_query_type_that_purges_is_reported()
    {
        var allowed = KeysOf(["CreateTransactionHandler"]);
        using var query = SyntheticAssembly.Referencing(
            LedgerAssembly, Application + "TransactionQueries", Method(LedgerLockOrderRule.PurgeType, "RunAsync"));

        Unlisted(query, LedgerLockOrderRule.PurgeType, "RunAsync", allowed).Should().ContainSingle().Which.Should().Contain("TransactionQueries");
    }

    [Fact]
    public void Red_an_endpoint_type_that_locks_is_reported()
    {
        var allowed = NineKeys;
        using var endpoint = SyntheticAssembly.Referencing(
            LedgerAssembly, "Decisya.Modules.Ledger.Endpoints.LedgerEndpoints", Method(LedgerLockOrderRule.AccountLockType, "TakeAsync"));

        Unlisted(endpoint, LedgerLockOrderRule.AccountLockType, "TakeAsync", allowed).Should().ContainSingle().Which.Should().Contain("LedgerEndpoints");
    }

    [Fact]
    public void Red_a_handler_that_takes_the_book_lock_without_being_one_of_the_two_is_reported()
    {
        var allowed = KeysOf(["CreateAccountHandler", "DeleteAccountHandler"]);
        using var rename = SyntheticAssembly.Referencing(
            LedgerAssembly, Application + "RenameAccountHandler", Method(BookLockType, "TakeAsync"));

        Unlisted(rename, BookLockType, "TakeAsync", allowed).Should().ContainSingle().Which.Should().Contain("RenameAccountHandler");
    }

    [Fact]
    public void Green_the_same_reference_from_a_listed_handler_passes()
    {
        using var create = SyntheticAssembly.Referencing(
            LedgerAssembly, Application + "CreateTransactionHandler", Method(LedgerLockOrderRule.PurgeType, "RunAsync"));

        Unlisted(create, LedgerLockOrderRule.PurgeType, "RunAsync", NineKeys).Should().BeEmpty();
    }

    // ---- the lock order: the comparison the code uses is Postgres's uuid order ----

    [Theory]
    [InlineData("00000001-0000-0000-0000-000000000000", "01000000-0000-0000-0000-000000000000")]
    [InlineData("ffffffff-0000-0000-0000-000000000000", "00000000-0000-0000-0000-000000000001")]
    [InlineData("0197c8a0-0000-7000-8000-000000000001", "0197c8a0-0000-7000-8000-00000000000a")]
    [InlineData("9fffffff-ffff-ffff-ffff-ffffffffffff", "a0000000-0000-0000-0000-000000000000")]
    [InlineData("0a000000-0000-0000-0000-000000000000", "0b000000-0000-0000-0000-000000000000")]
    [InlineData("00000000-0000-0000-0000-0000000000ff", "00000000-0000-0000-0000-000000000100")]
    public void The_ordinal_text_order_of_a_uuid_equals_its_big_endian_byte_order_which_is_Postgres_uuid_order(string first, string second)
    {
        var a = Guid.Parse(first);
        var b = Guid.Parse(second);

        var byText = Math.Sign(string.CompareOrdinal(a.ToString("D"), b.ToString("D")));
        var byBytes = Math.Sign(a.ToByteArray(bigEndian: true).AsSpan().SequenceCompareTo(b.ToByteArray(bigEndian: true)));

        byText.Should().Be(byBytes);
        byText.Should().NotBe(0);
    }

    [Fact]
    public void The_little_endian_byte_order_of_ToByteArray_is_not_Postgres_uuid_order_so_it_must_not_be_the_comparison()
    {
        var a = Guid.Parse("00000001-0000-0000-0000-000000000000");
        var b = Guid.Parse("01000000-0000-0000-0000-000000000000");

        var byText = Math.Sign(string.CompareOrdinal(a.ToString("D"), b.ToString("D")));
        var littleEndian = Math.Sign(a.ToByteArray().AsSpan().SequenceCompareTo(b.ToByteArray()));

        littleEndian.Should().Be(-byText, "the in-memory byte order disagrees with the database's for this pair");
    }
}
