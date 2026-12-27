using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Story 5 (AC-04-4) and G3 M413-01 (a), (b), (d) at the module level (the two-tenant isolation tests of
/// the isolation-test skill), as the real <c>decisya_ledger</c> role on a migrated Postgres 18 database: a transaction,
/// payee or account of space B is invisible and unwritable from space A and answers exactly as a missing id does; a move
/// into B's account is refused; the global filter holds at the model level; the register of one space is never reachable
/// from the other, with a cursor taken from the other space's list included; the composite foreign keys refuse a
/// cross-space row in the database. The same matrix over the real host is pass B2b.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerTransactionIsolationTests(PostgresFixture pg)
{
    private static readonly LocalDate Day = new(2026, 12, 10);

    private static TxInput Tx(Guid account, long minor = 4550, string payee = "Shop", LocalDate? date = null) =>
        new(account, date ?? Day, minor, TransactionDirection.Spending, "EUR", payee, "n");

    [Theory]
    [InlineData("reads")]
    [InlineData("edits")]
    [InlineData("deletes")]
    [InlineData("undoes")]
    [InlineData("extends the undo of")]
    [InlineData("moves it to an account id of space B")]
    [InlineData("adds a transaction to")]
    public async Task Another_spaces_transaction_is_never_reachable(string action)
    {
        // Story 5 outline; M413-01 (a), (b): the answer is the one for a missing id, and space A's rows, balance, last editor and audit stay unchanged.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct, "Everyday B", "EUR", 50000);
        var live = await h.AddOkAsync(Space, Tx(accountA), ct, PersonA);
        var pending = await h.AddOkAsync(Space, Tx(accountA, 777), ct, PersonA);
        (await h.DeleteTransactionAsync(Space, pending.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        var storedBefore = await h.StoredTransactionsAsync(ct);
        var balanceBefore = await h.BalanceOfAsync(Space, accountA, ct);
        var auditA = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var auditB = (await h.AuditRowsOfAsync(OtherSpace, ct)).Count;

        async Task<TransactionCommandResult> AttemptAsync(Guid transaction, Guid account) => action switch
        {
            "reads" => await h.GetTransactionAsync(OtherSpace, transaction, ct) is null
                ? new TransactionCommandResult(TransactionOutcome.NotFound)
                : new TransactionCommandResult(TransactionOutcome.Succeeded),
            "edits" => await h.EditTransactionAsync(OtherSpace, transaction, 1, Tx(account, 5000), ct, PersonB),
            "deletes" => await h.DeleteTransactionAsync(OtherSpace, transaction, ct, PersonB),
            "undoes" => await h.UndoDeleteAsync(OtherSpace, transaction, ct, PersonB),
            "extends the undo of" => await h.ExtendUndoAsync(OtherSpace, transaction, ct, PersonB),
            "moves it to an account id of space B" => await h.EditTransactionAsync(OtherSpace, transaction, 1, Tx(accountB), ct, PersonB),
            "adds a transaction to" => await h.AddTransactionAsync(OtherSpace, Tx(account), ct, PersonB),
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };

        var target = action is "undoes" or "extends the undo of" ? pending.Id : live.Id;
        var foreign = await AttemptAsync(target, accountA);
        var missing = await AttemptAsync(Guid.CreateVersion7(), Guid.CreateVersion7());

        foreign.Outcome.Should().Be(TransactionOutcome.NotFound);
        foreign.Should().Be(missing, "the same answer as for an id that does not exist");
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore, "space A's transactions, last editor and pending rows are unchanged");
        (await h.BalanceOfAsync(Space, accountA, ct)).Should().Be(balanceBefore);
        (await h.BalanceOfAsync(OtherSpace, accountB, ct)).Should().Be(50000);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditA);
        (await h.AuditRowsOfAsync(OtherSpace, ct)).Should().HaveCount(auditB);
    }

    [Fact]
    public async Task A_tenant_less_or_unresolved_caller_is_refused_before_any_ledger_query()
    {
        // Story 5 "A tenant-less or unresolved caller gets no rows"; M413-01 (c): Forbidden and not one database command.
        var ct = TestContext.Current.CancellationToken;
        var commands = new CommandCountingInterceptor();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(commands));
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        var stored = await h.StoredTransactionsAsync(ct);
        var seeded = commands.Count;

        foreach (var ambient in new TenantResolution[] { TenantResolution.NoTenant, default })
        {
            (await h.AddTransactionAsync(ambient, Tx(account), ct)).Outcome.Should().Be(TransactionOutcome.Forbidden);
            (await h.EditTransactionAsync(ambient, added.Id, 1, Tx(account, 5000), ct)).Outcome.Should().Be(TransactionOutcome.Forbidden);
            (await h.DeleteTransactionAsync(ambient, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Forbidden);
            (await h.UndoDeleteAsync(ambient, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Forbidden);
            (await h.ExtendUndoAsync(ambient, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Forbidden);
        }

        commands.Count.Should().Be(seeded, "a refused write runs no command against the database");
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(stored);
    }

    [Fact]
    public async Task The_global_filter_holds_at_the_model_level()
    {
        // Story 5 "The global filter holds at the model level": a query, an update and a delete by the id of tenant B's
        // transaction affect no row, and none-tenant sees no row at all.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct);
        await h.AddOkAsync(Space, Tx(accountA), ct);
        var inB = await h.AddOkAsync(OtherSpace, Tx(accountB), ct);
        var storedBefore = await h.StoredTransactionsAsync(ct);
        var payeeB = storedBefore.Single(t => t.Id == inB.Id).PayeeId!.Value;

        await using (var contextA = h.Context(Space))
        {
            (await contextA.Transactions.AsNoTracking().Where(t => t.Id == inB.Id).SingleOrDefaultAsync(ct)).Should().BeNull();
            (await contextA.Transactions.AsNoTracking().CountAsync(ct)).Should().Be(1, "only space A's own row is visible");
            (await contextA.Payees.AsNoTracking().CountAsync(ct)).Should().Be(1, "only space A's own payee is visible");
            (await contextA.Transactions.Where(t => t.Id == inB.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.AmountMinor, -1L), ct)).Should().Be(0);
            (await contextA.Transactions.Where(t => t.Id == inB.Id).ExecuteDeleteAsync(ct)).Should().Be(0);
            (await contextA.Payees.Where(p => p.Id == payeeB).ExecuteDeleteAsync(ct)).Should().Be(0);
        }

        // A tracked delete of a stub that carries tenant A and the id of tenant B's row: keyed on id and tenant, so no row is affected.
        await using (var contextA = h.Context(Space))
        {
            var stub = LedgerTransaction.Record(
                Space, accountA, Currency.FromCode("EUR"), Day, TransactionDirection.Spending, 100, payeeB, TransactionNote.None, CategoryChoice.None, PersonA, Today, inB.Id);
            contextA.Transactions.Attach(stub);
            contextA.Transactions.Remove(stub);

            var act = () => contextA.SaveChangesAsync(ct);

            await act.Should().ThrowAsync<DbUpdateConcurrencyException>("no row matched the id and tenant A");
        }

        await using (var none = new LedgerDbContext(h.NewOptions(), new TestCurrentTenant { Resolution = TenantResolution.NoTenant }))
        {
            (await none.Transactions.AsNoTracking().CountAsync(ct)).Should().Be(0);
            (await none.Payees.AsNoTracking().CountAsync(ct)).Should().Be(0);
        }

        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore, "tenant B's transaction exists, unchanged");
    }

    [Fact]
    public async Task Another_spaces_list_is_never_reachable()
    {
        // Story 5 "Another space's list is never reachable": the same answer (null) as for a missing account, also with a cursor.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        await h.OpenAccountAsync(OtherSpace, ct);
        for (var i = 0; i < 12; i++)
        {
            h.Clock.Advance(Duration.FromSeconds(1));
            await h.AddOkAsync(Space, Tx(accountA, 100 + i, date: new LocalDate(2026, 12, 8)), ct);
        }

        var page = (await h.ListTransactionsAsync(Space, accountA, ct, 10))!;
        page.NextCursor.Should().NotBeNull();

        (await h.ListTransactionsAsync(OtherSpace, accountA, ct, 10)).Should().BeNull();
        (await h.ListTransactionsAsync(OtherSpace, accountA, ct, 10, page.NextCursor)).Should().BeNull();
        (await h.ListTransactionsAsync(OtherSpace, Guid.CreateVersion7(), ct, 10)).Should().BeNull("the same as for a missing account");
    }

    [Fact]
    public async Task A_cursor_of_space_A_used_on_space_Bs_own_account_only_positions_within_B()
    {
        // Story 5 and M413-01 (b): a cursor from space A's list positions within B's own account and returns none of A's rows (M413-05 (c): positions only).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct, "Everyday B", "EUR", 50000);
        var idsOfA = new List<Guid>();
        for (var i = 0; i < 12; i++)
        {
            h.Clock.Advance(Duration.FromSeconds(1));
            idsOfA.Add((await h.AddOkAsync(Space, Tx(accountA, 100 + i, date: new LocalDate(2026, 12, 8)), ct)).Id);
        }

        var cursor = (await h.ListTransactionsAsync(Space, accountA, ct, 10))!.NextCursor;
        h.Clock.Advance(Duration.FromSeconds(1));
        await h.AddOkAsync(OtherSpace, Tx(accountB, 400, date: new LocalDate(2026, 12, 9)), ct);
        await h.AddOkAsync(OtherSpace, Tx(accountB, 300, date: new LocalDate(2026, 12, 8)), ct);
        var older = await h.AddOkAsync(OtherSpace, Tx(accountB, 200, date: new LocalDate(2026, 12, 7)), ct);
        var oldest = await h.AddOkAsync(OtherSpace, Tx(accountB, 100, date: new LocalDate(2026, 12, 2)), ct);

        var page = (await h.ListTransactionsAsync(OtherSpace, accountB, ct, 10, cursor))!;

        page.Items.Select(i => i.Id).Should().Equal(older.Id, oldest.Id);
        page.Items.Select(i => i.Id).Should().NotContain(idsOfA);
        page.Items.Select(i => i.BalanceAfter.AmountMinor).Should().Equal(49700L, 49900L);
        page.Balance.AmountMinor.Should().Be(49000);
    }

    [Fact]
    public async Task Two_spaces_balances_do_not_mix()
    {
        // Story 5 "Two spaces' balances do not mix": both receive 20 transactions in parallel; each balance is its own account's
        // opening balance plus its own transactions.
        var ct = TestContext.Current.CancellationToken;
        // The pool is 24 (the container is shared by parallel test classes): the 40 adds start together, the ones beyond 24 wait for a free connection.
        await using var h = await StartAsync(pg, ct, servicePoolSize: 24);
        var accountA = await h.OpenAccountAsync(Space, ct, "Everyday", "EUR", 100000);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct, "Everyday", "EUR", 100000);
        await h.WarmPoolAsync(24, ct);

        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = new List<Task<TransactionCommandResult>>();
        for (var i = 0; i < 20; i++)
        {
            tasks.Add(AddAfterAsync(h, go.Task, Space, accountA, 100 + i, ct));
            tasks.Add(AddAfterAsync(h, go.Task, OtherSpace, accountB, 1000 + i, ct));
        }

        go.SetResult();
        var results = await Task.WhenAll(tasks);

        results.Should().OnlyContain(r => r.Outcome == TransactionOutcome.Succeeded);
        (await h.BalanceOfAsync(Space, accountA, ct)).Should().Be(100000 - Enumerable.Range(0, 20).Sum(i => 100L + i));
        (await h.BalanceOfAsync(OtherSpace, accountB, ct)).Should().Be(100000 - Enumerable.Range(0, 20).Sum(i => 1000L + i));
        (await h.BalanceOfAsync(Space, accountA, ct)).Should().Be(await h.ExpectedBalanceAsync(accountA, ct));
        (await h.BalanceOfAsync(OtherSpace, accountB, ct)).Should().Be(await h.ExpectedBalanceAsync(accountB, ct));
    }

    private static async Task<TransactionCommandResult> AddAfterAsync(
        LedgerHarness h, Task go, TenantId tenant, Guid account, long minor, CancellationToken ct)
    {
        await go;
        return await Task.Run(() => h.AddTransactionAsync(tenant, Tx(account, minor), ct), ct);
    }

    [Fact]
    public async Task The_same_payee_text_in_two_spaces_is_two_payees()
    {
        // Story 1 and M413-01: a payee is per space; space B never reuses or reads space A's payee row.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct);

        await h.AddOkAsync(Space, Tx(accountA, payee: "ACME"), ct);
        await h.AddOkAsync(OtherSpace, Tx(accountB, payee: "ACME"), ct);

        var payees = await h.StoredPayeesAsync(ct);
        payees.Should().HaveCount(2);
        payees.Should().Contain($"{Space}/ACME").And.Contain($"{OtherSpace}/ACME");
        var stored = await h.StoredTransactionsAsync(ct);
        stored.Select(t => t.PayeeId).Distinct().Should().HaveCount(2, "each transaction points at its own space's payee");
    }

    [Theory]
    [InlineData("account", "fk_transactions_account")]
    [InlineData("payee", "fk_transactions_payee")]
    public async Task The_composite_foreign_keys_refuse_a_cross_space_row_in_the_database(string foreign, string constraint)
    {
        // M413-01 (d) / R-413-4: a row of space A that points at space B's account or payee is refused by the database (23503), as the owner.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct);
        await h.AddOkAsync(Space, Tx(accountA, payee: "Payee A"), ct);
        await h.AddOkAsync(OtherSpace, Tx(accountB, payee: "Payee B"), ct);
        var stored = await h.StoredTransactionsAsync(ct);
        var payeeA = stored.Single(t => t.TenantId == Space.Value).PayeeId!.Value;
        var payeeB = stored.Single(t => t.TenantId == OtherSpace.Value).PayeeId!.Value;
        var account = foreign == "account" ? accountB : accountA;
        var payee = foreign == "payee" ? payeeB : payeeA;

        var act = async () =>
        {
            await using var connection = new NpgsqlConnection(h.OwnerConnectionString);
            await connection.OpenAsync(ct);
            await using var insert = new NpgsqlCommand(
                "INSERT INTO ledger.transactions (id, tenant_id, account_id, kind, payee_id, occurred_on, amount_minor, currency, note, " +
                "created_by, last_edited_by, created_at, version, deleted_at, undo_until, undo_extensions) " +
                "VALUES (@id, @tenant, @account, 'ordinary', @payee, DATE '2026-12-10', -100, 'EUR', NULL, @actor, @actor, now(), 1, NULL, NULL, 0)",
                connection);
            insert.Parameters.AddWithValue("id", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("tenant", Space.Value);
            insert.Parameters.AddWithValue("account", account);
            insert.Parameters.AddWithValue("payee", payee);
            insert.Parameters.AddWithValue("actor", PersonA.Value);
            await insert.ExecuteNonQueryAsync(ct);
        };

        var thrown = await act.Should().ThrowAsync<PostgresException>();
        thrown.Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);
        thrown.Which.ConstraintName.Should().Be(constraint);
        (await h.StoredTransactionsAsync(ct)).Should().HaveCount(2, "the cross-space row was not stored");
    }
}
