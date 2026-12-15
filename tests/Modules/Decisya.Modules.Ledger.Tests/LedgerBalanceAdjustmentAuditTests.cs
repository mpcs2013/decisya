using System.Diagnostics;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G1 Story 5 "One audit record per successful write, with no content" and "A failed audit write or ledger write rolls the
/// adjustment back", G3 M394-04 (a) to (c) and (e) (NFR-83, NFR-99), as the real <c>decisya_ledger</c> role on a migrated Postgres 18
/// database: setting a balance appends exactly one record of the new action (<c>ledger.transaction.balance_adjustment_create</c>) with only
/// the transaction id as subject and never also the ordinary create; an edit, delete, extension and undo of an adjustment append #413's
/// actions, also with the transaction id only; no amount, balance, date, direction, account name, kind or payee is in any audit column; a
/// failing audit append, ledger write or commit leaves the write undone and no record. Refusals write none (see
/// <c>LedgerBalanceAdjustmentScenarioTests</c> and <c>LedgerAdjustmentKindLifecycleTests</c>). Test names follow the Gherkin scenario titles.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerBalanceAdjustmentAuditTests(PostgresFixture pg)
{
    private static readonly LocalDate Day = new(2026, 12, 10);

    [Fact]
    public async Task One_audit_record_per_successful_write_with_the_transaction_id_only()
    {
        // Story 5 and A18 (M394-04 (b)): the set-balance write is one record of the new action, never also the ordinary create; later writes
        // of the adjustment use #413's update, delete, undo_extend and undo, each with the transaction id as subject.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        using var activity = new Activity("ledger-balance-adjustment-audit-test").Start();
        var expectedTrace = activity.TraceId.ToHexString();
        var account = await h.OpenAccountAsync(Space, ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var adjustment = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct, PersonA)).Transaction;
        var afterSet = (await h.AuditRowsOfAsync(Space, ct)).Skip(auditBefore).ToList();
        afterSet.Should().ContainSingle().Which.Action.Should().Be("ledger.transaction.balance_adjustment_create");
        afterSet[0].SubjectId.Should().Be(adjustment.Id, "the subject is the transaction id, never the account id");

        (await h.EditAdjustmentAsync(Space, adjustment.Id, adjustment.VersionOf(), new TxInput(account, Day, 5000, TransactionDirection.Income), ct, PersonA))
            .Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.DeleteTransactionAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.ExtendUndoAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.UndoDeleteAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var rows = (await h.AuditRowsOfAsync(Space, ct)).Skip(auditBefore).ToList();
        rows.Select(r => r.Action).Should().Equal(
            "ledger.transaction.balance_adjustment_create",
            "ledger.transaction.update",
            "ledger.transaction.delete",
            "ledger.transaction.undo_extend",
            "ledger.transaction.undo");
        rows.Select(r => r.Action).Should().NotContain("ledger.transaction.create", "the set-balance write never also writes the ordinary create");
        rows.Should().OnlyContain(r => r.SubjectId == adjustment.Id);
        rows.Should().OnlyContain(r => r.TenantId == Space.Value);
        rows.Should().OnlyContain(r => r.ActorPersonId == PersonA);
        rows.Should().OnlyContain(r => r.OccurredAt == Today, "the time comes from IClock");
        rows.Should().OnlyContain(r => r.TraceId == expectedTrace);
        rows.Should().OnlyContain(r => r.Outcome == "succeeded");
        rows.Should().OnlyContain(r => r.FeatureKey == null, "a ledger action carries no feature key");
    }

    [Fact]
    public async Task No_content_in_the_record()
    {
        // Story 5 "no column holds a payee, note, amount, date, account name, balance, kind, email or person's name" (NFR-99; M394-04 (e)):
        // the distinctive new balance, the difference, an edited amount and the account name appear in no column of any audit row.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, "CANARY-ACCOUNT-7c1e");

        var adjustment = (await h.SetBalanceOkAsync(Space, account, 918_273_645, 100000, ct, PersonA)).Transaction;
        (await h.EditAdjustmentAsync(
            Space, adjustment.Id, adjustment.VersionOf(), new TxInput(account, Day, 777_666_555, TransactionDirection.Income), ct, PersonA))
            .Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.DeleteTransactionAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.UndoDeleteAsync(Space, adjustment.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var texts = await h.AuditRowTextsAsync(ct);
        texts.Should().HaveCount(5, "the account create and the four writes of the adjustment");
        string[] canaries = ["CANARY", "918273645", "918173645", "777666555", "balanceAdjustment"];
        foreach (var canary in canaries)
        {
            texts.Should().NotContain(t => t.Contains(canary, StringComparison.Ordinal), canary);
        }
    }

    // ---- fault matrix (NFR-83, M394-02 (e), M394-04 (b)) ----

    public static TheoryData<string, string> Faults()
    {
        var data = new TheoryData<string, string>();
        foreach (var write in new[] { "set the balance", "edit the adjustment" })
        {
            foreach (var failure in new[] { "the audit write", "the ledger write", "the commit" })
            {
                data.Add(write, failure);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task A_failure_leaves_the_write_undone_and_no_audit_record(string write, string failure)
    {
        // Story 5 "A failed audit write or ledger write rolls the adjustment back": the adjustment is not stored (set), the stored one is unchanged
        // (edit), no payee row, no audit record, the balance is as it was.
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        var save = new ThrowOnSaveInterceptor(armed: false);
        var commit = new ThrowOnCommitInterceptor(armed: false);
        await using var h = await StartAsync(
            pg, ct, LedgerFaults.All(LedgerFaults.Decorate(inner => gate.Wrap(inner)), LedgerFaults.Intercept(save, commit)));
        var account = await h.OpenAccountAsync(Space, ct);
        var seeded = (await h.SetBalanceOkAsync(Space, account, 120000, 100000, ct)).Transaction;
        var storedBefore = await h.StoredTransactionsAsync(ct);
        var payeesBefore = await h.StoredPayeesAsync(ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var balanceBefore = await h.BalanceOfAsync(Space, account, ct);
        switch (failure)
        {
            case "the audit write":
                gate.Armed = true;
                break;
            case "the ledger write":
                save.Armed = true;
                break;
            default:
                commit.Armed = true;
                break;
        }

        Func<Task> act = write switch
        {
            "set the balance" => () => h.SetBalanceAsync(Space, account, 150000, 120000, ct),
            _ => () => h.EditAdjustmentAsync(
                Space, seeded.Id, seeded.VersionOf(), new TxInput(account, Day, 5000, TransactionDirection.Income), ct),
        };

        await act.Should().ThrowAsync<InjectedFaultException>();

        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore);
        (await h.StoredPayeesAsync(ct)).Should().Equal(payeesBefore);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(balanceBefore);
    }
}
