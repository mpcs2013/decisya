using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using NodaTime;
using NodaTime.Text;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Story 3b and its Story 7 fault half (NFR-98; G3 M413-03 (b)) at the handler level, as the real
/// <c>decisya_ledger</c> role on a migrated Postgres 18 database: an edit moves a transaction to another account of the
/// same space, also in another currency (the destination supplies the currency, the amount is edited in the same
/// request, no conversion); both balances change atomically, <c>currencyLocked</c> follows both accounts, a move to the
/// same account is no move, and a failure leaves no half-move. Test names follow the Gherkin scenario titles. The
/// parallel opposite moves are in <c>LedgerTransactionParallelTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerTransactionMoveTests(PostgresFixture pg)
{
    private static readonly LocalDate SpendingDay = new(2026, 12, 10);

    private static TxInput Tx(Guid account, long minor = 4550, string currency = "EUR", LocalDate? date = null, string payee = "Shop") =>
        new(account, date ?? SpendingDay, minor, TransactionDirection.Spending, currency, payee, "n");

    private static async Task<(Guid Everyday, Guid Savings)> EurPairAsync(LedgerHarness h, CancellationToken ct) =>
        (await h.OpenAccountAsync(Space, ct, "Everyday", "EUR", 100000),
         await h.OpenAccountAsync(Space, ct, "Savings", "EUR", 20000));

    private static async Task<(Guid Everyday, Guid Yen)> EurYenPairAsync(LedgerHarness h, CancellationToken ct) =>
        (await h.OpenAccountAsync(Space, ct, "Everyday", "EUR", 100000),
         await h.OpenAccountAsync(Space, ct, "Yen", "JPY", 200000));

    [Fact]
    public async Task A_move_to_an_account_of_the_same_currency_updates_both_balances_at_once()
    {
        // Story 3b scenario 1; NFR-98; R-413-12 (id and creator kept, last editor updated); M413-04 (b) (one audit record for a move).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var (everyday, savings) = await EurPairAsync(h, ct);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct, PersonA);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(95450);
        (await h.BalanceOfAsync(Space, savings, ct)).Should().Be(20000);
        var auditBefore = await h.AuditActionsAsync(Space, ct);

        var moved = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(savings), ct, PersonB);

        moved.Outcome.Should().Be(TransactionOutcome.Succeeded);
        moved.Transaction!.Id.Should().Be(added.Id);
        moved.Transaction.AccountId.Should().Be(savings);
        moved.Transaction.CreatedBy.Should().Be("member");
        moved.Transaction.LastEditedBy.Should().Be("you");
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(100000);
        (await h.BalanceOfAsync(Space, savings, ct)).Should().Be(15450);
        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.AccountId.Should().Be(savings);
        stored.CreatedBy.Should().Be(PersonA.Value);
        stored.LastEditedBy.Should().Be(PersonB.Value);
        (await h.AuditActionsAsync(Space, ct)).Skip(auditBefore.Count).Should().Equal("ledger.transaction.update");
    }

    [Fact]
    public async Task A_move_whose_amount_currency_is_not_the_destinations_is_refused()
    {
        // Story 3b "A move whose amount currency is not the destination's is refused" (Q-2 B): nothing changes.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, yen) = await EurYenPairAsync(h, ct);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct);
        var before = await h.StoredTransactionsAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var refused = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(yen, 5000, "EUR"), ct);

        refused.Outcome.Should().Be(TransactionOutcome.CurrencyMismatch);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(95450);
        (await h.BalanceOfAsync(Space, yen, ct)).Should().Be(200000);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task A_move_to_an_account_in_another_currency_takes_that_currency_with_no_conversion()
    {
        // Story 3b: the destination supplies the currency and the amount is edited in the same request; the stored currency follows.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, yen) = await EurYenPairAsync(h, ct);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct);

        var moved = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(yen, 5000, "JPY"), ct);

        moved.Outcome.Should().Be(TransactionOutcome.Succeeded);
        moved.Transaction!.Amount.AmountMinor.Should().Be(5000);
        moved.Transaction.Amount.Currency.Should().Be("JPY");
        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.AccountId.Should().Be(yen);
        stored.Currency.Should().Be("JPY");
        stored.AmountMinor.Should().Be(-5000);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(100000, "the source no longer counts the 4550");
        (await h.BalanceOfAsync(Space, yen, ct)).Should().Be(195000, "the destination counts 5000 as a spending");
    }

    [Fact]
    public async Task The_amount_is_not_converted_when_it_is_not_edited()
    {
        // Story 3b: the number is kept, the currency is the destination's.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, yen) = await EurYenPairAsync(h, ct);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct);

        var moved = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(yen, 4550, "JPY"), ct);

        moved.Outcome.Should().Be(TransactionOutcome.Succeeded);
        moved.Transaction!.Amount.AmountMinor.Should().Be(4550);
        moved.Transaction.Amount.Currency.Should().Be("JPY");
        (await h.BalanceOfAsync(Space, yen, ct)).Should().Be(195450);
    }

    [Theory]
    [InlineData("2026-11-30", 20000L, 100000L)]
    [InlineData("2026-12-01", 15450L, 100000L)]
    [InlineData("2026-12-10", 15450L, 100000L)]
    public async Task The_destinations_opening_anchor_applies_after_the_move(string date, long savingsAfter, long everydayAfter)
    {
        // Story 3b outline: history there does not change the destination; on or after its anchor it falls by 4550.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, savings) = await EurPairAsync(h, ct);
        var day = LocalDatePattern.Iso.Parse(date).Value;
        var added = await h.AddOkAsync(Space, Tx(everyday, date: day), ct);

        var moved = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(savings, date: day), ct);

        moved.Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.BalanceOfAsync(Space, savings, ct)).Should().Be(savingsAfter);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(everydayAfter);
        (await h.ExpectedBalanceAsync(savings, ct)).Should().Be(savingsAfter);
    }

    [Fact]
    public async Task A_move_can_take_a_transaction_from_counting_to_history_and_back()
    {
        // Story 3b: a spending dated 2026-11-30 is history on an anchor of 2026-12-01 and counts on an anchor of 2026-11-01.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var everyday = await h.OpenAccountAsync(Space, ct, "Everyday", "EUR", 100000, Anchor);
        var earlier = await h.OpenAccountAsync(Space, ct, "Earlier", "EUR", 20000, new LocalDate(2026, 11, 1));
        var added = await h.AddOkAsync(Space, Tx(everyday, date: new LocalDate(2026, 11, 30)), ct);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(100000, "history on the source");

        var there = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(earlier, date: new LocalDate(2026, 11, 30)), ct);

        there.Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(100000, "the source balance is unchanged");
        (await h.BalanceOfAsync(Space, earlier, ct)).Should().Be(15450, "the destination counts it");

        var back = await h.EditTransactionAsync(Space, added.Id, there.Transaction!.VersionOf(), Tx(everyday, date: new LocalDate(2026, 11, 30)), ct);

        back.Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(100000);
        (await h.BalanceOfAsync(Space, earlier, ct)).Should().Be(20000);
    }

    [Fact]
    public async Task A_move_that_is_also_an_edit_of_other_fields_is_one_edit()
    {
        // Story 3b: one audit record and one version step for a move with a new date and payee (M413-04 (b)).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, savings) = await EurPairAsync(h, ct);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct, PersonA);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var moved = await h.EditTransactionAsync(
            Space, added.Id, added.VersionOf(), Tx(savings, date: new LocalDate(2026, 12, 11), payee: "Bakery"), ct, PersonB);

        moved.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var movedTransaction = moved.Transaction!;
        movedTransaction.VersionOf().Should().Be(added.VersionOf() + 1);
        movedTransaction.Date.Should().Be("2026-12-11");
        movedTransaction.Payee.Should().Be("Bakery");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore + 1);
        (await h.StoredTransactionsAsync(ct)).Single().LastEditedBy.Should().Be(PersonB.Value);
    }

    [Fact]
    public async Task A_move_to_the_same_account_is_no_move()
    {
        // Story 3b: the transaction's own account and nothing else changed is transaction_unchanged.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, _) = await EurPairAsync(h, ct);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct);
        var before = await h.StoredTransactionsAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var result = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(everyday), ct);

        result.Outcome.Should().Be(TransactionOutcome.TransactionUnchanged);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task A_move_to_another_spaces_or_a_missing_account_is_refused()
    {
        // Story 3b and M413-01 (a), (b): the generic not-found, also when the body would be a currency mismatch; nothing changes in either space.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, _) = await EurPairAsync(h, ct);
        var foreignYen = await h.OpenAccountAsync(OtherSpace, ct, "Yen", "JPY", 200000);
        var foreignEur = await h.OpenAccountAsync(OtherSpace, ct, "Euro", "EUR", 50000);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct);
        var storedBefore = await h.StoredTransactionsAsync(ct);
        var auditA = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var auditB = (await h.AuditRowsOfAsync(OtherSpace, ct)).Count;

        var toForeignSame = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(foreignEur), ct);
        var toForeignOther = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(foreignYen, 5000, "EUR"), ct);
        var toMissing = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(Guid.CreateVersion7()), ct);

        toForeignSame.Outcome.Should().Be(TransactionOutcome.NotFound);
        toForeignOther.Outcome.Should().Be(TransactionOutcome.NotFound, "no currency_mismatch for a foreign account");
        toMissing.Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(95450);
        (await h.BalanceOfAsync(OtherSpace, foreignEur, ct)).Should().Be(50000);
        (await h.BalanceOfAsync(OtherSpace, foreignYen, ct)).Should().Be(200000);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditA);
        (await h.AuditRowsOfAsync(OtherSpace, ct)).Should().HaveCount(auditB);
    }

    [Fact]
    public async Task A_move_that_would_leave_the_destinations_balance_range_is_refused()
    {
        // Story 3b "A move that would leave the destination's balance range is refused": both balances unchanged.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var everyday = await h.OpenAccountAsync(Space, ct, "Everyday", "EUR", 100000);
        var full = await h.OpenAccountAsync(Space, ct, "Full", "EUR", 9_007_199_254_740_000);
        var added = await h.AddOkAsync(Space, new TxInput(everyday, SpendingDay, 2000, TransactionDirection.Income), ct);
        var before = await h.StoredTransactionsAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var refused = await h.EditTransactionAsync(
            Space, added.Id, added.VersionOf(), new TxInput(full, SpendingDay, 2000, TransactionDirection.Income), ct);

        refused.Outcome.Should().Be(TransactionOutcome.BalanceOutOfRange);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(102000);
        (await h.BalanceOfAsync(Space, full, ct)).Should().Be(9_007_199_254_740_000);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task Both_accounts_lock()
    {
        // Story 3b "Both accounts lock": the destination reads currencyLocked; the source only while it still holds a transaction,
        // live or in its undo window; an empty source can change its currency again.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (everyday, savings) = await EurPairAsync(h, ct);
        var moving = await h.AddOkAsync(Space, Tx(everyday), ct);
        var staying = await h.AddOkAsync(Space, Tx(everyday, 300), ct);

        (await h.EditTransactionAsync(Space, moving.Id, moving.VersionOf(), Tx(savings), ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        (await h.GetAccountAsync(Space, savings, ct))!.CurrencyLocked.Should().BeTrue("the destination holds the moved transaction");
        (await h.GetAccountAsync(Space, everyday, ct))!.CurrencyLocked.Should().BeTrue("the source still holds another transaction");

        // The other transaction in its undo window still locks the source.
        (await h.DeleteTransactionAsync(Space, staying.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.GetAccountAsync(Space, everyday, ct))!.CurrencyLocked.Should().BeTrue("a pending deletion still counts");
        (await h.ChangeCurrencyAsync(Space, everyday, "JPY", 700, ct)).Outcome.Should().Be(LedgerOutcome.CurrencyLocked);

        // After its final deadline the source is empty and can change its currency again.
        h.Clock.Advance(Duration.FromSeconds(60));
        (await h.GetAccountAsync(Space, everyday, ct))!.CurrencyLocked.Should().BeFalse();
        (await h.ChangeCurrencyAsync(Space, everyday, "JPY", 700, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
    }

    [Theory]
    [InlineData("the audit write")]
    [InlineData("the destination write")]
    [InlineData("the commit")]
    public async Task Failure_leaves_nothing_half_moved(string failing)
    {
        // Story 3b "Failure leaves nothing half moved" and Story 7 "A failure leaves nothing half done"; M413-04 (b).
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        var save = new ThrowOnSaveInterceptor(armed: false);
        var commit = new ThrowOnCommitInterceptor(armed: false);
        await using var h = await StartAsync(
            pg, ct, LedgerFaults.All(LedgerFaults.Decorate(inner => gate.Wrap(inner)), LedgerFaults.Intercept(save, commit)));
        var (everyday, savings) = await EurPairAsync(h, ct);
        var added = await h.AddOkAsync(Space, Tx(everyday), ct);
        var before = await h.StoredTransactionsAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        switch (failing)
        {
            case "the audit write":
                gate.Armed = true;
                break;
            case "the destination write":
                save.Armed = true;
                break;
            default:
                commit.Armed = true;
                break;
        }

        var act = () => h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(savings), ct);

        await act.Should().ThrowAsync<InjectedFaultException>();
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before, "the transaction is still on its source account");
        (await h.BalanceOfAsync(Space, everyday, ct)).Should().Be(95450);
        (await h.BalanceOfAsync(Space, savings, ct)).Should().Be(20000);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }
}
