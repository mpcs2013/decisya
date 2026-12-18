using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Npgsql;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Story 7 and Story 3b "Parallel opposite moves" (NFR-98; G3 M413-03 (c), (d)), as the real
/// <c>decisya_ledger</c> role on a migrated Postgres 18 database, 20 rounds each on fresh spaces, every request in its own
/// DI scope and context, all released together: 40 parallel adds, edits, deletes and undos on one account; the same with
/// reads in between (0 torn reads); two accounts with moves in both directions mixed with other writes; opposite moves
/// alone; the first use of one payee in parallel; the account's deletion against its first transaction. After each round
/// the balance equals the opening balance plus the signed sum of the live transactions dated on or after the opening date,
/// no request ended in an exception (no 40P01), no transaction is lost or duplicated and the audit holds exactly one
/// record per successful write. The HTTP half (one round, no 5xx) is pass B2b.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerTransactionParallelTests(PostgresFixture pg)
{
    private const int Rounds = 20;

    /// <summary>
    /// The handlers' role's pool size in every test of this class: the container is shared by parallel test classes (max_connections 300),
    /// so a harness never holds more than 24 connections. The 40 requests of a round still all start together and contend for the same
    /// book and account locks; the ones beyond 24 wait for a free connection before their handler starts, which never hides a lock
    /// wait (a lock holder always owns its connection, so the wait ends).
    /// </summary>
    private const int PoolSize = 24;

    /// <summary>The refusals G1 Story 7 allows under parallel writes: a not-found, a <c>transaction_changed</c> or a <c>balance_out_of_range</c>.</summary>
    private static bool IsAllowedRefusal(TransactionOutcome outcome) =>
        outcome == TransactionOutcome.NotFound
        || outcome == TransactionOutcome.TransactionChanged
        || outcome == TransactionOutcome.BalanceOutOfRange;

    private readonly record struct Attempt(string Tag, TransactionOutcome? Outcome, string? Failure);

    private static string FailureText(Exception ex)
    {
        var postgres = ex as PostgresException ?? ex.InnerException as PostgresException;
        return postgres is null ? ex.GetType().Name : $"{ex.GetType().Name} {postgres.SqlState}";
    }

    private static async Task<Attempt> RunAsync(string tag, Task go, Func<Task<TransactionCommandResult>> operation)
    {
        await go;
        try
        {
            var result = await Task.Run(operation);
            return new Attempt(tag, result.Outcome, null);
        }
        catch (Exception ex)
        {
            return new Attempt(tag, null, FailureText(ex));
        }
    }

    private static TaskCompletionSource NewGate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static PersonId By(int k) => k % 2 == 0 ? PersonA : PersonB;

    private static int Succeeded(IEnumerable<Attempt> attempts, string tagPrefix) =>
        attempts.Count(a => a.Tag.StartsWith(tagPrefix, StringComparison.Ordinal) && a.Outcome == TransactionOutcome.Succeeded);

    private static long Signed(TransactionListItemDto item) =>
        item.Direction == TransactionDirections.Income ? item.Amount.AmountMinor : -item.Amount.AmountMinor;

    private static string AnchorText => "2026-12-01";

    // ---- Story 7: one account ----

    private static async Task OneAccountRoundAsync(LedgerHarness h, int round, bool withReads, CancellationToken ct)
    {
        var context = $"round {round}";
        var tenant = TenantId.New();
        var account = await h.OpenAccountAsync(tenant, ct);
        var seeded = new List<TransactionDto>();
        for (var i = 0; i < 20; i++)
        {
            h.Clock.Advance(Duration.FromMilliseconds(1));
            var date = i < 8 ? Anchor.PlusDays(-1 - i) : Anchor.PlusDays(i % 10);
            var direction = i % 2 == 0 ? TransactionDirection.Spending : TransactionDirection.Income;
            seeded.Add(await h.AddOkAsync(tenant, new TxInput(account, date, 100 + i, direction, "EUR", "Seed"), ct, PersonA));
        }

        var go = NewGate();
        var tasks = new List<Task<Attempt>>();
        for (var i = 0; i < 16; i++)
        {
            var k = i;
            var date = k % 3 == 0 ? Anchor.PlusDays(-2) : Anchor.PlusDays(2 + (k % 8));
            var input = new TxInput(account, date, 1000 + k, k % 2 == 0 ? TransactionDirection.Income : TransactionDirection.Spending, "EUR", "P" + (k % 5));
            tasks.Add(RunAsync($"add-{k}", go.Task, () => h.AddTransactionAsync(tenant, input, ct, By(k))));
        }

        for (var i = 0; i < 10; i++)
        {
            var k = i;
            var target = seeded[k];
            var date = k < 8 ? Anchor.PlusDays(3) : Anchor.PlusDays(-3);
            var input = new TxInput(account, date, 5000 + k, k % 2 == 0 ? TransactionDirection.Income : TransactionDirection.Spending, "EUR", "Seed");
            tasks.Add(RunAsync($"edit-{k}", go.Task, () => h.EditTransactionAsync(tenant, target.Id, target.VersionOf(), input, ct, By(k))));
        }

        for (var i = 5; i < 15; i++)
        {
            var k = i;
            var target = seeded[k];
            tasks.Add(RunAsync($"delete-{k}", go.Task, () => h.DeleteTransactionAsync(tenant, target.Id, ct, By(k))));
        }

        for (var i = 10; i < 14; i++)
        {
            var k = i;
            var target = seeded[k];
            tasks.Add(RunAsync($"undo-{k}", go.Task, () => h.UndoDeleteAsync(tenant, target.Id, ct, By(k))));
        }

        tasks.Count.Should().Be(40);

        var reads = new List<Task<string?>>();
        if (withReads)
        {
            for (var i = 0; i < 20; i++)
            {
                reads.Add(ReadAsync(h, go.Task, tenant, account, ct));
            }
        }

        go.SetResult();
        var attempts = await Task.WhenAll(tasks);
        var readProblems = await Task.WhenAll(reads);

        attempts.Where(a => a.Failure is not null).Select(a => $"{a.Tag}: {a.Failure}").Should().BeEmpty($"{context}: no request ends in an exception");
        readProblems.Where(p => p is not null).Should().BeEmpty($"{context}: 0 torn reads");
        attempts.Where(a => a.Outcome is { } o && o != TransactionOutcome.Succeeded).Select(a => a.Outcome!.Value)
            .Should().OnlyContain(o => IsAllowedRefusal(o), $"{context}: every refusal is a not-found, a transaction_changed or a balance_out_of_range");

        var added = Succeeded(attempts, "add-");
        var edited = Succeeded(attempts, "edit-");
        var deleted = Succeeded(attempts, "delete-");
        var undone = Succeeded(attempts, "undo-");

        // The balance equals the opening balance plus the signed sum of the live transactions on or after the anchor, read afterwards.
        var expected = await h.ExpectedBalanceAsync(account, ct);
        (await h.BalanceOfAsync(tenant, account, ct)).Should().Be(expected, context);
        (await h.ListTransactionsAsync(tenant, account, ct, 100))!.Balance.AmountMinor.Should().Be(expected, context);

        // None lost, none duplicated.
        var accountText = account.ToString("D");
        (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE account_id = '{accountText}'::uuid", ct))
            .Should().Be(20 + added, $"{context}: every add stored exactly once, nothing purged");
        (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE account_id = '{accountText}'::uuid AND deleted_at IS NULL", ct))
            .Should().Be(20 + added - deleted + undone, context);
        (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE account_id = '{accountText}'::uuid AND deleted_at IS NOT NULL", ct))
            .Should().Be(deleted - undone, context);
        (await h.ListAllAsync(tenant, account, ct, 100)).Select(i => i.Id).Distinct().Should().HaveCount(20 + added - deleted + undone, context);

        // One audit record per successful write and none for a refusal.
        var actions = await h.AuditActionsAsync(tenant, ct);
        actions.Count(a => a == "ledger.transaction.create").Should().Be(20 + added, context);
        actions.Count(a => a == "ledger.transaction.update").Should().Be(edited, context);
        actions.Count(a => a == "ledger.transaction.delete").Should().Be(deleted, context);
        actions.Count(a => a == "ledger.transaction.undo").Should().Be(undone, context);
        actions.Count(a => a.StartsWith("ledger.transaction.", StringComparison.Ordinal)).Should().Be(20 + added + edited + deleted + undone, context);
    }

    /// <summary>One register read: one page of up to 100 lines; its current balance must be the sum of its own counting lines (one snapshot).</summary>
    private static async Task<string?> ReadAsync(LedgerHarness h, Task go, TenantId tenant, Guid account, CancellationToken ct)
    {
        await go;
        try
        {
            var page = await Task.Run(() => h.ListTransactionsAsync(tenant, account, ct, 100));
            var counting = page!.Items.Where(i => string.CompareOrdinal(i.Date, AnchorText) >= 0).ToList();
            var expected = 100000 + counting.Sum(i => Signed(i));
            if (page.Balance.AmountMinor != expected)
            {
                return "the page's balance disagrees with its own lines";
            }

            if (counting.Count > 0 && counting[0].BalanceAfter.AmountMinor != page.Balance.AmountMinor)
            {
                return "the newest counting line disagrees with the page's balance";
            }

            return null;
        }
        catch (Exception ex)
        {
            return FailureText(ex);
        }
    }

    [Fact]
    public async Task Parallel_adds_edits_deletes_and_undos_on_one_account()
    {
        // Story 7 scenario 1 (NFR-98; M413-03 (c)): 40 requests (16 adds, 10 edits, 10 deletes, 4 undos), 20 rounds on fresh spaces.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(PoolSize, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            await OneAccountRoundAsync(h, round, withReads: false, ct);
        }
    }

    [Fact]
    public async Task The_same_with_reads_in_between()
    {
        // Story 7 "The same, with reads in between" (NFR-98; M413-03 (d)): every register read is internally consistent, in 0 of 20 rounds torn.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(PoolSize, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            await OneAccountRoundAsync(h, round, withReads: true, ct);
        }
    }

    // ---- Story 3b / Story 7: moves ----

    [Fact]
    public async Task Parallel_opposite_moves_never_lose_a_balance()
    {
        // Story 3b "Parallel opposite moves never lose a balance" (NFR-98; M413-03 (a), (c)): accounts A and B in the same currency, each with
        // 10 transactions; 10 moves A to B and 10 moves B to A, no deadlock, no 5xx; 20 rounds.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(PoolSize, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"round {round}";
            var tenant = TenantId.New();
            var a = await h.OpenAccountAsync(tenant, ct, "A", "EUR", 100000);
            var b = await h.OpenAccountAsync(tenant, ct, "B", "EUR", 50000);
            var seededA = new List<TransactionDto>();
            var seededB = new List<TransactionDto>();
            for (var i = 0; i < 10; i++)
            {
                h.Clock.Advance(Duration.FromMilliseconds(1));
                var date = i < 3 ? Anchor.PlusDays(-1 - i) : Anchor.PlusDays(i);
                seededA.Add(await h.AddOkAsync(tenant, new TxInput(a, date, 100 + i, TransactionDirection.Spending, "EUR", "Seed"), ct));
                seededB.Add(await h.AddOkAsync(tenant, new TxInput(b, date, 200 + i, TransactionDirection.Income, "EUR", "Seed"), ct));
            }

            var go = NewGate();
            var tasks = new List<Task<Attempt>>();
            for (var i = 0; i < 10; i++)
            {
                var k = i;
                var fromA = seededA[k];
                var fromB = seededB[k];
                var dateA = Anchor.PlusDays(k < 3 ? -1 - k : k);
                tasks.Add(RunAsync($"move-ab-{k}", go.Task, () => h.EditTransactionAsync(
                    tenant, fromA.Id, fromA.VersionOf(), new TxInput(b, dateA, 100 + k, TransactionDirection.Spending, "EUR", "Seed"), ct, By(k))));
                tasks.Add(RunAsync($"move-ba-{k}", go.Task, () => h.EditTransactionAsync(
                    tenant, fromB.Id, fromB.VersionOf(), new TxInput(a, dateA, 200 + k, TransactionDirection.Income, "EUR", "Seed"), ct, By(k + 1))));
            }

            go.SetResult();
            var attempts = await Task.WhenAll(tasks);

            attempts.Where(x => x.Failure is not null).Select(x => $"{x.Tag}: {x.Failure}").Should().BeEmpty($"{context}: no deadlock, no 5xx");
            attempts.Should().OnlyContain(x => x.Outcome == TransactionOutcome.Succeeded, $"{context}: the moves touch 20 distinct transactions");
            (await h.BalanceOfAsync(tenant, a, ct)).Should().Be(await h.ExpectedBalanceAsync(a, ct), context);
            (await h.BalanceOfAsync(tenant, b, ct)).Should().Be(await h.ExpectedBalanceAsync(b, ct), context);
            var aId = a.ToString("D");
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE account_id = '{aId}'::uuid", ct)).Should().Be(10, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE tenant_id = '{tenant}'::uuid", ct))
                .Should().Be(20, $"{context}: none lost, none duplicated (this round's space)");
            (await h.AuditActionsAsync(tenant, ct)).Count(x => x == "ledger.transaction.update").Should().Be(20, context);
        }
    }

    [Fact]
    public async Task Parallel_moves_between_two_accounts_with_other_writes()
    {
        // Story 7 "Parallel moves between two accounts, with other writes" (Q5; NFR-98; M413-03 (a), (c)): A (EUR) and B (JPY), 10 transactions each;
        // 10 moves A to B and 10 moves B to A (amounts restated in the destination's currency), 10 adds, 5 edits, 5 deletes; 20 rounds.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(PoolSize, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"round {round}";
            var tenant = TenantId.New();
            var a = await h.OpenAccountAsync(tenant, ct, "A", "EUR", 100000);
            var b = await h.OpenAccountAsync(tenant, ct, "B", "JPY", 500000);
            var seededA = new List<TransactionDto>();
            var seededB = new List<TransactionDto>();
            for (var i = 0; i < 10; i++)
            {
                h.Clock.Advance(Duration.FromMilliseconds(1));
                var date = i < 3 ? Anchor.PlusDays(-1 - i) : Anchor.PlusDays(i);
                seededA.Add(await h.AddOkAsync(tenant, new TxInput(a, date, 100 + i, TransactionDirection.Spending, "EUR", "Seed"), ct));
                seededB.Add(await h.AddOkAsync(tenant, new TxInput(b, date, 1000 + i, TransactionDirection.Spending, "JPY", "Seed"), ct));
            }

            var go = NewGate();
            var tasks = new List<Task<Attempt>>();
            for (var i = 0; i < 10; i++)
            {
                var k = i;
                var fromA = seededA[k];
                var fromB = seededB[k];
                var date = Anchor.PlusDays(k < 3 ? -1 - k : k);
                tasks.Add(RunAsync($"move-ab-{k}", go.Task, () => h.EditTransactionAsync(
                    tenant, fromA.Id, fromA.VersionOf(), new TxInput(b, date, 2000 + k, TransactionDirection.Spending, "JPY", "Seed"), ct, By(k))));
                tasks.Add(RunAsync($"move-ba-{k}", go.Task, () => h.EditTransactionAsync(
                    tenant, fromB.Id, fromB.VersionOf(), new TxInput(a, date, 300 + k, TransactionDirection.Spending, "EUR", "Seed"), ct, By(k + 1))));
                var target = k % 2 == 0 ? a : b;
                var currency = k % 2 == 0 ? "EUR" : "JPY";
                tasks.Add(RunAsync($"add-{k}", go.Task, () => h.AddTransactionAsync(
                    tenant, new TxInput(target, Anchor.PlusDays(1 + k), 400 + k, TransactionDirection.Income, currency, "P" + (k % 3)), ct, By(k))));
            }

            for (var k = 0; k < 3; k++)
            {
                var edited = seededA[k];
                tasks.Add(RunAsync($"edit-a{k}", go.Task, () => h.EditTransactionAsync(
                    tenant, edited.Id, edited.VersionOf(), new TxInput(a, Anchor.PlusDays(5), 9000 + k, TransactionDirection.Income, "EUR", "Seed"), ct)));
            }

            for (var k = 0; k < 2; k++)
            {
                var edited = seededB[k];
                tasks.Add(RunAsync($"edit-b{k}", go.Task, () => h.EditTransactionAsync(
                    tenant, edited.Id, edited.VersionOf(), new TxInput(b, Anchor.PlusDays(5), 90000 + k, TransactionDirection.Income, "JPY", "Seed"), ct)));
            }

            for (var k = 5; k < 8; k++)
            {
                var doomed = seededA[k];
                tasks.Add(RunAsync($"delete-a{k}", go.Task, () => h.DeleteTransactionAsync(tenant, doomed.Id, ct)));
            }

            for (var k = 5; k < 7; k++)
            {
                var doomed = seededB[k];
                tasks.Add(RunAsync($"delete-b{k}", go.Task, () => h.DeleteTransactionAsync(tenant, doomed.Id, ct)));
            }

            tasks.Count.Should().Be(40);
            go.SetResult();
            var attempts = await Task.WhenAll(tasks);

            attempts.Where(x => x.Failure is not null).Select(x => $"{x.Tag}: {x.Failure}").Should().BeEmpty($"{context}: no deadlock, no 5xx");
            attempts.Where(x => x.Outcome is { } o && o != TransactionOutcome.Succeeded).Select(x => x.Outcome!.Value)
                .Should().OnlyContain(o => IsAllowedRefusal(o), context);
            string[] uncontested =
            [
                "move-ab-3", "move-ab-4", "move-ab-8", "move-ab-9", "move-ba-2", "move-ba-3", "move-ba-4", "move-ba-7", "move-ba-8", "move-ba-9",
            ];
            attempts.Where(x => uncontested.Contains(x.Tag)).Should().OnlyContain(
                x => x.Outcome == TransactionOutcome.Succeeded, $"{context}: a move that no edit or delete targets always succeeds");
            attempts.Where(x => x.Tag.StartsWith("add-", StringComparison.Ordinal)).Should().OnlyContain(
                x => x.Outcome == TransactionOutcome.Succeeded, $"{context}: adds are never refused");

            var added = Succeeded(attempts, "add-");
            var deleted = Succeeded(attempts, "delete-");
            var updates = Succeeded(attempts, "move-") + Succeeded(attempts, "edit-");

            // Each balance is its own opening balance plus the signed sum of its own live transactions on or after its anchor, in its own currency.
            (await h.BalanceOfAsync(tenant, a, ct)).Should().Be(await h.ExpectedBalanceAsync(a, ct), context);
            (await h.BalanceOfAsync(tenant, b, ct)).Should().Be(await h.ExpectedBalanceAsync(b, ct), context);
            (await h.ListTransactionsAsync(tenant, a, ct, 100))!.Balance.AmountMinor.Should().Be(await h.ExpectedBalanceAsync(a, ct), context);
            (await h.ListTransactionsAsync(tenant, b, ct, 100))!.Balance.AmountMinor.Should().Be(await h.ExpectedBalanceAsync(b, ct), context);

            // No half-move: every row's currency is its account's; none lost, none duplicated.
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM ledger.transactions t JOIN ledger.accounts x ON x.id = t.account_id WHERE t.tenant_id = '{tenant}'::uuid AND t.currency <> x.currency", ct))
                .Should().Be(0, $"{context}: no transaction holds the other account's currency");
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE tenant_id = '{tenant}'::uuid", ct)).Should().Be(20 + added, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE tenant_id = '{tenant}'::uuid AND deleted_at IS NULL", ct))
                .Should().Be(20 + added - deleted, context);

            var actions = await h.AuditActionsAsync(tenant, ct);
            actions.Count(x => x == "ledger.transaction.create").Should().Be(20 + added, context);
            actions.Count(x => x == "ledger.transaction.update").Should().Be(updates, context);
            actions.Count(x => x == "ledger.transaction.delete").Should().Be(deleted, context);
        }
    }

    // ---- Story 7: the payee race ----

    [Fact]
    public async Task Two_adds_of_the_same_new_payee()
    {
        // Story 7 "Two adds of the same new payee" (Q1 B; M413-03 (c)): 16 adds with one new payee name leave exactly 1 payee and 16 transactions
        // pointing at it; 8 adds of "ACME" and 8 of "acme" leave exactly 2 payees, each transaction returning the text entered. The adds
        // run on two accounts of the space, so the account locks do not serialise them; 20 rounds.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(20, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"round {round}";

            // 16 adds of one new name.
            var tenant = TenantId.New();
            var first = await h.OpenAccountAsync(tenant, ct, "One", "EUR", openingMinor: null);
            var second = await h.OpenAccountAsync(tenant, ct, "Two", "EUR", openingMinor: null);
            var go = NewGate();
            var tasks = new List<Task<TransactionCommandResult>>();
            for (var i = 0; i < 16; i++)
            {
                var k = i;
                var account = k % 2 == 0 ? first : second;
                tasks.Add(AddAfterAsync(h, go.Task, tenant, new TxInput(account, Anchor.PlusDays(1), 100 + k, TransactionDirection.Spending, "EUR", "Corner Shop"), ct));
            }

            go.SetResult();
            var results = await Task.WhenAll(tasks);

            results.Should().OnlyContain(r => r.Outcome == TransactionOutcome.Succeeded, $"{context}: no 5xx and no lost transaction");
            var tenantText = tenant.ToString();
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.payees WHERE tenant_id = '{tenantText}'::uuid AND name = 'Corner Shop'", ct))
                .Should().Be(1, $"{context}: exactly one payee row for the exact name");
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM ledger.transactions t JOIN ledger.payees p ON p.id = t.payee_id WHERE t.tenant_id = '{tenantText}'::uuid AND p.name = 'Corner Shop'", ct))
                .Should().Be(16, context);

            // 8 adds of "ACME" and 8 of "acme".
            var other = TenantId.New();
            var firstOther = await h.OpenAccountAsync(other, ct, "One", "EUR", openingMinor: null);
            var secondOther = await h.OpenAccountAsync(other, ct, "Two", "EUR", openingMinor: null);
            var goOther = NewGate();
            var typed = new List<string>();
            var casing = new List<Task<TransactionCommandResult>>();
            for (var i = 0; i < 16; i++)
            {
                var k = i;
                var payee = k % 2 == 0 ? "ACME" : "acme";
                var account = k % 4 < 2 ? firstOther : secondOther;
                typed.Add(payee);
                casing.Add(AddAfterAsync(h, goOther.Task, other, new TxInput(account, Anchor.PlusDays(1), 100 + k, TransactionDirection.Spending, "EUR", payee), ct));
            }

            goOther.SetResult();
            var casingResults = await Task.WhenAll(casing);

            casingResults.Should().OnlyContain(r => r.Outcome == TransactionOutcome.Succeeded, $"{context}: no 5xx and no lost transaction");
            casingResults.Select(r => r.Transaction!.Payee).Should().Equal(typed, $"{context}: each transaction returns the text entered");
            var otherText = other.ToString();
            (await h.QueryAsOwnerAsync($"SELECT name FROM ledger.payees WHERE tenant_id = '{otherText}'::uuid ORDER BY name", ct))
                .Should().Equal("ACME", "acme");
        }
    }

    private static async Task<TransactionCommandResult> AddAfterAsync(
        LedgerHarness h, Task go, TenantId tenant, TxInput input, CancellationToken ct)
    {
        await go;
        return await Task.Run(() => h.AddTransactionAsync(tenant, input, ct));
    }

    // ---- Story 7: the account's deletion against its first transaction ----

    [Fact]
    public async Task A_delete_of_the_account_and_the_first_transaction_at_the_same_time()
    {
        // Story 7 (#393 Story 3, carried): either the deletion succeeds and the add is refused, or the add succeeds and the deletion is refused
        // with "account has transactions"; no transaction is left without its account. 20 rounds.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(4, ct);
        var sawDeletionWin = false;
        var sawAddWin = false;

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"round {round}";
            var tenant = TenantId.New();
            var account = await h.OpenAccountAsync(tenant, ct, openingMinor: null);
            var go = NewGate();
            var add = AddAfterAsync(h, go.Task, tenant, new TxInput(account, Anchor.PlusDays(1), 100, TransactionDirection.Spending), ct);
            var delete = DeleteAccountAfterAsync(h, go.Task, tenant, account, ct);
            go.SetResult();
            var added = await add;
            var deleted = await delete;

            if (added.Outcome == TransactionOutcome.Succeeded)
            {
                sawAddWin = true;
                deleted.Outcome.Should().Be(LedgerOutcome.AccountHasTransactions, context);
                (await h.StoredTransactionsAsync(ct)).Where(t => t.TenantId == tenant.Value).Should().ContainSingle(context);
                (await h.AccountsOfAsync(tenant, ct)).Should().ContainSingle(context);
            }
            else
            {
                sawDeletionWin = true;
                added.Outcome.Should().Be(TransactionOutcome.NotFound, context);
                deleted.Outcome.Should().Be(LedgerOutcome.Succeeded, context);
                (await h.StoredTransactionsAsync(ct)).Where(t => t.TenantId == tenant.Value).Should().BeEmpty(context);
                (await h.AccountsOfAsync(tenant, ct)).Should().BeEmpty(context);
            }
        }

        (sawAddWin || sawDeletionWin).Should().BeTrue();
    }

    private static async Task<AccountCommandResult> DeleteAccountAfterAsync(
        LedgerHarness h, Task go, TenantId tenant, Guid account, CancellationToken ct)
    {
        await go;
        return await Task.Run(() => h.DeleteAsync(tenant, account, ct));
    }
}
