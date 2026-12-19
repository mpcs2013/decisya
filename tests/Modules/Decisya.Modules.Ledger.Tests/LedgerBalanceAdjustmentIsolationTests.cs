using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Npgsql;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G1 Story 5 "Another space's account is never reachable" (both methods) and G3 M394-01 (a) and (c), the two-tenant
/// isolation tests of the isolation-test skill, as the real <c>decisya_ledger</c> role on a migrated Postgres 18 database: space B
/// can neither read nor change space A's adjustment, set the balance of A's account, edit A's adjustment, move it, send the
/// ordinary edit on it, move B's own adjustment into A's account, nor correct the opening balance of A's account. Each answers
/// exactly what a missing id answers, even where the body would otherwise give a business refusal; space A's rows, accounts,
/// payees and audit records stay as they were. The same matrix over the real host is in <c>LedgerEndpointPostgresTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerBalanceAdjustmentIsolationTests(PostgresFixture pg)
{
    private const long Max = 9_007_199_254_740_991;
    private static readonly LocalDate Day = new(2026, 12, 10);

    private static TxInput Tx(Guid account, long minor = 4550, LocalDate? date = null) =>
        new(account, date ?? Day, minor, TransactionDirection.Spending, "EUR", "Shop");

    private static async Task<List<string>> AccountRowsAsync(LedgerHarness h, CancellationToken ct) =>
        await h.QueryAsOwnerAsync(
            "SELECT id::text || '|' || tenant_id::text || '|' || opening_balance_minor::text || '|' || coalesce(opening_date::text, '-') " +
            "|| '|' || lock_version::text FROM ledger.accounts ORDER BY id",
            ct);

    [Theory]
    [InlineData("sets the balance of")]
    [InlineData("edits the adjustment of")]
    [InlineData("edits the adjustment of A as a move into")]
    [InlineData("sends the ordinary edit on the adjustment of")]
    [InlineData("moves its own adjustment into")]
    [InlineData("sets the opening balance of an empty account of")]
    [InlineData("reads the adjustment of")]
    public async Task Another_spaces_account_and_adjustment_are_never_reachable(string action)
    {
        // Story 5 outline (adjustment, opening balance), M394-01 (c): the answer is the one for a missing id; A's rows, accounts, payees and audit are unchanged.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var emptyA = await h.OpenAccountAsync(Space, ct, "Empty A", "EUR", 50000);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct, "Everyday B", "EUR", 50000);
        await h.AddOkAsync(Space, Tx(accountA), ct, PersonA);
        var adjustmentA = (await h.SetBalanceOkAsync(Space, accountA, 120000, 95450, ct, PersonA)).Transaction;
        var adjustmentB = (await h.SetBalanceOkAsync(OtherSpace, accountB, 60000, 50000, ct, PersonB)).Transaction;
        var storedBefore = await h.StoredTransactionsAsync(ct);
        var accountsBefore = await AccountRowsAsync(h, ct);
        var payeesBefore = await h.StoredPayeesAsync(ct);
        var auditA = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var auditB = (await h.AuditRowsOfAsync(OtherSpace, ct)).Count;
        var balanceA = await h.BalanceOfAsync(Space, accountA, ct);
        var balanceB = await h.BalanceOfAsync(OtherSpace, accountB, ct);

        static string Describe(TransactionOutcome outcome, bool hasBody) => $"{outcome}/{hasBody}";

        async Task<string> AttemptAsync(Guid transaction, Guid account)
        {
            switch (action)
            {
                case "sets the balance of":
                    var setResult = await h.SetBalanceAsync(OtherSpace, account, 130000, 120000, ct, PersonB);
                    return Describe(setResult.Outcome, setResult.Adjustment is not null);
                case "edits the adjustment of":
                    var edit = await h.EditAdjustmentAsync(OtherSpace, transaction, 1, Tx(account, 5000), ct, PersonB);
                    return Describe(edit.Outcome, edit.Transaction is not null);
                case "edits the adjustment of A as a move into":
                    var move = await h.EditAdjustmentAsync(OtherSpace, transaction, 1, Tx(accountB, 5000), ct, PersonB);
                    return Describe(move.Outcome, move.Transaction is not null);
                case "sends the ordinary edit on the adjustment of":
                    var ordinary = await h.EditTransactionAsync(OtherSpace, transaction, 1, Tx(account, 5000), ct, PersonB);
                    return Describe(ordinary.Outcome, ordinary.Transaction is not null);
                case "moves its own adjustment into":
                    var own = await h.EditAdjustmentAsync(OtherSpace, transaction, 1, Tx(account, 60000 - 50000), ct, PersonB);
                    return Describe(own.Outcome, own.Transaction is not null);
                case "sets the opening balance of an empty account of":
                    var correction = await h.CorrectAsync(OtherSpace, account, "EUR", 90000, Anchor, ct);
                    return $"{correction.Outcome}/{correction.Account is not null}";
                default:
                    var read = await h.GetTransactionAsync(OtherSpace, transaction, ct, PersonB);
                    return Describe(read is null ? TransactionOutcome.NotFound : TransactionOutcome.Succeeded, read is not null);
            }
        }

        var foreignTransaction = action == "moves its own adjustment into" ? adjustmentB.Id : adjustmentA.Id;
        var foreignAccount = action == "sets the opening balance of an empty account of" ? emptyA : accountA;
        var missingTransaction = action == "moves its own adjustment into" ? adjustmentB.Id : Guid.CreateVersion7();

        var foreign = await AttemptAsync(foreignTransaction, foreignAccount);
        var missing = await AttemptAsync(missingTransaction, Guid.CreateVersion7());

        foreign.Should().Be("NotFound/False", "a foreign id is answered as not found, with no body");
        foreign.Should().Be(missing, "the same answer as for an id that does not exist");
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore, "no transaction of either space changed, none was added");
        (await AccountRowsAsync(h, ct)).Should().Equal(accountsBefore, "opening balance, opening date and lock counter of both spaces are unchanged");
        (await h.StoredPayeesAsync(ct)).Should().Equal(payeesBefore);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditA);
        (await h.AuditRowsOfAsync(OtherSpace, ct)).Should().HaveCount(auditB);
        (await h.BalanceOfAsync(Space, accountA, ct)).Should().Be(balanceA);
        (await h.BalanceOfAsync(OtherSpace, accountB, ct)).Should().Be(balanceB);
    }

    [Theory]
    [InlineData(130000L, 1L, "USD", "EUR", "a stale expected balance")]
    [InlineData(120000L, 120000L, "EUR", "EUR", "an unchanged balance")]
    [InlineData(Max, -Max, "EUR", "EUR", "a difference beyond one transaction")]
    [InlineData(130000L, 120000L, "USD", "EUR", "a currency that is not the account's")]
    [InlineData(130000L, 120000L, "EUR", "USD", "an expected balance in another currency")]
    public async Task A_foreign_account_is_not_found_whatever_the_body_would_otherwise_say(
        long newMinor, long expectedMinor, string newCurrency, string expectedCurrency, string because)
    {
        // M394-01 (a): every business refusal comes after the filtered account load, so a foreign id never learns balance_changed, balance_unchanged,
        // adjustment_out_of_range, currency_mismatch or balance_out_of_range.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        await h.OpenAccountAsync(OtherSpace, ct, "Everyday B", "EUR", 50000);
        await h.SetBalanceOkAsync(Space, accountA, 120000, 100000, ct, PersonA);
        var before = await h.StoredTransactionsAsync(ct);
        var auditA = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var foreign = await h.SetBalanceAsync(OtherSpace, accountA, newMinor, expectedMinor, ct, PersonB, newCurrency, expectedCurrency);
        var missing = await h.SetBalanceAsync(OtherSpace, Guid.CreateVersion7(), newMinor, expectedMinor, ct, PersonB, newCurrency, expectedCurrency);

        foreign.Outcome.Should().Be(TransactionOutcome.NotFound, because);
        foreign.Should().Be(missing, because);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditA);
    }

    [Fact]
    public async Task Setting_the_balance_in_one_space_leaves_the_other_spaces_balance_and_register_alone()
    {
        // Story 5 isolation, NFR-80: each space's adjustment is its own; the other space's balance, register and kinds do not move.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct, "Everyday B", "EUR", 50000);

        var inA = await h.SetBalanceOkAsync(Space, accountA, 130000, 100000, ct, PersonA);
        var inB = await h.SetBalanceOkAsync(OtherSpace, accountB, 20000, 50000, ct, PersonB);

        (await h.BalanceOfAsync(Space, accountA, ct)).Should().Be(130000);
        (await h.BalanceOfAsync(OtherSpace, accountB, ct)).Should().Be(20000);
        (await h.ListAllAsync(Space, accountA, ct)).Select(i => i.Id).Should().Equal(inA.Transaction.Id);
        (await h.ListAllAsync(OtherSpace, accountB, ct)).Select(i => i.Id).Should().Equal(inB.Transaction.Id);
        (await h.GetTransactionAsync(OtherSpace, inA.Transaction.Id, ct)).Should().BeNull();
        (await h.GetTransactionAsync(Space, inB.Transaction.Id, ct)).Should().BeNull();
        (await h.AuditActionsAsync(Space, ct)).Should().Equal("ledger.account.create", "ledger.transaction.balance_adjustment_create");
        (await h.AuditActionsAsync(OtherSpace, ct)).Should().Equal("ledger.account.create", "ledger.transaction.balance_adjustment_create");
    }

    [Fact]
    public async Task The_composite_foreign_key_refuses_an_adjustment_row_that_points_at_another_spaces_account()
    {
        // M394-01 (c) second layer, R-413-4: an adjustment of space A that names space B's account is refused by the database (23503), as the owner.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct, "Everyday B", "EUR", 50000);
        var before = await h.StoredTransactionsAsync(ct);

        var act = async () =>
        {
            await using var connection = new NpgsqlConnection(h.OwnerConnectionString);
            await connection.OpenAsync(ct);
            await using var insert = new NpgsqlCommand(
                "INSERT INTO ledger.transactions (id, tenant_id, account_id, kind, payee_id, occurred_on, amount_minor, currency, note, " +
                "created_by, last_edited_by, created_at, version, deleted_at, undo_until, undo_extensions) " +
                "VALUES (@id, @tenant, @account, 'balance_adjustment', NULL, DATE '2026-12-10', 100, 'EUR', NULL, @actor, @actor, now(), 1, NULL, NULL, 0)",
                connection);
            insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("tenant", Space.Value);
            insert.Parameters.AddWithValue("account", accountB);
            insert.Parameters.AddWithValue("actor", PersonA.Value);
            await insert.ExecuteNonQueryAsync(ct);
        };

        var thrown = await act.Should().ThrowAsync<PostgresException>();
        thrown.Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
        thrown.Which.ConstraintName.Should().Be("fk_transactions_account");
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before);
    }
}
