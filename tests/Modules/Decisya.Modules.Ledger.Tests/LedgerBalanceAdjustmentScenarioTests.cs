using System.Globalization;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G1 Stories 3 and 5 (the API rules of the set-balance write, <c>CreateBalanceAdjustmentHandler</c>) and G3
/// M394-02, as the real <c>decisya_ledger</c> role on a migrated Postgres 18 database: the server computes the difference
/// under the account lock, stores one adjustment of the kind "balance adjustment" with no payee and no note, dated by the
/// server (its date, or the opening date when that is later), and answers the account's balance, which equals the new
/// balance; a stale expected balance, an unchanged balance, a difference beyond one transaction and a balance range breach
/// are refused and store nothing; the counting rule is the register's. Test names follow the Gherkin scenario titles.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerBalanceAdjustmentScenarioTests(PostgresFixture pg)
{
    private const string TodayText = "2026-12-12";
    private const long Max = 9_007_199_254_740_991;
    private static readonly LocalDate Day = new(2026, 12, 10);
    private static readonly LocalDate ServerToday = new(2026, 12, 12);

    private static TxInput Tx(
        Guid account, long minor = 4550, string payee = "Shop", LocalDate? date = null,
        TransactionDirection direction = TransactionDirection.Spending) =>
        new(account, date ?? Day, minor, direction, "EUR", payee);

    /// <summary>Everything a refusal must leave as it was: the rows, the payees, the audit records, the balance and the account lock counter.</summary>
    private sealed record Snapshot(List<StoredTx> Stored, List<string> Payees, int Audit, long Balance, long LockVersion);

    private static async Task<Snapshot> TakeAsync(LedgerHarness h, Guid account, CancellationToken ct) => new(
        await h.StoredTransactionsAsync(ct),
        await h.StoredPayeesAsync(ct),
        (await h.AuditRowsOfAsync(Space, ct)).Count,
        await h.BalanceOfAsync(Space, account, ct),
        await h.LockVersionOfAsync(account, ct));

    // ---- Story 3: method 1, add an adjustment for the difference ----

    [Fact]
    public async Task The_balance_rises_by_an_income_adjustment()
    {
        // Story 3 scenario 1 (A5, A6, A16, EP-04#5): kind, direction, amount, date, no payee, no note, creator and editor, balance equals the new balance.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Tx(account), ct, PersonA);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95450);
        var payeesBefore = await h.StoredPayeesAsync(ct);

        var answer = await h.SetBalanceOkAsync(Space, account, 120000, 95450, ct, PersonA);

        var transaction = answer.Transaction;
        transaction.AccountId.Should().Be(account);
        transaction.Kind.Should().Be(TransactionKinds.BalanceAdjustment);
        transaction.Direction.Should().Be(TransactionDirections.Income);
        transaction.Amount.AmountMinor.Should().Be(24550);
        transaction.Amount.Currency.Should().Be("EUR");
        transaction.Date.Should().Be(TodayText, "the server's date, not the browser's");
        transaction.Payee.Should().BeNull("an adjustment has no payee (A16)");
        transaction.Note.Should().BeNull();
        transaction.CreatedBy.Should().Be("you");
        transaction.LastEditedBy.Should().Be("you");
        transaction.Version.Should().Be("1");
        answer.Balance.AmountMinor.Should().Be(120000, "the answer's balance equals the new balance the caller sent");
        answer.Balance.Currency.Should().Be("EUR");
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(120000);

        var stored = (await h.StoredTransactionsAsync(ct)).Single(t => t.Id == transaction.Id);
        stored.Kind.Should().Be("balance_adjustment");
        stored.PayeeId.Should().BeNull();
        stored.Note.Should().BeNull();
        stored.AmountMinor.Should().Be(24550, "an income is stored positive");
        stored.CreatedBy.Should().Be(PersonA.Value);
        stored.LastEditedBy.Should().Be(PersonA.Value);
        (await h.StoredPayeesAsync(ct)).Should().Equal(payeesBefore, "an adjustment creates no payee row (A16)");

        var read = await h.GetTransactionAsync(Space, transaction.Id, ct, PersonA);
        read.Should().BeEquivalentTo(transaction, "the by-id read answers the same wire shape");

        var page = (await h.ListTransactionsAsync(Space, account, ct, by: PersonA))!;
        page.Balance.AmountMinor.Should().Be(120000);
        page.Items.Select(i => i.Kind).Should().Equal(TransactionKinds.BalanceAdjustment, TransactionKinds.Ordinary);
        var line = page.Items[0];
        line.Id.Should().Be(transaction.Id);
        line.Payee.Should().BeNull();
        line.Note.Should().BeNull();
        line.BalanceAfter.AmountMinor.Should().Be(120000, "no line is dated after it, so its balance after is the new balance");
        page.Items[1].Payee.Should().Be("Shop");
    }

    [Fact]
    public async Task The_balance_falls_by_a_spending_adjustment()
    {
        // Story 3 scenario 2.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Tx(account), ct);

        var answer = await h.SetBalanceOkAsync(Space, account, 50000, 95450, ct);

        answer.Transaction.Direction.Should().Be(TransactionDirections.Spending);
        answer.Transaction.Amount.AmountMinor.Should().Be(45450);
        answer.Balance.AmountMinor.Should().Be(50000);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(50000);
        (await h.StoredTransactionsAsync(ct)).Single(t => t.Id == answer.Transaction.Id).AmountMinor.Should().Be(-45450, "a spending is stored negative");
    }

    [Theory]
    [InlineData("JPY", 1000, 5000, 4000)]
    [InlineData("KWD", 1500, 12345, 10845)]
    public async Task The_adjustment_keeps_the_accounts_own_currency_and_exponent(string code, long before, long next, long minor)
    {
        // Story 3 outline "The adjustment keeps the account's own currency and exponent".
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, "Account", code, before);

        var result = await h.SetBalanceAsync(Space, account, next, before, ct, newCurrency: code, expectedCurrency: code);

        result.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var adjustment = result.Adjustment!;
        adjustment.Transaction.Amount.AmountMinor.Should().Be(minor);
        adjustment.Transaction.Amount.Currency.Should().Be(code);
        adjustment.Balance.AmountMinor.Should().Be(next);
        adjustment.Balance.Currency.Should().Be(code);
    }

    [Fact]
    public async Task A_negative_new_balance_is_allowed()
    {
        // Story 3 "A negative new balance is allowed": 95450 to -4550 is one spending of 100000.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Tx(account), ct);

        var answer = await h.SetBalanceOkAsync(Space, account, -4550, 95450, ct);

        answer.Transaction.Direction.Should().Be(TransactionDirections.Spending);
        answer.Transaction.Amount.AmountMinor.Should().Be(100000);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(-4550);
    }

    [Theory]
    [InlineData("the opening date is later than the server's date")]
    [InlineData("the opening date is the latest the limit allows")]
    [InlineData("the opening date is earlier than the server's date")]
    [InlineData("the account has no opening date")]
    public async Task The_adjustment_counts_toward_the_balance_whatever_the_opening_date(string situation)
    {
        // Story 3 "The adjustment counts toward the balance whatever the opening date" (A6, Q6 A), "An account with no opening date";
        // M394-02 (d): the date is max(the server's date, the opening date), so the row is never history.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        LocalDate? opening = situation switch
        {
            "the opening date is later than the server's date" => ServerToday.PlusDays(25),
            "the opening date is the latest the limit allows" => ServerToday.PlusDays(180),
            "the opening date is earlier than the server's date" => new LocalDate(2026, 12, 1),
            _ => null,
        };
        var expectedDate = opening is { } later && later > ServerToday ? later : ServerToday;
        long before = opening is null ? 0L : 100000L;
        long? openingMinor = opening is null ? null : before;
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: openingMinor, date: opening);

        var answer = await h.SetBalanceOkAsync(Space, account, before + 50000, before, ct);

        answer.Transaction.Date.Should().Be(expectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        answer.Balance.AmountMinor.Should().Be(before + 50000);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(before + 50000, "the adjustment moves the balance, it is not history");
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(await h.ExpectedBalanceAsync(account, ct));
    }

    [Fact]
    public async Task A_line_dated_after_the_adjustment_leaves_only_the_current_balance_equal_to_the_new_balance()
    {
        // G2 N-2: with a future-dated line the adjustment is not the first line and its balance after is the new balance minus the later lines.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var later = await h.AddOkAsync(Space, Tx(account, 1000, date: new LocalDate(2026, 12, 20), direction: TransactionDirection.Income), ct);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(101000);

        var answer = await h.SetBalanceOkAsync(Space, account, 120000, 101000, ct);

        var page = (await h.ListTransactionsAsync(Space, account, ct))!;
        page.Balance.AmountMinor.Should().Be(120000, "the current balance equals the new balance");
        page.Items[0].Id.Should().Be(later.Id);
        page.Items[0].BalanceAfter.AmountMinor.Should().Be(120000);
        page.Items[1].Id.Should().Be(answer.Transaction.Id);
        page.Items[1].BalanceAfter.AmountMinor.Should().Be(119000, "the new balance minus the later line");
    }

    [Fact]
    public async Task The_current_balance_is_the_registers_with_history_a_pending_deletion_and_a_future_dated_line()
    {
        // M394-02 (a): the expected balance is compared with the register's counting rule: a row before the opening date is history, a pending
        // deletion is not counted, a future-dated line is.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Tx(account, 700, date: new LocalDate(2026, 11, 20)), ct);
        var pending = await h.AddOkAsync(Space, Tx(account, 300, date: new LocalDate(2026, 12, 5)), ct);
        (await h.DeleteTransactionAsync(Space, pending.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        await h.AddOkAsync(Space, Tx(account, 2000, date: new LocalDate(2026, 12, 30), direction: TransactionDirection.Income), ct);
        var registerBalance = (await h.ListTransactionsAsync(Space, account, ct))!.Balance.AmountMinor;
        registerBalance.Should().Be(102000);

        (await h.SetBalanceAsync(Space, account, 110000, registerBalance - 300, ct)).Outcome
            .Should().Be(TransactionOutcome.BalanceChanged, "the pending deletion's amount is not part of the balance, so a view that counted it is stale");
        (await h.SetBalanceAsync(Space, account, 110000, registerBalance + 700, ct)).Outcome
            .Should().Be(TransactionOutcome.BalanceChanged, "the history row is not part of the balance either");

        var answer = await h.SetBalanceOkAsync(Space, account, 110000, registerBalance, ct);

        answer.Transaction.Amount.AmountMinor.Should().Be(8000);
        (await h.ListTransactionsAsync(Space, account, ct))!.Balance.AmountMinor.Should().Be(110000);
    }

    [Fact]
    public async Task Owner_and_member_both_can_adjust()
    {
        // Story 3 "Owner and member both can adjust" (Q4 A): the creator reads "member" to the other person, the audit actor is the member.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Tx(account), ct, PersonA);

        var answer = await h.SetBalanceOkAsync(Space, account, 120000, 95450, ct, PersonB);

        answer.Transaction.CreatedBy.Should().Be("you", "the member who made it sees 'you'");
        (await h.GetTransactionAsync(Space, answer.Transaction.Id, ct, PersonA))!.CreatedBy.Should().Be("member");
        (await h.AuditRowsOfAsync(Space, ct)).Single(r => r.SubjectId == answer.Transaction.Id).ActorPersonId.Should().Be(PersonB);
    }

    [Fact]
    public async Task Setting_a_balance_locks_the_account_like_any_transaction()
    {
        // Story 3 "Setting a balance locks the account like any transaction".
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeFalse();

        await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct);

        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeTrue();
        (await h.ChangeCurrencyAsync(Space, account, "JPY", 5000, ct)).Outcome.Should().Be(LedgerOutcome.CurrencyLocked);
        (await h.CorrectAsync(Space, account, "EUR", 90000, Anchor, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.DeleteAsync(Space, account, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
    }

    // ---- Story 5: the refusals store nothing ----

    [Theory]
    [InlineData("a stale expected balance")]
    [InlineData("a stale expected balance although the new balance equals the current one")]
    [InlineData("the new balance equals the current balance")]
    [InlineData("a new balance in another currency")]
    [InlineData("an expected balance in another currency")]
    [InlineData("an account that does not exist")]
    [InlineData("a caller without a resolved space")]
    public async Task A_refused_set_balance_stores_nothing(string refusal)
    {
        // Story 5: "A stale expected balance is refused" (Q3 B; checked first), "The new balance equals the current one" (Q8), invalid
        // currency, a missing account, no space (M394-02 (e)): no row, no payee, no audit record, no lock change.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Tx(account), ct);
        var before = await TakeAsync(h, account, ct);

        var (expected, result) = refusal switch
        {
            "a stale expected balance" =>
                (TransactionOutcome.BalanceChanged, await h.SetBalanceAsync(Space, account, 120000, 95449, ct)),
            "a stale expected balance although the new balance equals the current one" =>
                (TransactionOutcome.BalanceChanged, await h.SetBalanceAsync(Space, account, 95450, 95449, ct)),
            "the new balance equals the current balance" =>
                (TransactionOutcome.BalanceUnchanged, await h.SetBalanceAsync(Space, account, 95450, 95450, ct)),
            "a new balance in another currency" =>
                (TransactionOutcome.CurrencyMismatch, await h.SetBalanceAsync(Space, account, 120000, 95450, ct, newCurrency: "USD")),
            "an expected balance in another currency" =>
                (TransactionOutcome.CurrencyMismatch, await h.SetBalanceAsync(Space, account, 120000, 95450, ct, expectedCurrency: "USD")),
            "an account that does not exist" =>
                (TransactionOutcome.NotFound, await h.SetBalanceAsync(Space, Guid.CreateVersion7(), 120000, 95450, ct)),
            _ =>
                (TransactionOutcome.Forbidden, await h.SetBalanceAsync(TenantResolution.NoTenant, account, 120000, 95450, ct)),
        };

        result.Outcome.Should().Be(expected, refusal);
        result.Adjustment.Should().BeNull("a refusal carries no balance, amount or detail");
        result.TransactionId.Should().BeNull();
        (await TakeAsync(h, account, ct)).Should().BeEquivalentTo(before, "nothing is stored, no audit record is written, the lock does not move");
    }

    [Theory]
    [InlineData(-Max, Max)]
    [InlineData(-1L, Max)]
    public async Task A_difference_beyond_one_transaction_is_refused_and_nothing_is_stored(long current, long next)
    {
        // Story 5 "The adjustment would exceed the transaction limit" (Q9), M394-02 (b): from -(2^53-1) to +(2^53-1), and a difference of exactly 2^53.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: current);
        var before = await TakeAsync(h, account, ct);

        var result = await h.SetBalanceAsync(Space, account, next, current, ct);

        result.Outcome.Should().Be(TransactionOutcome.AdjustmentOutOfRange);
        (await TakeAsync(h, account, ct)).Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData(0L, Max)]
    [InlineData(-Max, 0L)]
    [InlineData(Max, 1L)]
    public async Task A_difference_of_exactly_the_transaction_limit_or_less_is_accepted_and_the_balance_stays_in_range(long current, long next)
    {
        // M394-02 (b): |difference| = 2^53-1 is accepted, with no 5xx at the range edge.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: current);

        var answer = await h.SetBalanceOkAsync(Space, account, next, current, ct);

        answer.Transaction.Amount.AmountMinor.Should().Be(Math.Abs(next - current));
        answer.Transaction.Direction.Should().Be(next > current ? TransactionDirections.Income : TransactionDirections.Spending);
        answer.Balance.AmountMinor.Should().Be(next);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(next);
    }

    [Fact]
    public async Task A_new_balance_that_pushes_a_later_dated_line_out_of_range_is_refused()
    {
        // M394-02 (b): the difference fits one transaction, but a later income would take the running balance past 2^53-1 after the adjustment.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: 0);
        const long Big = 9_000_000_000_000_000;
        await h.AddOkAsync(Space, Tx(account, Big, date: new LocalDate(2026, 12, 20), direction: TransactionDirection.Income), ct);
        await h.AddOkAsync(Space, Tx(account, Big, date: new LocalDate(2026, 12, 21)), ct);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(0);
        var before = await TakeAsync(h, account, ct);

        var result = await h.SetBalanceAsync(Space, account, 100_000_000_000_000, 0, ct);

        result.Outcome.Should().Be(TransactionOutcome.BalanceOutOfRange);
        (await TakeAsync(h, account, ct)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task A_caller_without_a_resolved_space_is_refused_before_any_ledger_query()
    {
        // Story 5 "A caller without a resolved space gets nothing"; M394-01 (d): Forbidden and not one database command.
        var ct = TestContext.Current.CancellationToken;
        var commands = new CommandCountingInterceptor();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(commands));
        var account = await h.OpenAccountAsync(Space, ct);
        var seeded = commands.Count;

        foreach (var ambient in new TenantResolution[] { TenantResolution.NoTenant, default })
        {
            (await h.SetBalanceAsync(ambient, account, 120000, 100000, ct)).Outcome.Should().Be(TransactionOutcome.Forbidden);
        }

        commands.Count.Should().Be(seeded, "a refused write runs no command against the database");
    }
}
