using System.Reflection;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #413, R-P22 (ADR-0028 decision 5 c) and G2 R-413-12 (with the G4 clarification of 2026-12-12): in the Ledger the
/// caller's person id is read by exactly the pinned types, among them <c>CreateTransactionHandler</c>,
/// <c>EditTransactionHandler</c>, <c>UndoTransactionDeleteHandler</c>, <c>TransactionQueries</c> and, from #463,
/// <c>SetFavouriteHandler</c> and <c>CategoryQueries</c> (each with its compiler-generated closures and state machines), and <c>LedgerTransaction.Record</c> and <c>Edit</c>, the only members that set the creator and the editor, are
/// called only by the first two. A delete or an extension has no business with the person id, so a reader shaped like
/// <c>DeleteTransactionHandler</c> or <c>ExtendTransactionUndoHandler</c> is a failure. The scan is the repository's reader
/// model (<see cref="MemberReaderRule"/>); the red fixtures are in-memory assemblies naming the real members. The truth
/// table, the setters and the "no person id in a contract type" half are <c>LedgerActorViewTests</c> in the Ledger test
/// project.
/// </summary>
[Trait("Category", "Architecture")]
public class LedgerActorReaderRuleTests
{
    private const string LedgerAssembly = "Decisya.Modules.Ledger";
    private const string Application = "Decisya.Modules.Ledger.Application.";
    private const string TransactionType = "Decisya.Modules.Ledger.Domain.LedgerTransaction";
    private const string CallerType = "Decisya.SharedKernel.Tenancy.ICurrentCaller";

    private static readonly string LedgerPath = typeof(Decisya.Modules.Ledger.LedgerModule).Assembly.Location;

    private static readonly MemberTarget[] PersonIdGetter = [new(CallerType, "get_PersonId")];

    // Issue #394 (R-394-5): RecordAdjustment and EditAdjustment join Record and Edit; the first two stay at indexes 0 and 1.
    private static readonly MemberTarget[] ActorSetters =
    [
        new(TransactionType, "Record"), new(TransactionType, "Edit"),
        new(TransactionType, "RecordAdjustment"), new(TransactionType, "EditAdjustment"),
    ];

    private static readonly HashSet<string> CallerReaders = KeysOf(
        [
            "CreateTransactionHandler", "EditTransactionHandler", "UndoTransactionDeleteHandler", "TransactionQueries",
            "CreateBalanceAdjustmentHandler",
            // Issue #463 (R-463-3): the caller's own mark, to write it and to read the flag.
            "SetFavouriteHandler", "CategoryQueries",
        ]);

    private static readonly HashSet<string> SetterReaders = KeysOf(
        ["CreateTransactionHandler", "EditTransactionHandler", "CreateBalanceAdjustmentHandler"]);

    private static HashSet<string> KeysOf(IEnumerable<string> types) =>
        [.. types.Select(t => MemberReaderRule.Key(LedgerAssembly, Application + t))];

    private static IReadOnlySet<string> ReadersInLedger(IReadOnlyCollection<MemberTarget> targets) =>
        MemberReaderRule.OverPaths([LedgerPath], assemblies => MemberReaderRule.ReadersOf(assemblies, targets));

    private static MethodInfo CallerPersonIdGetter() => typeof(ICurrentCaller).GetProperty(nameof(ICurrentCaller.PersonId))!.GetMethod!;

    private static MethodInfo TransactionMember(string name) =>
        typeof(Decisya.Modules.Ledger.LedgerModule).Assembly.GetType(TransactionType, throwOnError: true)!.GetMethod(name)!;

    // ---- the real Ledger ----

    [Fact]
    public void ICurrentCaller_PersonId_is_read_in_the_Ledger_by_exactly_the_seven_pinned_types()
    {
        var readers = ReadersInLedger(PersonIdGetter);

        readers.Should().BeEquivalentTo(CallerReaders, "each pinned reader still reads, or its entry is stale; and nothing else reads");
    }

    [Fact]
    public void LedgerTransaction_Record_Edit_and_the_two_adjustment_members_are_called_only_by_the_create_edit_and_set_balance_handlers()
    {
        var readers = ReadersInLedger(ActorSetters);

        readers.Should().BeEquivalentTo(SetterReaders);
        ReadersInLedger([ActorSetters[0]]).Should().BeEquivalentTo(KeysOf(["CreateTransactionHandler"]), "only a new transaction is recorded");
        ReadersInLedger([ActorSetters[1]]).Should().BeEquivalentTo(KeysOf(["EditTransactionHandler"]), "only an edit sets the editor");
        ReadersInLedger([ActorSetters[2]]).Should().BeEquivalentTo(KeysOf(["CreateBalanceAdjustmentHandler"]));
        ReadersInLedger([ActorSetters[3]]).Should().BeEquivalentTo(KeysOf(["EditTransactionHandler"]));
    }

    [Fact]
    public void The_delete_and_the_extension_handlers_never_read_the_person_id_or_set_an_actor()
    {
        var readers = ReadersInLedger([.. PersonIdGetter, .. ActorSetters]);

        readers.Should().NotContain(KeysOf(["DeleteTransactionHandler", "ExtendTransactionUndoHandler"]));
    }

    /// <summary>Issue #463, R-463-3: only the favourite handler creates a mark, so only it can name whose mark it is.</summary>
    [Theory]
    [InlineData("ForCategory")]
    [InlineData("ForSubcategory")]
    public void A_favourite_is_created_by_the_favourite_handler_only(string factory)
    {
        ReadersInLedger([new("Decisya.Modules.Ledger.Domain.CategoryFavourite", factory)])
            .Should().BeEquivalentTo(KeysOf(["SetFavouriteHandler"]));
    }

    // ---- red and green fixtures ----

    [Theory]
    [InlineData("DeleteTransactionHandler")]
    [InlineData("ExtendTransactionUndoHandler")]
    [InlineData("TransactionMapper")]
    [InlineData("ActorView")]
    [InlineData("RenameAccountHandler")]
    [InlineData("RenameCategoryHandler")]
    [InlineData("MoveSubcategoryHandler")]
    [InlineData("CategoryMapper")]
    [InlineData("CategoryRemoval")]
    public void Red_a_Ledger_type_other_than_the_pinned_ones_that_reads_the_person_id_is_reported(string type)
    {
        using var reader = SyntheticAssembly.Referencing(LedgerAssembly, Application + type, CallerPersonIdGetter());

        var failures = MemberReaderRule.Evaluate([reader], PersonIdGetter, CallerReaders);

        failures.Should().ContainSingle().Which.Should().Contain(type);
    }

    [Theory]
    [InlineData("Record")]
    [InlineData("Edit")]
    public void Red_a_delete_shaped_caller_of_Record_or_Edit_is_reported(string member)
    {
        using var reader = SyntheticAssembly.Referencing(LedgerAssembly, Application + "DeleteTransactionHandler", TransactionMember(member));

        var failures = MemberReaderRule.Evaluate([reader], ActorSetters, SetterReaders);

        failures.Should().ContainSingle().Which.Should().Contain("DeleteTransactionHandler");
    }

    [Fact]
    public void Red_an_edit_shaped_caller_of_Record_is_not_the_create_handler_but_is_still_allowed_by_the_pair_rule()
    {
        // The pair rule allows both handlers for both members; the exact per-member sets above are what pin each one.
        using var reader = SyntheticAssembly.Referencing(LedgerAssembly, Application + "EditTransactionHandler", TransactionMember("Record"));

        MemberReaderRule.Evaluate([reader], ActorSetters, SetterReaders).Should().BeEmpty();
        MemberReaderRule.ReadersOf([reader], [ActorSetters[0]]).Should().NotContain(KeysOf(["CreateTransactionHandler"]));
    }

    [Theory]
    [InlineData("CreateTransactionHandler")]
    [InlineData("EditTransactionHandler")]
    [InlineData("UndoTransactionDeleteHandler")]
    [InlineData("TransactionQueries")]
    public void Green_the_same_reference_from_a_pinned_reader_passes(string type)
    {
        using var reader = SyntheticAssembly.Referencing(LedgerAssembly, Application + type, CallerPersonIdGetter());

        MemberReaderRule.Evaluate([reader], PersonIdGetter, CallerReaders).Should().BeEmpty();
    }

    [Fact]
    public void Red_a_same_named_type_in_another_assembly_is_never_exempt()
    {
        using var reader = SyntheticAssembly.Referencing(
            "Decisya.Modules.Other", Application + "CreateTransactionHandler", CallerPersonIdGetter());

        MemberReaderRule.Evaluate([reader], PersonIdGetter, CallerReaders).Should().ContainSingle();
    }
}
