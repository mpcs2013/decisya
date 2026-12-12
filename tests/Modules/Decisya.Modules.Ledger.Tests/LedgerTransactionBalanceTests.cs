using System.Globalization;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using NodaTime;
using NodaTime.Text;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Stories 1, 2 (the accepted limits and the range refusal), 3 and 5b (NFR-98), at the handler and query
/// level as the real <c>decisya_ledger</c> role on a migrated Postgres 18 database: add, edit and list against a real
/// database, and the balances under the opening anchor (before, on and after the opening date; history reconstructed
/// backward; the stable same-date order). Test names follow the Gherkin scenario titles. Moves are in
/// <c>LedgerTransactionMoveTests</c>, undo and purge in <c>LedgerTransactionUndoTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerTransactionBalanceTests(PostgresFixture pg)
{
    private static readonly LocalDate SpendingDay = new(2026, 12, 10);

    private static TxInput Spending(Guid account, long minor = 4550, LocalDate? date = null) =>
        new(account, date ?? SpendingDay, minor, TransactionDirection.Spending, "EUR", "Shop", "n");

    private static string Iso(LocalDate date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // ---- Story 1 (AC-04-1) ----

    [Theory]
    [InlineData("owner")]
    [InlineData("member")]
    public async Task An_owner_or_a_member_adds_a_transaction(string role)
    {
        // Story 1 "An owner or a member adds a transaction"; NFR-98; R-413-12 (creator and editor are the caller).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var caller = role == "owner" ? PersonA : PersonB;
        var account = await h.OpenAccountAsync(Space, ct);

        var result = await h.AddTransactionAsync(
            Space,
            new TxInput(account, SpendingDay, 4550, TransactionDirection.Spending, "EUR", "Albert Heijn", "weekly shop"),
            ct,
            caller);

        result.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var dto = result.Transaction!;
        dto.AccountId.Should().Be(account);
        dto.Date.Should().Be("2026-12-10");
        dto.Direction.Should().Be("spending");
        dto.Amount.AmountMinor.Should().Be(4550);
        dto.Amount.Currency.Should().Be("EUR");
        dto.Payee.Should().Be("Albert Heijn");
        dto.Note.Should().Be("weekly shop");
        dto.CreatedBy.Should().Be("you");
        dto.LastEditedBy.Should().Be("you");
        dto.Version.Should().Be("1");
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95450);
    }

    [Fact]
    public async Task Income_adds_and_spending_subtracts()
    {
        // Story 1; NFR-98: no opening balance and no date, every transaction counts.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: null);

        await h.AddOkAsync(Space, new TxInput(account, SpendingDay, 250000, TransactionDirection.Income), ct);
        await h.AddOkAsync(Space, new TxInput(account, SpendingDay, 4550, TransactionDirection.Spending), ct);

        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(245450);
        (await h.ExpectedBalanceAsync(account, ct)).Should().Be(245450);
    }

    [Theory]
    [InlineData("2026-11-30", 100000L)]
    [InlineData("2026-12-01", 95450L)]
    [InlineData("2026-12-02", 95450L)]
    public async Task The_opening_anchor_decides_what_moves_the_balance(string date, long balance)
    {
        // Story 1 outline (before, on and after the anchor); NFR-98; an earlier-dated transaction still locks the anchor (#393).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);

        await h.AddOkAsync(Space, Spending(account, 4550, LocalDatePattern.Iso.Parse(date).Value), ct);

        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(balance);
        (await h.StoredTransactionsAsync(ct)).Should().ContainSingle("the transaction is stored whichever side of the anchor it is on");
        var read = (await h.GetAccountAsync(Space, account, ct))!;
        read.CurrencyLocked.Should().BeTrue("a transaction before the anchor still counts for the currency lock");
        (await h.DeleteAsync(Space, account, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.CorrectAsync(Space, account, "EUR", 90000, Anchor, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(balance, "the refusals leave the balance as it was");
    }

    [Fact]
    public async Task Historical_balances_are_reconstructed_backward_from_the_anchor()
    {
        // Story 1 (worked example of G2 "Balance"); NFR-98.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Spending(account, 4550, new LocalDate(2026, 11, 30)), ct);
        h.Clock.Advance(Duration.FromSeconds(1));
        await h.AddOkAsync(Space, new TxInput(account, new LocalDate(2026, 11, 29), 1000, TransactionDirection.Income), ct);

        var items = await h.ListAllAsync(Space, account, ct);

        items.Select(i => i.Date).Should().Equal("2026-11-30", "2026-11-29");
        items.Select(i => i.BalanceAfter.AmountMinor).Should().Equal(100000, 104550);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(100000, "history does not change the current balance");
    }

    [Fact]
    public async Task Several_transactions_on_one_date_have_a_stable_order()
    {
        // Story 1 "stable order" (by date, creation instant, id) and Story 5b; NFR-98. Distinct creation instants first.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var day = new LocalDate(2026, 12, 5);
        var first = await h.AddOkAsync(Space, new TxInput(account, day, 100, TransactionDirection.Spending), ct);
        h.Clock.Advance(Duration.FromSeconds(1));
        var second = await h.AddOkAsync(Space, new TxInput(account, day, 250, TransactionDirection.Income), ct);
        h.Clock.Advance(Duration.FromSeconds(1));
        var third = await h.AddOkAsync(Space, new TxInput(account, day, 30, TransactionDirection.Spending), ct);

        var once = await h.ListAllAsync(Space, account, ct);
        var again = await h.ListAllAsync(Space, account, ct);

        once.Select(i => i.Id).Should().Equal(third.Id, second.Id, first.Id);
        again.Select(i => i.Id).Should().Equal(once.Select(i => i.Id), "the order is the same on every read");
        once.Select(i => i.BalanceAfter.AmountMinor).Should().Equal(100120, 100150, 99900);
        again.Select(i => i.BalanceAfter.AmountMinor).Should().Equal(once.Select(i => i.BalanceAfter.AmountMinor));
    }

    [Fact]
    public async Task Transactions_with_the_same_date_and_creation_instant_are_ordered_by_id()
    {
        // Story 1 "stable order", the id tie-break (Postgres uuid byte order = ordinal "D" text); NFR-98.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var day = new LocalDate(2026, 12, 5);
        var added = new List<TransactionDto>();
        foreach (var minor in new long[] { 100, 250, 30, 777 })
        {
            added.Add(await h.AddOkAsync(Space, new TxInput(account, day, minor, TransactionDirection.Income), ct));
        }

        var served = await h.ListAllAsync(Space, account, ct);

        var ascending = added.OrderBy(t => t.Id.ToString("D"), StringComparer.Ordinal).ToList();
        served.Select(i => i.Id).Should().Equal(Enumerable.Reverse(ascending).Select(t => t.Id));
        var running = 100000L;
        var expected = new List<long>();
        foreach (var t in ascending)
        {
            running += t.SignedMinor();
            expected.Add(running);
        }

        expected.Reverse();
        served.Select(i => i.BalanceAfter.AmountMinor).Should().Equal(expected);
    }

    [Theory]
    [InlineData("JPY", 5000L)]
    [InlineData("EUR", 1250L)]
    [InlineData("KWD", 12345L)]
    public async Task The_currency_is_the_accounts_in_its_own_exponent(string currency, long minor)
    {
        // Story 1 outline; ADR-0027; a matching currency is accepted ("A matching currency is accepted").
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, "Account", currency, openingMinor: null);

        var dto = await h.AddOkAsync(Space, new TxInput(account, SpendingDay, minor, TransactionDirection.Income, currency), ct);

        dto.Amount.AmountMinor.Should().Be(minor);
        dto.Amount.Currency.Should().Be(currency);
        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.AmountMinor.Should().Be(minor, "income is stored positive, as a bigint of minor units");
        stored.Currency.Should().Be(currency);
    }

    [Fact]
    public async Task A_currency_other_than_the_accounts_is_refused()
    {
        // Story 1 "A currency other than the account's is refused" (Q-2 B); nothing stored, no audit record.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var result = await h.AddTransactionAsync(Space, new TxInput(account, SpendingDay, 4550, TransactionDirection.Spending, "USD"), ct);

        result.Outcome.Should().Be(TransactionOutcome.CurrencyMismatch);
        (await h.StoredTransactionsAsync(ct)).Should().BeEmpty();
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(100000);
    }

    [Fact]
    public async Task Adding_locks_the_accounts_currency()
    {
        // Story 1 "Adding locks the account's currency"; the real activity replaces the #393 seam.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeFalse();

        await h.AddOkAsync(Space, Spending(account), ct);

        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeTrue();
        (await h.ChangeCurrencyAsync(Space, account, "JPY", 700, ct)).Outcome.Should().Be(LedgerOutcome.CurrencyLocked);
        (await h.CorrectAsync(Space, account, "EUR", 90000, Anchor, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.DeleteAsync(Space, account, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.RenameAccountAsync(Space, account, "Renamed", ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
    }

    [Fact]
    public async Task A_transaction_of_a_missing_account_is_refused_and_nothing_is_stored()
    {
        // Story 1 "A transaction of another space's account or a missing account is refused"; M413-01.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        await h.OpenAccountAsync(Space, ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var result = await h.AddTransactionAsync(Space, Spending(Guid.CreateVersion7()), ct);

        result.Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.StoredTransactionsAsync(ct)).Should().BeEmpty();
        (await h.StoredPayeesAsync(ct)).Should().BeEmpty("a refused add creates no payee");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    // ---- Story 2 (the accepted limits, the range refusal, exact sums) ----

    [Fact]
    public async Task The_limits_themselves_are_accepted()
    {
        // Story 2 "The limits themselves are accepted": 80-character payee, 500-character note with a line break, 2^53 - 1,
        // 1990-01-01 and the server's date plus 365 days.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: null);
        var payee = new string('p', 80);
        var note = "line one\n" + new string('n', 491);

        var big = await h.AddOkAsync(
            Space, new TxInput(account, new LocalDate(1990, 1, 1), 9_007_199_254_740_991, TransactionDirection.Income, "EUR", payee, note), ct);
        var future = await h.AddOkAsync(Space, new TxInput(account, new LocalDate(2027, 12, 12), 1, TransactionDirection.Spending), ct);

        big.Payee.Should().Be(payee);
        big.Note.Should().Be(note);
        big.Date.Should().Be("1990-01-01");
        future.Date.Should().Be("2027-12-12");
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(9_007_199_254_740_990);
    }

    [Fact]
    public async Task Text_is_returned_exactly_as_typed_and_the_note_trimmed_of_its_outer_spaces_only()
    {
        // Story 2 "Text is returned exactly as typed and never run as markup" (the stored half; the content type is the Api's).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);

        var added = await h.AddOkAsync(
            Space, new TxInput(account, SpendingDay, 100, TransactionDirection.Spending, "EUR", "  <script>alert(1)</script> & Co  ", "  a  b  "), ct);

        var read = (await h.GetTransactionAsync(Space, added.Id, ct))!;
        added.Payee.Should().Be("<script>alert(1)</script> & Co");
        added.Note.Should().Be("a  b");
        read.Payee.Should().Be(added.Payee);
        read.Note.Should().Be(added.Note);
    }

    [Fact]
    public async Task A_write_that_would_leave_the_balance_range_is_refused()
    {
        // Story 2 "A write that would leave the balance range is refused" (409 balance_out_of_range); NFR-98.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: 9_007_199_254_740_000);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var result = await h.AddTransactionAsync(Space, new TxInput(account, SpendingDay, 2000, TransactionDirection.Income), ct);

        result.Outcome.Should().Be(TransactionOutcome.BalanceOutOfRange);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(9_007_199_254_740_000);
        (await h.StoredTransactionsAsync(ct)).Should().BeEmpty();
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task The_amount_sums_without_floating_point()
    {
        // Story 2 "The amount sums without floating point".
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);

        for (var i = 0; i < 10; i++)
        {
            await h.AddOkAsync(Space, new TxInput(account, SpendingDay, 1, TransactionDirection.Income), ct);
        }

        await h.AddOkAsync(Space, new TxInput(account, SpendingDay, 99, TransactionDirection.Income), ct);

        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(100000 + 109);
    }

    // ---- Story 3 (AC-04-3, edit) ----

    [Fact]
    public async Task An_edit_changes_the_transaction_and_the_balance_in_one_step()
    {
        // Story 3 "An edit changes the transaction and the balance in one step"; the creator is unchanged, the version moves on.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Spending(account), ct, PersonA);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95450);

        var edited = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Spending(account, 5000), ct, PersonA);

        edited.Outcome.Should().Be(TransactionOutcome.Succeeded);
        edited.Transaction!.Amount.AmountMinor.Should().Be(5000);
        edited.Transaction.Id.Should().Be(added.Id);
        edited.Transaction.CreatedBy.Should().Be("you");
        edited.Transaction.LastEditedBy.Should().Be("you");
        edited.Transaction.VersionOf().Should().Be(added.VersionOf() + 1);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95000);
    }

    [Theory]
    [InlineData("the amount")]
    [InlineData("the direction, spending to income")]
    [InlineData("the date, across the anchor")]
    [InlineData("the payee")]
    [InlineData("the note")]
    [InlineData("the note, removed")]
    public async Task An_edit_may_change_each_field_and_direction(string field)
    {
        // Story 3 outline "An edit may change each field, and direction"; NFR-98 (the anchor decides the balance).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Spending(account), ct);
        var basis = Spending(account);
        var (edit, balance) = field switch
        {
            "the amount" => (basis with { Minor = 5000 }, 95000L),
            "the direction, spending to income" => (basis with { Direction = TransactionDirection.Income }, 104550L),
            "the date, across the anchor" => (basis with { Date = new LocalDate(2026, 11, 30) }, 100000L),
            "the payee" => (basis with { Payee = "Bakery" }, 95450L),
            "the note" => (basis with { Note = "changed" }, 95450L),
            "the note, removed" => (basis with { Note = null }, 95450L),
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        var result = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), edit, ct);

        result.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var read = (await h.GetTransactionAsync(Space, added.Id, ct))!;
        read.Amount.AmountMinor.Should().Be(edit.Minor);
        read.Direction.Should().Be(edit.Direction == TransactionDirection.Income ? "income" : "spending");
        read.Date.Should().Be(Iso(edit.Date));
        read.Payee.Should().Be(edit.Payee);
        read.Note.Should().Be(edit.Note);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(balance);
        (await h.ExpectedBalanceAsync(account, ct)).Should().Be(balance);
    }

    [Fact]
    public async Task An_edit_that_changes_nothing_is_refused()
    {
        // Story 3 "An edit that changes nothing is refused": transaction_unchanged, no audit record, the editor unchanged.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Spending(account), ct, PersonA);
        var before = await h.StoredTransactionsAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var result = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Spending(account), ct, PersonB);

        result.Outcome.Should().Be(TransactionOutcome.TransactionUnchanged);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task A_stale_version_is_refused()
    {
        // Story 3 "A stale version is refused" (the version is compared after the lock and the reload; M413-03 (b)).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Spending(account), ct);
        var version = added.VersionOf();

        var first = await h.EditTransactionAsync(Space, added.Id, version, Spending(account, 5000), ct);
        var second = await h.EditTransactionAsync(Space, added.Id, version, Spending(account, 6000), ct);

        first.Outcome.Should().Be(TransactionOutcome.Succeeded);
        second.Outcome.Should().Be(TransactionOutcome.TransactionChanged);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95000, "the balance reflects the first edit only");
    }

    [Fact]
    public async Task A_member_edits_the_owners_transaction()
    {
        // Story 3 "A member edits the owner's transaction" and "Creator and last editor, two people" (R-P22; R-413-12 stored half):
        // the stored creator and editor are the callers' person ids; the wire says you/member from each side; the audit actor is the member.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Spending(account), ct, PersonA);
        added.CreatedBy.Should().Be("you");
        added.LastEditedBy.Should().Be("you");

        var edited = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Spending(account, 5000), ct, PersonB);

        edited.Outcome.Should().Be(TransactionOutcome.Succeeded);
        edited.Transaction!.CreatedBy.Should().Be("member");
        edited.Transaction.LastEditedBy.Should().Be("you");
        var asOwner = (await h.GetTransactionAsync(Space, added.Id, ct, PersonA))!;
        asOwner.CreatedBy.Should().Be("you");
        asOwner.LastEditedBy.Should().Be("member");
        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.CreatedBy.Should().Be(PersonA.Value, "the creator is the owner's person id");
        stored.LastEditedBy.Should().Be(PersonB.Value, "the last editor is the member's person id");
        (await h.AuditRowsOfAsync(Space, ct)).Last().ActorPersonId.Should().Be(PersonB);
    }

    [Fact]
    public async Task A_transaction_in_the_undo_window_cannot_be_edited()
    {
        // Story 3 "A transaction in the undo window cannot be edited": the generic not-found, nothing changes.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Spending(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        var before = await h.StoredTransactionsAsync(ct);

        var result = await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Spending(account, 5000), ct);

        result.Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task An_edit_that_would_leave_the_balance_range_is_refused()
    {
        // Story 3 "An edit that would leave the balance range is refused" (409 balance_out_of_range); nothing changes.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, openingMinor: 9_007_199_254_739_000);
        var added = await h.AddOkAsync(Space, new TxInput(account, SpendingDay, 500, TransactionDirection.Income), ct);
        var before = await h.StoredTransactionsAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var result = await h.EditTransactionAsync(
            Space, added.Id, added.VersionOf(), new TxInput(account, SpendingDay, 2000, TransactionDirection.Income), ct);

        result.Outcome.Should().Be(TransactionOutcome.BalanceOutOfRange);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(9_007_199_254_739_500);
    }

    // ---- Story 5b (list, balance after each) ----

    private static LocalDate DayOf(int i) => Anchor.PlusDays(i * 7 % 12);

    private static long SignedOf(int i) => (i % 3 == 0 ? -1 : 1) * ((i % 7) + 1) * 100L;

    /// <summary>Seeds <paramref name="count"/> transactions on dates out of order, one second apart, and returns them in insertion order.</summary>
    private static async Task<List<TransactionDto>> SeedRegisterAsync(LedgerHarness h, Guid account, int count, CancellationToken ct)
    {
        var added = new List<TransactionDto>(count);
        for (var i = 0; i < count; i++)
        {
            h.Clock.Advance(Duration.FromSeconds(1));
            var signed = SignedOf(i);
            added.Add(await h.AddOkAsync(
                Space,
                new TxInput(account, DayOf(i), Math.Abs(signed), signed < 0 ? TransactionDirection.Spending : TransactionDirection.Income),
                ct));
        }

        return added;
    }

    /// <summary>The register as it must read: newest first by date, creation instant, id; with the balance after each.</summary>
    private static List<(Guid Id, long BalanceAfter)> ExpectedRegister(List<TransactionDto> added, long anchor)
    {
        var ascending = Enumerable.Range(0, added.Count).OrderBy(DayOf).ThenBy(i => i).ToList();
        var running = anchor;
        var result = new List<(Guid, long)>(added.Count);
        foreach (var i in ascending)
        {
            running += SignedOf(i);
            result.Add((added[i].Id, running));
        }

        result.Reverse();
        return result;
    }

    [Fact]
    public async Task The_list_is_newest_first_on_a_stable_key()
    {
        // Story 5b "The list is newest first on a stable key" and "Balances across pages agree" (NFR-98): 120 live
        // transactions on dates out of order; the default page of 50; every transaction exactly once, in the same order on every read.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await SeedRegisterAsync(h, account, 120, ct);
        var expected = ExpectedRegister(added, 100000);

        var first = (await h.ListTransactionsAsync(Space, account, ct))!;

        first.Items.Should().HaveCount(50);
        first.PageSize.Should().Be(50);
        first.NextCursor.Should().NotBeNull();
        var all = await h.ListAllAsync(Space, account, ct);
        all.Select(i => i.Id).Should().Equal(expected.Select(e => e.Id));
        all.Select(i => i.Id).Distinct().Should().HaveCount(120, "no repeat and no gap");
        all.Select(i => i.BalanceAfter.AmountMinor).Should().Equal(expected.Select(e => e.BalanceAfter));
        (await h.ListAllAsync(Space, account, ct)).Select(i => i.Id).Should().Equal(all.Select(i => i.Id), "the order is the same on every read");

        var second = (await h.ListTransactionsAsync(Space, account, ct, 50, first.NextCursor))!;
        var last = (await h.ListTransactionsAsync(Space, account, ct, 50, second.NextCursor))!;
        second.Items.Should().HaveCount(50);
        last.Items.Should().HaveCount(20);
        last.NextCursor.Should().BeNull();
        last.Balance.AmountMinor.Should().Be(first.Balance.AmountMinor, "every page carries the same current balance");
        first.Balance.AmountMinor.Should().Be(expected[0].BalanceAfter);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(expected[0].BalanceAfter);
    }

    [Fact]
    public async Task Page_sizes()
    {
        // Story 5b outline "Page sizes" (10, 50 and 100 per page; the refusals of 0, 5, 25, 101 and the rest are the Api's, pass B2b).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await SeedRegisterAsync(h, account, 105, ct);
        var expected = ExpectedRegister(added, 100000).Select(e => e.Id).ToList();

        foreach (var size in new[] { 10, 50, 100 })
        {
            var page = (await h.ListTransactionsAsync(Space, account, ct, size))!;
            page.Items.Should().HaveCount(size, $"page size {size}");
            page.PageSize.Should().Be(size);
            page.NextCursor.Should().NotBeNull($"105 transactions need a second page at {size}");
            page.Items.Select(i => i.Id).Should().Equal(expected.Take(size));
            (await h.ListAllAsync(Space, account, ct, size)).Select(i => i.Id).Should().Equal(expected, $"page size {size} reaches every transaction once");
        }
    }

    [Fact]
    public async Task Each_line_carries_the_balance_after_it_and_the_page_the_current_balance_from_one_snapshot()
    {
        // Story 5b; NFR-98: opening 100000 dated 2026-12-01, a spending of 4550 dated 2026-12-10, an income of 1000 dated 2026-12-12.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Spending(account), ct);
        h.Clock.Advance(Duration.FromSeconds(1));
        await h.AddOkAsync(Space, new TxInput(account, new LocalDate(2026, 12, 12), 1000, TransactionDirection.Income), ct);

        var page = (await h.ListTransactionsAsync(Space, account, ct))!;

        page.Items.Select(i => (i.Date, i.BalanceAfter.AmountMinor)).Should().Equal(("2026-12-12", 96450L), ("2026-12-10", 95450L));
        page.Balance.AmountMinor.Should().Be(96450);
        page.Balance.Currency.Should().Be("EUR");
        page.Items.Should().OnlyContain(i => i.BalanceAfter.Currency == "EUR");
    }

    [Fact]
    public async Task The_balance_after_follows_the_opening_anchor_rule()
    {
        // Story 5b: a counting line and two history lines (before the anchor); the current balance ignores the history.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        await h.AddOkAsync(Space, Spending(account, 4550, new LocalDate(2026, 11, 30)), ct);
        h.Clock.Advance(Duration.FromSeconds(1));
        await h.AddOkAsync(Space, new TxInput(account, new LocalDate(2026, 11, 29), 1000, TransactionDirection.Income), ct);
        h.Clock.Advance(Duration.FromSeconds(1));
        await h.AddOkAsync(Space, Spending(account, 300, new LocalDate(2026, 12, 3)), ct);

        var page = (await h.ListTransactionsAsync(Space, account, ct))!;

        page.Items.Select(i => (i.Date, i.BalanceAfter.AmountMinor)).Should().Equal(
            ("2026-12-03", 99700L), ("2026-11-30", 100000L), ("2026-11-29", 104550L));
        page.Balance.AmountMinor.Should().Be(99700, "the two history lines change nothing");
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(99700);
    }

    [Fact]
    public async Task An_account_with_no_transaction_lists_empty_with_its_balance()
    {
        // Story 5b "An account with no transaction lists empty with its balance".
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);

        var page = (await h.ListTransactionsAsync(Space, account, ct))!;

        page.Items.Should().BeEmpty();
        page.NextCursor.Should().BeNull();
        page.Balance.AmountMinor.Should().Be(100000);
        page.Balance.Currency.Should().Be("EUR");
    }

    [Fact]
    public async Task The_list_shows_creator_and_last_editor_as_you_member_or_formerMember_only()
    {
        // Story 5b and Story 6 "The wire shows exactly you, member or formerMember" (R-P22): the caller is PersonB, PersonA is a member, PersonC left.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var account = await h.OpenAccountAsync(Space, ct);
        var byCaller = await h.AddOkAsync(Space, Spending(account, 100), ct, PersonB);
        h.Clock.Advance(Duration.FromSeconds(1));
        var byMember = await h.AddOkAsync(Space, Spending(account, 200), ct, PersonA);
        h.Clock.Advance(Duration.FromSeconds(1));
        var byLeaver = await h.AddOkAsync(Space, Spending(account, 300), ct, PersonC);

        var items = (await h.ListTransactionsAsync(Space, account, ct, by: PersonB))!.Items;

        items.Single(i => i.Id == byCaller.Id).CreatedBy.Should().Be("you");
        items.Single(i => i.Id == byMember.Id).CreatedBy.Should().Be("member");
        items.Single(i => i.Id == byLeaver.Id).CreatedBy.Should().Be("formerMember");
        items.Select(i => i.CreatedBy).Concat(items.Select(i => i.LastEditedBy)).Should()
            .OnlyContain(v => v == "you" || v == "member" || v == "formerMember");
        (await h.GetTransactionAsync(Space, byLeaver.Id, ct, PersonB))!.CreatedBy.Should().Be("formerMember");
    }
}
