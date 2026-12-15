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
/// Issue #394, G1 Story 5 "Parallel adjustments and writes on one account never lose a balance" (NFR-394-a) and G3 M394-02 (f), as the real
/// <c>decisya_ledger</c> role on a migrated Postgres 18 database, 20 rounds each on fresh spaces, every request in its own DI scope and
/// context, all released together: 16 set-balance writes (half sent with the balance their caller just read, half with a stale one) run
/// beside 8 adds and 8 deletes on an account with 20 seeded transactions around its opening anchor. No request ends in an exception (no 40P01),
/// every refusal is a "balance changed", "balance unchanged", not-found or "balance out of range", the balance in every successful answer
/// equals the new balance that request sent, and the balance read afterwards equals the opening balance plus the signed sum of the live
/// transactions on or after the opening date. The second test is the race of method 2 (the #393 correction) against method 1 on an account
/// without transactions: exactly one wins. The HTTP half (one round, no 5xx) is in <c>LedgerEndpointPostgresTests</c>.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerBalanceAdjustmentParallelTests(PostgresFixture pg)
{
    private const int Rounds = 20;
    private const int PoolSize = 24;

    private static bool IsAllowedRefusal(TransactionOutcome outcome) =>
        outcome is TransactionOutcome.NotFound
            or TransactionOutcome.BalanceChanged
            or TransactionOutcome.BalanceUnchanged
            or TransactionOutcome.BalanceOutOfRange
            or TransactionOutcome.TransactionChanged;

    private readonly record struct Attempt(string Tag, TransactionOutcome? Outcome, string? Failure, long NewMinor = 0, long? AnswerBalance = null);

    private static string FailureText(Exception ex)
    {
        var postgres = ex as PostgresException ?? ex.InnerException as PostgresException;
        return postgres is null ? ex.GetType().Name : $"{ex.GetType().Name} {postgres.SqlState}";
    }

    private static TaskCompletionSource NewGate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static PersonId By(int k) => k % 2 == 0 ? PersonA : PersonB;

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

    private static async Task<Attempt> AdjustAsync(
        string tag, Task go, LedgerHarness h, TenantId tenant, Guid account, int k, bool fresh, CancellationToken ct)
    {
        await go;
        var newMinor = 0L;
        try
        {
            var result = await Task.Run(async () =>
            {
                var seen = await h.BalanceOfAsync(tenant, account, ct);
                newMinor = seen + 1000 + k;
                var expected = fresh ? seen : seen - 1;
                return await h.SetBalanceAsync(tenant, account, newMinor, expected, ct, By(k));
            });
            return new Attempt(tag, result.Outcome, null, newMinor, result.Adjustment?.Balance.AmountMinor);
        }
        catch (Exception ex)
        {
            return new Attempt(tag, null, FailureText(ex), newMinor);
        }
    }

    [Fact]
    public async Task Parallel_adjustments_with_adds_and_deletes_on_one_account_never_lose_a_balance()
    {
        // NFR-394-a: 16 adjustments with 8 adds and 8 deletes, 20 rounds on fresh spaces.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(PoolSize, ct);
        var totalSucceeded = 0;

        for (var round = 1; round <= Rounds; round++)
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
                tasks.Add(AdjustAsync($"adjust-{k}", go.Task, h, tenant, account, k, fresh: k % 2 == 0, ct));
            }

            for (var i = 0; i < 8; i++)
            {
                var k = i;
                var input = new TxInput(
                    account, Anchor.PlusDays(2 + (k % 5)), 700 + k, k % 2 == 0 ? TransactionDirection.Income : TransactionDirection.Spending, "EUR", "P" + (k % 3));
                tasks.Add(RunAsync($"add-{k}", go.Task, () => h.AddTransactionAsync(tenant, input, ct, By(k))));
            }

            for (var i = 0; i < 8; i++)
            {
                var k = i;
                var target = seeded[k];
                tasks.Add(RunAsync($"delete-{k}", go.Task, () => h.DeleteTransactionAsync(tenant, target.Id, ct, By(k))));
            }

            tasks.Count.Should().Be(32);
            go.SetResult();
            var attempts = await Task.WhenAll(tasks);

            attempts.Where(a => a.Failure is not null).Select(a => $"{a.Tag}: {a.Failure}").Should().BeEmpty($"{context}: no request ends in an exception, no 40P01");
            attempts.Where(a => a.Outcome is { } o && o != TransactionOutcome.Succeeded).Select(a => a.Outcome!.Value)
                .Should().OnlyContain(o => IsAllowedRefusal(o), $"{context}: every refusal is balance changed, unchanged, not found or out of range");
            attempts.Where(a => a.Tag.StartsWith("add-", StringComparison.Ordinal) || a.Tag.StartsWith("delete-", StringComparison.Ordinal))
                .Should().OnlyContain(a => a.Outcome == TransactionOutcome.Succeeded, $"{context}: an add or a delete touching distinct rows is never refused");

            var wins = attempts.Where(a => a.Tag.StartsWith("adjust-", StringComparison.Ordinal) && a.Outcome == TransactionOutcome.Succeeded).ToList();
            wins.Should().OnlyContain(a => a.AnswerBalance == a.NewMinor, $"{context}: the balance in a successful answer equals the new balance that request sent");
            totalSucceeded += wins.Count;
            var added = attempts.Count(a => a.Tag.StartsWith("add-", StringComparison.Ordinal) && a.Outcome == TransactionOutcome.Succeeded);

            // The balance equals the opening balance plus the signed sum of the live transactions on or after the anchor (adjustments included).
            var expected = await h.ExpectedBalanceAsync(account, ct);
            (await h.BalanceOfAsync(tenant, account, ct)).Should().Be(expected, context);
            (await h.ListTransactionsAsync(tenant, account, ct, 100))!.Balance.AmountMinor.Should().Be(expected, context);

            // None lost, none duplicated; an adjustment holds no payee; the audit holds one record per successful write.
            var accountText = account.ToString("D");
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM ledger.transactions WHERE account_id = '{accountText}'::uuid AND kind = 'balance_adjustment'", ct))
                .Should().Be(wins.Count, $"{context}: every successful adjustment is stored exactly once");
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM ledger.transactions WHERE account_id = '{accountText}'::uuid AND kind = 'balance_adjustment' AND (payee_id IS NOT NULL OR note IS NOT NULL)", ct))
                .Should().Be(0, context);
            (await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE account_id = '{accountText}'::uuid", ct))
                .Should().Be(20 + added + wins.Count, context);
            var actions = await h.AuditActionsAsync(tenant, ct);
            actions.Count(a => a == "ledger.transaction.balance_adjustment_create").Should().Be(wins.Count, context);
            actions.Count(a => a == "ledger.transaction.create").Should().Be(20 + added, $"{context}: an adjustment never also writes the ordinary create");
            actions.Count(a => a == "ledger.transaction.delete").Should().Be(8, context);
        }

        totalSucceeded.Should().BeGreaterThan(0, "the matrix must exercise a successful adjustment, or it proves nothing about the answer's balance");
    }

    [Fact]
    public async Task The_correction_of_the_opening_balance_and_a_set_balance_on_an_account_without_transactions_never_both_win()
    {
        // M394-02 (f): exactly one wins. Either the correction commits and the adjustment gets "balance changed", or the adjustment commits and the
        // correction gets "account has transactions". The account never ends with a transaction and a changed opening balance from one race. 20 rounds.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, servicePoolSize: PoolSize);
        await h.WarmPoolAsync(4, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"round {round}";
            var tenant = TenantId.New();
            var account = await h.OpenAccountAsync(tenant, ct);
            var go = NewGate();
            var adjust = Task.Run(async () =>
            {
                await go.Task;
                return await h.SetBalanceAsync(tenant, account, 150000, 100000, ct, PersonA);
            });
            var correct = Task.Run(async () =>
            {
                await go.Task;
                return await h.CorrectAsync(tenant, account, "EUR", 120000, Anchor, ct);
            });
            go.SetResult();
            var adjusted = await adjust;
            var corrected = await correct;

            var rows = await h.CountAsOwnerAsync($"SELECT count(*) FROM ledger.transactions WHERE account_id = '{account:D}'::uuid", ct);
            var opening = await h.CountAsOwnerAsync($"SELECT opening_balance_minor FROM ledger.accounts WHERE id = '{account:D}'::uuid", ct);
            if (adjusted.Outcome == TransactionOutcome.Succeeded)
            {
                corrected.Outcome.Should().Be(LedgerOutcome.AccountHasTransactions, context);
                rows.Should().Be(1, context);
                opening.Should().Be(100000, $"{context}: the opening balance was not changed");
                (await h.BalanceOfAsync(tenant, account, ct)).Should().Be(150000, context);
            }
            else
            {
                adjusted.Outcome.Should().Be(TransactionOutcome.BalanceChanged, context);
                corrected.Outcome.Should().Be(LedgerOutcome.Succeeded, context);
                rows.Should().Be(0, context);
                opening.Should().Be(120000, context);
                (await h.BalanceOfAsync(tenant, account, ct)).Should().Be(120000, context);
            }

            (await h.BalanceOfAsync(tenant, account, ct)).Should().Be(await h.ExpectedBalanceAsync(account, ct), context);
        }
    }
}
