using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G1 A17 and Story 3 "An adjustment can be edited, deleted and undone, and keeps its kind", G2 D4 and D7, G3 M394-03 (b) and (d), as
/// the real <c>decisya_ledger</c> role on a migrated Postgres 18 database: the kind is fixed for life. The ordinary edit on an adjustment and the
/// adjustment edit on an ordinary transaction are each refused as <c>transaction_kind_mismatch</c> with nothing changed (and not as a 500 on a
/// missing payee); the kind check comes directly after the version check; an edit, a move to another account and currency, a delete, ten
/// extensions, an undo and a second delete keep <c>kind = balanceAdjustment</c>, <c>payee = null</c> and <c>note = null</c>, each with one #413
/// audit record holding the transaction id only; no write creates a payee. Test names follow the Gherkin scenario titles.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerAdjustmentKindLifecycleTests(PostgresFixture pg)
{
    private static readonly LocalDate Day = new(2026, 12, 10);
    private static readonly LocalDate ServerToday = new(2026, 12, 12);

    private static TxInput Ordinary(Guid account, long minor = 5000, string payee = "Shop") =>
        new(account, Day, minor, TransactionDirection.Spending, "EUR", payee);

    private sealed record Snapshot(List<StoredTx> Stored, List<string> Payees, int Audit, long Balance);

    private static async Task<Snapshot> TakeAsync(LedgerHarness h, Guid account, CancellationToken ct) => new(
        await h.StoredTransactionsAsync(ct),
        await h.StoredPayeesAsync(ct),
        (await h.AuditRowsOfAsync(Space, ct)).Count,
        await h.BalanceOfAsync(Space, account, ct));

    // ---- one edit route per kind ----

    [Fact]
    public async Task The_ordinary_edit_route_on_an_adjustment_is_refused_and_nothing_changes()
    {
        // A17, D4, M394-03 (b): 409 transaction_kind_mismatch, not a 500; no payee is created, the row, the balance and the audit are unchanged.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var adjustment = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct)).Transaction;
        var before = await TakeAsync(h, account, ct);

        var result = await h.EditTransactionAsync(Space, adjustment.Id, adjustment.VersionOf(), Ordinary(account, 5000, "Spy"), ct);

        result.Outcome.Should().Be(TransactionOutcome.TransactionKindMismatch);
        result.Transaction.Should().BeNull();
        (await TakeAsync(h, account, ct)).Should().BeEquivalentTo(before, "the payee 'Spy' was not created and the row is untouched");
        (await h.GetTransactionAsync(Space, adjustment.Id, ct))!.Kind.Should().Be(TransactionKinds.BalanceAdjustment);
    }

    [Fact]
    public async Task The_adjustment_edit_route_on_an_ordinary_transaction_is_refused_so_it_cannot_become_an_adjustment()
    {
        // A17: an ordinary transaction can never become an adjustment: the kind and the payee stay.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var ordinary = await h.AddOkAsync(Space, Ordinary(account, 4550), ct);
        var before = await TakeAsync(h, account, ct);

        var result = await h.EditAdjustmentAsync(Space, ordinary.Id, ordinary.VersionOf(), Ordinary(account, 6000), ct);

        result.Outcome.Should().Be(TransactionOutcome.TransactionKindMismatch);
        (await TakeAsync(h, account, ct)).Should().BeEquivalentTo(before);
        var read = (await h.GetTransactionAsync(Space, ordinary.Id, ct))!;
        read.Kind.Should().Be(TransactionKinds.Ordinary);
        read.Payee.Should().Be("Shop");
        (await h.StoredTransactionsAsync(ct)).Single().PayeeId.Should().NotBeNull();
    }

    [Theory]
    [InlineData("the ordinary route on an adjustment")]
    [InlineData("the adjustment route on an ordinary transaction")]
    public async Task The_kind_check_comes_directly_after_the_version_check(string route)
    {
        // M394-03 (b): a stale version is answered as transaction_changed on either wrong route; the current version is answered as the mismatch.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var onAdjustment = route == "the ordinary route on an adjustment";
        var target = onAdjustment
            ? (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct)).Transaction
            : await h.AddOkAsync(Space, Ordinary(account, 4550), ct);

        async Task<TransactionOutcome> EditAsync(long version) => onAdjustment
            ? (await h.EditTransactionAsync(Space, target.Id, version, Ordinary(account, 5000), ct)).Outcome
            : (await h.EditAdjustmentAsync(Space, target.Id, version, Ordinary(account, 5000), ct)).Outcome;

        (await EditAsync(target.VersionOf() + 1)).Should().Be(TransactionOutcome.TransactionChanged);
        (await EditAsync(target.VersionOf())).Should().Be(TransactionOutcome.TransactionKindMismatch);
    }

    [Fact]
    public async Task A_pending_adjustment_is_not_found_on_the_adjustment_edit()
    {
        // M394-01 (a): a pending id is the same not-found as a missing one on the adjustment edit.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var adjustment = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct)).Transaction;
        (await h.DeleteTransactionAsync(Space, adjustment.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var pending = await h.EditAdjustmentAsync(Space, adjustment.Id, adjustment.VersionOf(), Ordinary(account, 5000), ct);
        var missing = await h.EditAdjustmentAsync(Space, Guid.CreateVersion7(), 1, Ordinary(account, 5000), ct);

        pending.Outcome.Should().Be(TransactionOutcome.NotFound);
        pending.Should().Be(missing);
    }

    // ---- the edit itself ----

    [Fact]
    public async Task An_adjustment_edit_changes_the_amount_direction_and_date_and_keeps_its_kind()
    {
        // A17: an edit may change amount, direction, date and account; the kind, the null payee and the null note stay; the editor and the version move.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var account = await h.OpenAccountAsync(Space, ct);
        var adjustment = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct, PersonA)).Transaction;
        var payeesBefore = await h.StoredPayeesAsync(ct);

        var result = await h.EditAdjustmentAsync(
            Space, adjustment.Id, adjustment.VersionOf(), new TxInput(account, Day, 5000, TransactionDirection.Spending), ct, PersonB);

        result.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var edited = result.Transaction!;
        edited.Kind.Should().Be(TransactionKinds.BalanceAdjustment);
        edited.Payee.Should().BeNull();
        edited.Note.Should().BeNull();
        edited.Direction.Should().Be(TransactionDirections.Spending);
        edited.Amount.AmountMinor.Should().Be(5000);
        edited.Date.Should().Be("2026-12-10");
        edited.CreatedBy.Should().Be("member", "PersonA created it, PersonB reads");
        edited.LastEditedBy.Should().Be("you");
        edited.Version.Should().Be("2");
        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.Kind.Should().Be("balance_adjustment");
        stored.PayeeId.Should().BeNull();
        stored.Note.Should().BeNull();
        stored.AmountMinor.Should().Be(-5000);
        stored.CreatedBy.Should().Be(PersonA.Value);
        stored.LastEditedBy.Should().Be(PersonB.Value);
        (await h.StoredPayeesAsync(ct)).Should().Equal(payeesBefore, "no payee row is created by an adjustment edit");
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95000);
    }

    [Fact]
    public async Task An_adjustment_edit_that_changes_nothing_is_refused()
    {
        // D7: the comparison of two null payees and two empty notes reads equal, so an edit to the stored values changes nothing.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var adjustment = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct)).Transaction;
        var before = await TakeAsync(h, account, ct);

        var result = await h.EditAdjustmentAsync(
            Space, adjustment.Id, adjustment.VersionOf(), new TxInput(account, ServerToday, 20000, TransactionDirection.Income), ct);

        result.Outcome.Should().Be(TransactionOutcome.TransactionUnchanged);
        (await TakeAsync(h, account, ct)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task A_stale_version_of_an_adjustment_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var adjustment = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct)).Transaction;
        var before = await TakeAsync(h, account, ct);

        var result = await h.EditAdjustmentAsync(Space, adjustment.Id, adjustment.VersionOf() + 1, Ordinary(account, 5000), ct);

        result.Outcome.Should().Be(TransactionOutcome.TransactionChanged);
        (await TakeAsync(h, account, ct)).Should().BeEquivalentTo(before);
    }

    // ---- the whole life of an adjustment ----

    [Fact]
    public async Task An_adjustment_keeps_its_kind_through_an_edit_a_move_a_delete_ten_extensions_an_undo_and_a_second_delete()
    {
        // A17, A18, M394-03 (b) and (d): no write path assumes a payee; every read after each step is a 2xx with kind balanceAdjustment, payee null, note null;
        // each successful write has one #413 audit record with the transaction id only.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var eur = await h.OpenAccountAsync(Space, ct, "Everyday");
        var jpy = await h.OpenAccountAsync(Space, ct, "Yen", "JPY", 500000);
        var adjustment = (await h.SetBalanceOkAsync(Space, eur, 120000, 100000, ct, PersonA)).Transaction;
        var payeesBefore = await h.StoredPayeesAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var edited = await h.EditAdjustmentAsync(
            Space, adjustment.Id, adjustment.VersionOf(), new TxInput(eur, Day, 5000, TransactionDirection.Income), ct, PersonA);
        edited.Outcome.Should().Be(TransactionOutcome.Succeeded);
        AssertAdjustment(edited.Transaction!);

        var moved = await h.EditAdjustmentAsync(
            Space, adjustment.Id, edited.Transaction!.VersionOf(), new TxInput(jpy, Day, 3000, TransactionDirection.Income, "JPY"), ct, PersonA);
        moved.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var movedTransaction = moved.Transaction!;
        AssertAdjustment(movedTransaction);
        movedTransaction.AccountId.Should().Be(jpy);
        movedTransaction.Amount.Currency.Should().Be("JPY", "a move takes the destination's currency, the amount is re-entered");

        (await h.DeleteTransactionAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        for (var i = 0; i < 10; i++)
        {
            h.Clock.Advance(Duration.FromSeconds(1));
            (await h.ExtendUndoAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded, $"extension {i + 1}");
        }

        var undone = await h.UndoDeleteAsync(Space, adjustment.Id, ct, PersonA);
        undone.Outcome.Should().Be(TransactionOutcome.Succeeded);
        AssertAdjustment(undone.Transaction!);

        AssertAdjustment((await h.GetTransactionAsync(Space, adjustment.Id, ct, PersonA))!);
        var line = (await h.ListAllAsync(Space, jpy, ct)).Single();
        line.Id.Should().Be(adjustment.Id);
        line.Kind.Should().Be(TransactionKinds.BalanceAdjustment);
        line.Payee.Should().BeNull();
        line.Note.Should().BeNull();

        (await h.DeleteTransactionAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.Kind.Should().Be("balance_adjustment");
        stored.PayeeId.Should().BeNull();
        stored.Note.Should().BeNull();
        (await h.StoredPayeesAsync(ct)).Should().Equal(payeesBefore, "no write of an adjustment creates a payee");

        var rows = (await h.AuditRowsOfAsync(Space, ct)).Skip(auditBefore).ToList();
        List<string> expectedActions =
        [
            "ledger.transaction.update",
            "ledger.transaction.update",
            "ledger.transaction.delete",
            .. Enumerable.Repeat("ledger.transaction.undo_extend", 10),
            "ledger.transaction.undo",
            "ledger.transaction.delete",
        ];
        rows.Select(r => r.Action).Should().Equal(expectedActions);
        rows.Should().OnlyContain(r => r.SubjectId == adjustment.Id, "the subject is the transaction id only");
    }

    private static void AssertAdjustment(TransactionDto transaction)
    {
        transaction.Kind.Should().Be(TransactionKinds.BalanceAdjustment);
        transaction.Payee.Should().BeNull();
        transaction.Note.Should().BeNull();
    }

    [Fact]
    public async Task An_expired_deleted_adjustment_is_purged_by_the_next_write_of_its_account_without_a_payee_error()
    {
        // M394-03 (d): the purge of a deleted row whose payee is null is not a 5xx.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var first = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct)).Transaction;
        (await h.DeleteTransactionAsync(Space, first.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(61));

        var second = await h.SetBalanceOkAsync(Space, account, 130000, 100000, ct);

        var stored = await h.StoredTransactionsAsync(ct);
        stored.Should().NotContain(t => t.Id == first.Id, "the expired deletion is purged");
        stored.Should().ContainSingle().Which.Id.Should().Be(second.Transaction.Id);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(130000);
    }

    [Fact]
    public async Task The_register_reads_an_adjustment_and_an_ordinary_line_side_by_side_with_their_own_payee_and_kind()
    {
        // D9, M394-03 (d): a register with both kinds is one 2xx; kind and payee are per line; nothing is shared through the payee subquery.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var ordinary = await h.AddOkAsync(Space, new TxInput(account, Day, 4550, TransactionDirection.Spending, "EUR", "Shop", "a note"), ct);
        var adjustment = (await h.SetBalanceOkAsync(Space, account, 120000, 95450, ct)).Transaction;

        var items = await h.ListAllAsync(Space, account, ct, 10);

        items.Should().HaveCount(2);
        var ordinaryLine = items.Single(i => i.Id == ordinary.Id);
        ordinaryLine.Kind.Should().Be(TransactionKinds.Ordinary);
        ordinaryLine.Payee.Should().Be("Shop");
        ordinaryLine.Note.Should().Be("a note");
        var adjustmentLine = items.Single(i => i.Id == adjustment.Id);
        adjustmentLine.Kind.Should().Be(TransactionKinds.BalanceAdjustment);
        adjustmentLine.Payee.Should().BeNull();
        adjustmentLine.Note.Should().BeNull();
    }
}
