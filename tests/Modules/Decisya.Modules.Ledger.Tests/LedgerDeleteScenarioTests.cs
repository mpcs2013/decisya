using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.RegularExpressions;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.LedgerHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G1 Story 3 and the deletion half of Story 7 (NFR-91, NFR-92, NFR-83; G3 M393-01 (c), M393-03, M393-04) at
/// the handler level, as the real <c>decisya_ledger</c> role on a migrated Postgres 18 database: the success path with one
/// audit record and no name, the freed place, the repeat, the "holds a transaction" refusal for the space's last account
/// (through the <c>IAccountActivity</c> seam, A6), the order "ask under the row lock, then delete", the
/// <c>DELETE</c> predicate, the other space's lock row untouched, and the fault matrix. Test names follow the Gherkin
/// scenario titles. The races are in <c>LedgerDeleteRaceTests</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerDeleteScenarioTests(PostgresFixture pg)
{
    private const string DeleteAction = "ledger.account.delete";
    private static readonly TenantId Space = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly TenantId OtherSpace = TenantId.From(Guid.Parse("2f1a8d5e-3b4c-4e6f-9a7b-1c2d3e4f5a6b"));

    private async Task<LedgerHarness> StartAsync(CancellationToken ct, Action<IServiceCollection>? configure = null)
    {
        var h = await CreateAsync(pg, ct, configure);
        h.Clock.Reset(Instant.FromUtc(2026, 12, 7, 12, 0));
        return h;
    }

    private static async Task<Guid> SeedAsync(LedgerHarness h, TenantId tenant, string name, CancellationToken ct)
    {
        var created = await h.CreateAccountAsync(tenant, ct, name, "EUR", openingMinor: 125000);
        created.Outcome.Should().Be(LedgerOutcome.Succeeded);
        return created.AccountId!.Value;
    }

    [Fact]
    public async Task The_owner_deletes_an_account_with_no_transaction()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);
        var doomed = await SeedAsync(h, Space, "Travel", ct);
        var kept = await SeedAsync(h, Space, "Everyday", ct);
        var keptBefore = (await h.AccountsOfAsync(Space, ct)).Single(a => a.Id == kept);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var deleted = await h.DeleteAsync(Space, doomed, ct);

        deleted.Outcome.Should().Be(LedgerOutcome.Succeeded);
        deleted.AccountId.Should().Be(doomed);
        deleted.Account.Should().BeNull();
        (await h.GetAccountAsync(Space, doomed, ct)).Should().BeNull("a read of it answers not found");
        var list = await h.ListAsync(Space, ct);
        list.Accounts.Should().ContainSingle().Which.Id.Should().Be(kept);
        list.Usage.Used.Should().Be(1);
        list.Usage.Limit.Should().Be(2);
        (await h.AccountsOfAsync(Space, ct)).Single().Should().BeEquivalentTo(keptBefore, "the other account is unchanged");
        (await h.CountAsOwnerAsync("SELECT count(*) FROM ledger.accounts", ct)).Should().Be(1, "a hard delete: the row is gone");

        var audit = await h.AuditRowsOfAsync(Space, ct);
        audit.Should().HaveCount(auditBefore + 1, "exactly one audit record");
        audit.Last().Action.Should().Be(DeleteAction);
        audit.Last().SubjectId.Should().Be(doomed);
        audit.Last().Outcome.Should().Be("succeeded");
        audit.Last().FeatureKey.Should().BeNull();
    }

    [Fact]
    public async Task The_freed_place_can_be_used_at_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);
        var first = await SeedAsync(h, Space, "One", ct);
        await SeedAsync(h, Space, "Two", ct);
        (await h.CreateAccountAsync(Space, ct, "Three")).Outcome.Should().Be(LedgerOutcome.LimitReached);

        (await h.DeleteAsync(Space, first, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        var created = await h.CreateAccountAsync(Space, ct, "Three");

        created.Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await h.AccountsOfAsync(Space, ct)).Should().HaveCount(2);
    }

    [Fact]
    public async Task The_last_account_of_a_space_can_be_deleted_when_it_holds_no_transaction()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);
        var only = await SeedAsync(h, Space, "Only", ct);

        (await h.DeleteAsync(Space, only, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);

        (await h.ListAsync(Space, ct)).Accounts.Should().BeEmpty();
        (await h.BooksOfAsync(Space, ct)).Should().ContainSingle("the lock row stays at zero accounts");
    }

    [Fact]
    public async Task A_deletion_is_not_repeatable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);
        var id = await SeedAsync(h, Space, "Once", ct);
        (await h.DeleteAsync(Space, id, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        var auditAfterFirst = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var again = await h.DeleteAsync(Space, id, ct);

        again.Outcome.Should().Be(LedgerOutcome.NotFound);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditAfterFirst, "no second audit record");
    }

    [Fact]
    public async Task A_space_that_never_held_an_account_gets_the_generic_not_found_and_writes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);

        var result = await h.DeleteAsync(Space, Guid.CreateVersion7(), ct);

        result.Outcome.Should().Be(LedgerOutcome.NotFound);
        (await h.TotalLedgerRowsAsync(ct)).Should().Be(0, "the lock statement matched no book, and a refusal commits nothing");
        (await h.AuditRowsOfAsync(Space, ct)).Should().BeEmpty();
    }

    // ---- has transactions (A6, M393-03 (c)) ----

    [Fact]
    public async Task An_account_that_holds_a_transaction_cannot_be_deleted_here_even_when_it_is_the_last_one()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);
        var only = await SeedAsync(h, Space, "Active", ct);

        // A real transaction (issue #413) replaces the EP-04 seam: the account now holds one.
        await h.AddOkAsync(Space, new TxInput(only, new LocalDate(2026, 11, 20), 100), ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var bookBefore = (await h.BooksOfAsync(Space, ct)).Single();

        var refused = await h.DeleteAsync(Space, only, ct);

        refused.Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.AccountsOfAsync(Space, ct)).Should().ContainSingle().Which.Id.Should().Be(only);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore, "no audit record for the refusal");
        (await h.BooksOfAsync(Space, ct)).Single().Should().BeEquivalentTo(bookBefore, "the refusal rolls the lock row back too");
    }

    [Fact]
    public async Task The_has_transactions_check_runs_before_the_delete_and_while_the_accounts_row_lock_is_held()
    {
        var ct = TestContext.Current.CancellationToken;

        // A positive answer: the delete is never issued (issue #413 moved the check ahead of the DELETE).
        var positive = new LockProbeActivity(holdsTransaction: true);
        await using (var h = await StartAsync(ct, services => services.AddSingleton<IAccountActivity>(positive)))
        {
            positive.OwnerConnectionString = h.OwnerConnectionString;
            var id = await SeedAsync(h, Space, "Active", ct);

            positive.Probing = true;
            var refused = await h.DeleteAsync(Space, id, ct);
            positive.Probing = false;

            refused.Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
            positive.RowWasLocked.Should().BeTrue("the activity is asked while the account lock already holds the account row");
            (await h.AccountsOfAsync(Space, ct)).Should().ContainSingle("the delete was refused before it ran");
            (await h.AuditRowsOfAsync(Space, ct)).Should().ContainSingle("only the create is audited");
        }

        // A negative answer: the same lock, and the delete then commits.
        var negative = new LockProbeActivity(holdsTransaction: false);
        await using (var h = await StartAsync(ct, services => services.AddSingleton<IAccountActivity>(negative)))
        {
            negative.OwnerConnectionString = h.OwnerConnectionString;
            var id = await SeedAsync(h, Space, "Idle", ct);

            negative.Probing = true;
            var deleted = await h.DeleteAsync(Space, id, ct);
            negative.Probing = false;

            deleted.Outcome.Should().Be(LedgerOutcome.Succeeded);
            negative.RowWasLocked.Should().BeTrue();
            (await h.AccountsOfAsync(Space, ct)).Should().BeEmpty();
        }
    }

    // ---- isolation (NFR-91; the two-tenant matrix is in LedgerCorrectDeleteIsolationTests) ----

    [Fact]
    public async Task A_deletion_in_one_space_leaves_another_spaces_count_and_lock_row_alone()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);
        var a1 = await SeedAsync(h, Space, "A one", ct);
        await SeedAsync(h, Space, "A two", ct);
        await SeedAsync(h, OtherSpace, "B one", ct);
        await SeedAsync(h, OtherSpace, "B two", ct);
        var bookB = (await h.BooksOfAsync(OtherSpace, ct)).Single();
        var lockA = (await h.BooksOfAsync(Space, ct)).Single().LockVersion;

        (await h.DeleteAsync(Space, a1, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);

        var listA = await h.ListAsync(Space, ct);
        listA.Usage.Used.Should().Be(1);
        var listB = await h.ListAsync(OtherSpace, ct);
        listB.Usage.Used.Should().Be(2);
        listB.Usage.Limit.Should().Be(2);
        (await h.BooksOfAsync(OtherSpace, ct)).Single().Should().BeEquivalentTo(bookB, "only space A's lock row is taken");
        (await h.BooksOfAsync(Space, ct)).Single().LockVersion.Should().Be(lockA + 1);
    }

    [Fact]
    public async Task The_delete_predicate_holds_both_the_account_id_and_the_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var capture = new CommandTextCapture();
        await using var h = await StartAsync(ct, LedgerFaults.Intercept(capture));
        var id = await SeedAsync(h, Space, "Captured", ct);
        capture.Clear();

        (await h.DeleteAsync(Space, id, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);

        // Issue #413: the account lock is followed by the purge of expired deletions, itself a DELETE on the transactions table.
        var deletes = capture.Texts
            .Where(t => Regex.IsMatch(t, @"DELETE\s+FROM\s+""?ledger""?\.""?accounts""?\b", RegexOptions.IgnoreCase))
            .ToList();
        deletes.Should().ContainSingle("one tracked delete on the accounts table and no bulk delete");
        Regex.IsMatch(deletes[0], @"WHERE.*\bid\b", RegexOptions.Singleline | RegexOptions.IgnoreCase).Should().BeTrue(deletes[0]);
        Regex.IsMatch(deletes[0], @"WHERE.*\btenant_id\b", RegexOptions.Singleline | RegexOptions.IgnoreCase).Should().BeTrue(deletes[0]);
        capture.Texts.Should().NotContain(t => t.Contains("TRUNCATE", StringComparison.OrdinalIgnoreCase));
    }

    // ---- audit (M393-04) ----

    [Fact]
    public async Task The_deletion_record_keeps_no_name_amount_or_date()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(ct);
        var created = await h.CreateDatedAccountAsync(Space, new LocalDate(2027, 3, 17), 918273645, ct, "CANARY-NAME-7c1e");
        var id = created.AccountId!.Value;

        (await h.DeleteAsync(Space, id, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);

        var texts = await h.AuditRowTextsAsync(ct);
        texts.Should().HaveCount(2, "the create and the delete");
        texts.Should().NotContain(t => t.Contains("CANARY-NAME-7c1e", StringComparison.Ordinal)
            || t.Contains("918273645", StringComparison.Ordinal)
            || t.Contains("2027-03-17", StringComparison.Ordinal));
        var deletion = (await h.AuditRowsOfAsync(Space, ct)).Last();
        deletion.Action.Should().Be(DeleteAction);
        deletion.SubjectId.Should().Be(id, "the id after the deletion points at nothing");
        deletion.TenantId.Should().Be(Space.Value);
        deletion.ActorPersonId.Should().Be(TestCurrentCaller.DefaultPerson);
    }

    [Fact]
    public async Task No_tenant_means_no_rows_and_a_refused_delete_runs_no_query()
    {
        var ct = TestContext.Current.CancellationToken;
        var commands = new CommandCountingInterceptor();
        await using var h = await StartAsync(ct, LedgerFaults.Intercept(commands));
        var id = await SeedAsync(h, Space, "Kept", ct);
        var seeded = commands.Count;

        foreach (var ambient in new TenantResolution[] { TenantResolution.NoTenant, default })
        {
            (await h.DeleteAsync(ambient, id, ct)).Outcome.Should().Be(LedgerOutcome.Forbidden);
        }

        commands.Count.Should().Be(seeded, "a refused write runs no command against the database");
        (await h.AccountsOfAsync(Space, ct)).Should().ContainSingle();
    }

    // ---- fault matrix (NFR-83, NFR-91, M393-04 (d)) ----

    [Fact]
    public async Task A_failed_audit_write_rolls_the_deletion_back_and_the_account_still_exists()
    {
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        await using var h = await StartAsync(ct, LedgerFaults.Decorate(inner => gate.Wrap(inner)));
        var id = await SeedAsync(h, Space, "Kept", ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        gate.Armed = true;

        var act = () => h.DeleteAsync(Space, id, ct);

        await act.Should().ThrowAsync<InjectedFaultException>();
        (await h.AccountsOfAsync(Space, ct)).Should().ContainSingle().Which.Id.Should().Be(id);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task A_failed_account_write_leaves_no_audit_record()
    {
        var ct = TestContext.Current.CancellationToken;
        var save = new ThrowOnSaveInterceptor(armed: false);
        await using var h = await StartAsync(ct, LedgerFaults.Intercept(save));
        var id = await SeedAsync(h, Space, "Kept", ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        save.Armed = true;

        var act = () => h.DeleteAsync(Space, id, ct);

        await act.Should().ThrowAsync<InjectedFaultException>();
        (await h.AccountsOfAsync(Space, ct)).Should().ContainSingle();
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task A_commit_that_fails_leaves_the_account_and_no_audit_record()
    {
        var ct = TestContext.Current.CancellationToken;
        var commit = new ThrowOnCommitInterceptor(armed: false);
        await using var h = await StartAsync(ct, LedgerFaults.Intercept(commit));
        var id = await SeedAsync(h, Space, "Kept", ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        commit.Armed = true;

        var act = () => h.DeleteAsync(Space, id, ct);

        await act.Should().ThrowAsync<InjectedFaultException>();
        (await h.AccountsOfAsync(Space, ct)).Should().ContainSingle();
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    /// <summary>
    /// The EP-04 stand-in that, when asked, tries to lock the account's row from another connection (<c>FOR UPDATE NOWAIT</c>):
    /// it fails with 55P03 exactly when the deleting transaction already holds that row's lock.
    /// </summary>
    private sealed class LockProbeActivity(bool holdsTransaction) : IAccountActivity
    {
        public string? OwnerConnectionString { get; set; }

        public bool Probing { get; set; }

        public bool? RowWasLocked { get; private set; }

        public async Task<IReadOnlyDictionary<Guid, AccountActivitySummary>> SummarizeAsync(
            IReadOnlyCollection<Guid> accountIds, Instant now, CancellationToken cancellationToken)
        {
            if (Probing && accountIds.Count == 1)
            {
                await using var connection = new NpgsqlConnection(OwnerConnectionString);
                await connection.OpenAsync(cancellationToken);
                await using var command = new NpgsqlCommand("SELECT id FROM ledger.accounts WHERE id = @id FOR UPDATE NOWAIT", connection);
                command.Parameters.AddWithValue("id", accountIds.Single());
                try
                {
                    await command.ExecuteScalarAsync(cancellationToken);
                    RowWasLocked = false;
                }
                catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
                {
                    RowWasLocked = true;
                }
            }

            IReadOnlyDictionary<Guid, AccountActivitySummary> summaries =
                accountIds.ToDictionary(id => id, _ => new AccountActivitySummary(0, holdsTransaction));
            return summaries;
        }
    }

    /// <summary>Keeps the text of every command the handlers' context sends.</summary>
    private sealed class CommandTextCapture : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<string> _texts = new();

        public IReadOnlyList<string> Texts => [.. _texts];

        public void Clear() => _texts.Clear();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            _texts.Enqueue(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _texts.Enqueue(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            _texts.Enqueue(command.CommandText);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
