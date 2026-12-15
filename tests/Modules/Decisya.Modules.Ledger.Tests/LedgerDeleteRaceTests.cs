using System.Data.Common;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G1 Story 3 ("A deletion and a create at the limit never pass it"), NFR-92 and G3 M393-03 (b), as the real
/// <c>decisya_ledger</c> role on a migrated Postgres 18 database, 20 rounds on fresh spaces each, every request in its own
/// DI scope and context. Two variants, as G2 says: the ORDERED one holds the delete's commit (and so its lock) while 16
/// creates are released, and proves exactly one create succeeds; the UNORDERED one lets the delete and 16 creates race
/// and proves the space never holds more than 2 accounts, creates in {0, 1} succeed and the audit matches. Then each
/// interleaving of a delete with a rename, a correction and a currency change of the same row: the loser answers the
/// generic not found (or the concurrency exception the API turns into it) or succeeded first, never anything else, and the
/// audit count matches the 2xx count. The HTTP half (one round, no 5xx) is in <c>Decisya.Api.Tests</c>.
/// </summary>
[Trait("Category", "Integration")]
[Collection(LedgerConnectionHeavyCollectionDefinition.Name)]
public sealed class LedgerDeleteRaceTests(PostgresFixture pg)
{
    private const int ParallelCreates = 16;
    private const int Rounds = 20;

    private readonly record struct Attempt(LedgerOutcome? Outcome, string? Failure);

    [Fact]
    public async Task A_deletion_that_holds_the_lock_first_lets_exactly_one_of_16_creates_succeed()
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new CommitGate();
        await using var h = await LedgerHarness.CreateAsync(pg, ct, LedgerFaults.Intercept(gate));
        await h.WarmPoolAsync(ParallelCreates + 2, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"round {round}";
            var tenant = TenantId.New();
            var first = (await h.CreateAccountAsync(tenant, ct, "Seed 0")).AccountId!.Value;
            (await h.CreateAccountAsync(tenant, ct, "Seed 1")).Outcome.Should().Be(LedgerOutcome.Succeeded, context);
            gate.Rearm();

            // The delete takes the book lock, deletes the row and appends its audit record, then waits at its commit.
            var delete = h.DeleteAsync(tenant, first, ct);
            await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);

            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var creates = Enumerable.Range(0, ParallelCreates).Select(i => CreateAfterAsync(h, tenant, go.Task, i, ct)).ToList();
            go.SetResult();
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            gate.Release.SetResult();

            var deleted = await delete.WaitAsync(TimeSpan.FromSeconds(30), ct);
            var results = await Task.WhenAll(creates);

            deleted.Outcome.Should().Be(LedgerOutcome.Succeeded, context);
            results.Where(r => r.Failure is not null).Select(r => r.Failure).Should().BeEmpty(context);
            results.Count(r => r.Outcome == LedgerOutcome.Succeeded).Should().Be(1, $"{context}: exactly 1 create fits the freed place");
            results.Count(r => r.Outcome == LedgerOutcome.LimitReached).Should().Be(ParallelCreates - 1, context);
            (await h.AccountsOfAsync(tenant, ct)).Should().HaveCount(AccountLimits.PerSpace, context);

            var audit = await h.AuditRowsOfAsync(tenant, ct);
            audit.Count(r => r.Action == "ledger.account.delete").Should().Be(1, context);
            audit.Count(r => r.Action == "ledger.account.create").Should().Be(3, $"{context}: 2 seeds and the one create that succeeded");
        }
    }

    [Fact]
    public async Task A_deletion_and_16_creates_at_the_limit_never_pass_it_in_any_order()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await LedgerHarness.CreateAsync(pg, ct);
        await h.WarmPoolAsync(ParallelCreates + 2, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"round {round}";
            var tenant = TenantId.New();
            var first = (await h.CreateAccountAsync(tenant, ct, "Seed 0")).AccountId!.Value;
            (await h.CreateAccountAsync(tenant, ct, "Seed 1")).Outcome.Should().Be(LedgerOutcome.Succeeded, context);

            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var delete = DeleteAfterAsync(h, tenant, first, go.Task, ct);
            var creates = Enumerable.Range(0, ParallelCreates).Select(i => CreateAfterAsync(h, tenant, go.Task, i, ct)).ToList();
            go.SetResult();
            var deleted = await delete;
            var results = await Task.WhenAll(creates);

            deleted.Failure.Should().BeNull(context);
            deleted.Outcome.Should().Be(LedgerOutcome.Succeeded, context);
            results.Where(r => r.Failure is not null).Select(r => r.Failure).Should().BeEmpty($"{context}: no request ends in an exception");

            var succeeded = results.Count(r => r.Outcome == LedgerOutcome.Succeeded);
            succeeded.Should().BeInRange(0, 1, $"{context}: a create succeeds only if it ran after the delete");
            results.Count(r => r.Outcome == LedgerOutcome.LimitReached).Should().Be(ParallelCreates - succeeded, context);

            var stored = await h.AccountsOfAsync(tenant, ct);
            stored.Should().HaveCountLessThanOrEqualTo(AccountLimits.PerSpace, context);
            stored.Should().HaveCount(1 + succeeded, context);

            var audit = await h.AuditRowsOfAsync(tenant, ct);
            audit.Should().HaveCount(2 + 1 + succeeded, $"{context}: 2 seeds, the delete and every create that succeeded");
            audit.Count(r => r.Action == "ledger.account.delete").Should().Be(1, context);
        }
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("correction")]
    [InlineData("currency change")]
    public async Task A_deletion_racing_a_write_to_the_same_row_leaves_a_stable_outcome_and_a_matching_audit_count(string other)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await LedgerHarness.CreateAsync(pg, ct);
        await h.WarmPoolAsync(4, ct);

        for (var round = 1; round <= Rounds; round++)
        {
            var context = $"{other}, round {round}";
            var tenant = TenantId.New();
            var id = (await h.CreateAccountAsync(tenant, ct, "Seed", "EUR", 125000)).AccountId!.Value;

            var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var delete = DeleteAfterAsync(h, tenant, id, go.Task, ct);
            var competitor = RunAsync(go.Task, other switch
            {
                "rename" => () => h.RenameAccountAsync(tenant, id, "Renamed", ct),
                "correction" => () => h.CorrectAsync(tenant, id, "EUR", 98000, new LocalDate(2026, 11, 15), ct),
                _ => () => h.ChangeCurrencyAsync(tenant, id, "JPY", 5000, ct),
            });
            go.SetResult();
            var deleted = await delete;
            var raced = await competitor;

            // The delete never loses: the row exists until it commits.
            deleted.Failure.Should().BeNull(context);
            deleted.Outcome.Should().Be(LedgerOutcome.Succeeded, context);

            // The competitor either wrote first (2xx), or found the row gone (the generic not found, or the concurrency
            // exception the API turns into the same 404). Anything else, a 5xx included, fails the round.
            var wroteFirst = raced.Outcome == LedgerOutcome.Succeeded;
            var lost = raced.Outcome == LedgerOutcome.NotFound || raced.Failure == nameof(DbUpdateConcurrencyException);
            (wroteFirst || lost).Should().BeTrue($"{context}: outcome {raced.Outcome}, failure {raced.Failure}");

            (await h.AccountsOfAsync(tenant, ct)).Should().BeEmpty(context);
            (await h.AuditRowsOfAsync(tenant, ct)).Should().HaveCount(1 + 1 + (wroteFirst ? 1 : 0), $"{context}: create, delete and the write if it succeeded");
        }
    }

    private static async Task<Attempt> CreateAfterAsync(LedgerHarness h, TenantId tenant, Task gate, int index, CancellationToken ct)
    {
        await gate;
        try
        {
            var result = await h.CreateAccountAsync(tenant, ct, $"Parallel {index}");
            return new Attempt(result.Outcome, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Attempt(null, ex.GetType().Name);
        }
    }

    private static Task<Attempt> DeleteAfterAsync(LedgerHarness h, TenantId tenant, Guid id, Task gate, CancellationToken ct) =>
        RunAsync(gate, () => h.DeleteAsync(tenant, id, ct));

    private static async Task<Attempt> RunAsync(Task gate, Func<Task<AccountCommandResult>> call)
    {
        await gate;
        try
        {
            var result = await call();
            return new Attempt(result.Outcome, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Attempt(null, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Holds the commit of the next transaction that reaches it after <see cref="Rearm"/>: signals <see cref="Reached"/>, then
    /// waits for <see cref="Release"/>. The test arms it just before the delete and nothing else commits in between.
    /// </summary>
    private sealed class CommitGate : DbTransactionInterceptor
    {
        private int _armed;

        public TaskCompletionSource Reached { get; private set; } = NewSource();

        public TaskCompletionSource Release { get; private set; } = NewSource();

        public void Rearm()
        {
            Reached = NewSource();
            Release = NewSource();
            Volatile.Write(ref _armed, 1);
        }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Reached.TrySetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
            }

            return await base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
        }

        private static TaskCompletionSource NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
