using System.Diagnostics;
using System.Text.Json;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Story 8 (NFR-99; G3 M413-04 (b), (e)) and the stored half of Story 6 (R-P22, R-413-12), end to end as the
/// real <c>decisya_ledger</c> role on a migrated Postgres 18 database: exactly one audit record per successful write
/// (create, update, delete, undo, undo_extend) with only the transaction id as subject; none for a refusal, a read, the
/// register or the purge; no payee, note, amount, date or account name in any audit column; a failing audit append or a
/// failing write or commit leaves the write undone and no record; the creator and the last editor are the callers' person
/// ids and change only as Story 6 says. Test names follow the Gherkin scenario titles.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerTransactionAuditTests(PostgresFixture pg)
{
    private static readonly LocalDate Day = new(2026, 12, 10);

    private static TxInput Tx(Guid account, long minor = 4550, string payee = "Shop", string? note = "n", LocalDate? date = null) =>
        new(account, date ?? Day, minor, TransactionDirection.Spending, "EUR", payee, note);

    // ---- Story 8 ----

    [Fact]
    public async Task One_audit_record_per_successful_write_in_the_same_transaction()
    {
        // Story 8 scenario 1; M413-04 (b): add, edit, delete, extend the undo of, undo: exactly 5 records, the transaction id as subject.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        using var activity = new Activity("ledger-transaction-audit-test").Start();
        var expectedTrace = activity.TraceId.ToHexString();
        var account = await h.OpenAccountAsync(Space, ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var added = await h.AddOkAsync(Space, Tx(account), ct, PersonA);
        (await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(account, 5000), ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.DeleteTransactionAsync(Space, added.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.ExtendUndoAsync(Space, added.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.UndoDeleteAsync(Space, added.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var rows = (await h.AuditRowsOfAsync(Space, ct)).Skip(auditBefore).ToList();
        rows.Select(r => r.Action).Should().Equal(
            "ledger.transaction.create",
            "ledger.transaction.update",
            "ledger.transaction.delete",
            "ledger.transaction.undo_extend",
            "ledger.transaction.undo");
        rows.Should().OnlyContain(r => r.SubjectId == added.Id, "the subject is the transaction id, never the account id");
        rows.Should().OnlyContain(r => r.TenantId == Space.Value);
        rows.Should().OnlyContain(r => r.ActorPersonId == PersonA);
        rows.Should().OnlyContain(r => r.OccurredAt == Today, "the time comes from IClock");
        rows.Should().OnlyContain(r => r.TraceId == expectedTrace);
        rows.Should().OnlyContain(r => r.Outcome == "succeeded");
        rows.Should().OnlyContain(r => r.FeatureKey == null, "a ledger action carries no feature key");
    }

    [Fact]
    public async Task A_move_writes_one_update_record()
    {
        // Story 3b and M413-04 (b): a move is one update with the transaction id as subject, not the account ids.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var from = await h.OpenAccountAsync(Space, ct, "From");
        var to = await h.OpenAccountAsync(Space, ct, "To", "EUR", 20000);
        var added = await h.AddOkAsync(Space, Tx(from), ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        (await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(to), ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var rows = (await h.AuditRowsOfAsync(Space, ct)).Skip(auditBefore).ToList();
        rows.Should().ContainSingle().Which.Action.Should().Be("ledger.transaction.update");
        rows[0].SubjectId.Should().Be(added.Id);
        rows[0].SubjectId.Should().NotBe(from).And.NotBe(to);
    }

    [Fact]
    public async Task No_content_in_the_record()
    {
        // Story 8 "No content in the record" (EP-14#2; NFR-99; M413-04 (d)): the canary payee, note, account name, amount and date
        // appear in no column of any audit row after an add, an edit, a delete and an undo.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct, "CANARY-ACCOUNT-7c1e");
        var canary = new TxInput(
            account, new LocalDate(2027, 3, 17), 918_273_645, TransactionDirection.Spending, "EUR", "CANARY-PAYEE-5d2f", "CANARY-NOTE-9b3a");

        var added = await h.AddOkAsync(Space, canary, ct, PersonA);
        (await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), canary with { Minor = 918_273_646, Note = "CANARY-NOTE-EDITED-4e8c" }, ct, PersonA))
            .Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.DeleteTransactionAsync(Space, added.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.UndoDeleteAsync(Space, added.Id, ct, PersonA)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var texts = await h.AuditRowTextsAsync(ct);
        texts.Should().HaveCount(5, "the account create and the four transaction writes");
        string[] canaries = ["CANARY", "918273645", "918273646", "2027-03-17"];
        foreach (var canaryText in canaries)
        {
            texts.Should().NotContain(t => t.Contains(canaryText, StringComparison.Ordinal), canaryText);
        }
    }

    [Fact]
    public async Task Refusals_write_no_audit_record()
    {
        // Story 8 "Refusals write no audit record" (M413-04 (b)): invalid date, currency mismatch, forbidden, stale, unchanged, not found,
        // expired, extension limit reached and out of range; the stored rows are untouched too (a refused write rolls its purge back).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var full = await h.OpenAccountAsync(Space, ct, "Full", "EUR", 9_007_199_254_740_000);
        var live = await h.AddOkAsync(Space, Tx(account), ct);
        var maxed = await h.AddOkAsync(Space, Tx(account, 300), ct);
        (await h.DeleteTransactionAsync(Space, maxed.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        for (var i = 0; i < 10; i++)
        {
            h.Clock.Advance(Duration.FromSeconds(1));
            (await h.ExtendUndoAsync(Space, maxed.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        }

        var gone = await h.AddOkAsync(Space, Tx(account, 200), ct);
        (await h.DeleteTransactionAsync(Space, gone.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(61));
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var storedBefore = await h.StoredTransactionsAsync(ct);

        (await h.AddTransactionAsync(Space, Tx(account, date: new LocalDate(1989, 12, 31)), ct)).Outcome.Should().Be(TransactionOutcome.DateInvalid);
        (await h.AddTransactionAsync(Space, Tx(account, date: new LocalDate(2027, 12, 13)), ct)).Outcome.Should().Be(TransactionOutcome.DateInvalid);
        (await h.AddTransactionAsync(Space, new TxInput(account, Day, 100, TransactionDirection.Spending, "USD"), ct))
            .Outcome.Should().Be(TransactionOutcome.CurrencyMismatch);
        (await h.AddTransactionAsync(TenantResolution.NoTenant, Tx(account), ct)).Outcome.Should().Be(TransactionOutcome.Forbidden);
        (await h.AddTransactionAsync(Space, Tx(Guid.CreateVersion7()), ct)).Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.AddTransactionAsync(Space, new TxInput(full, Day, 2000, TransactionDirection.Income), ct))
            .Outcome.Should().Be(TransactionOutcome.BalanceOutOfRange);
        (await h.EditTransactionAsync(Space, live.Id, live.VersionOf() + 1, Tx(account, 5000), ct)).Outcome.Should().Be(TransactionOutcome.TransactionChanged);
        (await h.EditTransactionAsync(Space, live.Id, live.VersionOf(), Tx(account), ct)).Outcome.Should().Be(TransactionOutcome.TransactionUnchanged);
        (await h.EditTransactionAsync(Space, Guid.CreateVersion7(), 1, Tx(account, 5000), ct)).Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.DeleteTransactionAsync(Space, Guid.CreateVersion7(), ct)).Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.UndoDeleteAsync(Space, gone.Id, ct)).Outcome.Should().Be(TransactionOutcome.UndoExpired);
        (await h.ExtendUndoAsync(Space, gone.Id, ct)).Outcome.Should().Be(TransactionOutcome.UndoExpired);
        (await h.ExtendUndoAsync(Space, maxed.Id, ct)).Outcome.Should().Be(TransactionOutcome.UndoExtensionLimit);
        (await h.UndoDeleteAsync(Space, live.Id, ct)).Outcome.Should().Be(TransactionOutcome.NotFound);

        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore, "no refusal changed or purged a row");
    }

    [Fact]
    public async Task Reads_and_the_list_write_no_audit_record_and_purge_nothing()
    {
        // Story 8 "Reads and the list write no audit record" and Story 5b "The list is read-only and unaudited".
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var live = await h.AddOkAsync(Space, Tx(account), ct);
        var gone = await h.AddOkAsync(Space, Tx(account, 200), ct);
        (await h.DeleteTransactionAsync(Space, gone.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(61));
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var storedBefore = await h.StoredTransactionsAsync(ct);

        await h.GetTransactionAsync(Space, live.Id, ct);
        await h.GetTransactionAsync(Space, gone.Id, ct);
        await h.ListTransactionsAsync(Space, account, ct);
        await h.ListAllAsync(Space, account, ct, 10);
        await h.GetAccountAsync(Space, account, ct);
        await h.ListAsync(Space, ct);

        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore, "reads purge nothing");
    }

    [Fact]
    public async Task The_purge_writes_no_audit_record()
    {
        // Story 8 "The purge writes no audit record and no log line" (the audit half; Q-3 C): the write that purges has one record of its own.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var gone = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, gone.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(60));
        var auditBefore = await h.AuditActionsAsync(Space, ct);

        await h.AddOkAsync(Space, Tx(account, 100), ct);

        (await h.StoredTransactionsAsync(ct)).Should().NotContain(t => t.Id == gone.Id);
        (await h.AuditActionsAsync(Space, ct)).Skip(auditBefore.Count).Should().Equal("ledger.transaction.create");
    }

    // ---- fault matrix (NFR-83, M413-04 (b)) ----

    public static TheoryData<string, string> Faults()
    {
        var data = new TheoryData<string, string>();
        foreach (var write in new[] { "add", "edit", "delete", "undo", "extend" })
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
        // Story 8 "A failed audit write rolls the change back" and "A failed ledger write leaves no audit record"; Story 7 "A failure leaves
        // nothing half done": the transaction is not stored (add), unchanged (edit), present (delete) or still pending (undo, extend).
        var ct = TestContext.Current.CancellationToken;
        var gate = new FaultGate();
        var save = new ThrowOnSaveInterceptor(armed: false);
        var commit = new ThrowOnCommitInterceptor(armed: false);
        await using var h = await StartAsync(
            pg, ct, LedgerFaults.All(LedgerFaults.Decorate(inner => gate.Wrap(inner)), LedgerFaults.Intercept(save, commit)));
        var account = await h.OpenAccountAsync(Space, ct);
        var seeded = await h.AddOkAsync(Space, Tx(account), ct);
        if (write is "undo" or "extend")
        {
            (await h.DeleteTransactionAsync(Space, seeded.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        }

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
            "add" => () => h.AddTransactionAsync(Space, Tx(account, 700, "Shop"), ct),
            "edit" => () => h.EditTransactionAsync(Space, seeded.Id, seeded.VersionOf(), Tx(account, 5000), ct),
            "delete" => () => h.DeleteTransactionAsync(Space, seeded.Id, ct),
            "undo" => () => h.UndoDeleteAsync(Space, seeded.Id, ct),
            "extend" => () => h.ExtendUndoAsync(Space, seeded.Id, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(write)),
        };

        await act.Should().ThrowAsync<InjectedFaultException>();

        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(storedBefore);
        (await h.StoredPayeesAsync(ct)).Should().Equal(payeesBefore);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(balanceBefore);
    }

    // ---- Story 6 (R-P22): the stored half ----

    [Fact]
    public async Task The_creator_and_the_editor_come_only_from_the_caller()
    {
        // Story 6 "The creator and the editor come only from the caller" and "Creation sets both" (R-413-12 stored half):
        // created_by = last_edited_by = the caller's person id on an add; an edit changes the editor only; delete, undo, read and list change neither.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var account = await h.OpenAccountAsync(Space, ct);

        var added = await h.AddOkAsync(Space, Tx(account), ct, PersonA);
        var afterAdd = (await h.StoredTransactionsAsync(ct)).Single();
        afterAdd.CreatedBy.Should().Be(PersonA.Value);
        afterAdd.LastEditedBy.Should().Be(PersonA.Value, "creation sets both");

        (await h.EditTransactionAsync(Space, added.Id, added.VersionOf(), Tx(account, 5000), ct, PersonB)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        var afterEdit = (await h.StoredTransactionsAsync(ct)).Single();
        afterEdit.CreatedBy.Should().Be(PersonA.Value);
        afterEdit.LastEditedBy.Should().Be(PersonB.Value, "an edit changes the editor");

        await h.GetTransactionAsync(Space, added.Id, ct, PersonC);
        await h.ListTransactionsAsync(Space, account, ct, by: PersonC);
        (await h.DeleteTransactionAsync(Space, added.Id, ct, PersonC)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.ExtendUndoAsync(Space, added.Id, ct, PersonC)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.UndoDeleteAsync(Space, added.Id, ct, PersonC)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        var afterUndo = (await h.StoredTransactionsAsync(ct)).Single();
        afterUndo.CreatedBy.Should().Be(PersonA.Value);
        afterUndo.LastEditedBy.Should().Be(PersonB.Value, "delete, extend, undo, read and list change neither person");
        afterUndo.Version.Should().Be(afterEdit.Version, "nor the version");

        // The wire carries no person id (NFR-95): every text is you, member or formerMember.
        var page = await h.ListTransactionsAsync(Space, account, ct, by: PersonC);
        var json = JsonSerializer.Serialize(page);
        foreach (var person in new[] { PersonA, PersonB, PersonC })
        {
            json.Should().NotContain(person.Value.ToString("D"));
        }
    }

    [Fact]
    public async Task No_name_or_email_in_the_ledger_tables()
    {
        // Story 6 "No name or email in the ledger tables" (NFR-94): the creator and the editor are uuid columns and the table holds no
        // other person column.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);

        var columns = await h.QueryAsOwnerAsync(
            "SELECT column_name || ':' || data_type FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'transactions' ORDER BY ordinal_position",
            ct);

        string[] expected =
        [
            "id:uuid",
            "tenant_id:uuid",
            "account_id:uuid",
            "payee_id:uuid",
            "occurred_on:date",
            "amount_minor:bigint",
            "currency:character",
            "note:character varying",
            "created_by:uuid",
            "last_edited_by:uuid",
            "created_at:timestamp with time zone",
            "version:bigint",
            "deleted_at:timestamp with time zone",
            "undo_until:timestamp with time zone",
            "undo_extensions:integer",
            "kind:character varying",
            "category_id:uuid",
            "subcategory_id:uuid",
        ];
        columns.Should().BeEquivalentTo(expected);

        // #460: the three category tables hold no person column either. A category name is the space's content
        // ([Sensitive]), like a payee name, not a person's name or email.
        var categoryColumns = await h.QueryAsOwnerAsync(
            "SELECT table_name || '.' || column_name || ':' || data_type FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name IN ('categories', 'subcategories', 'category_books') " +
            "ORDER BY table_name, ordinal_position",
            ct);

        string[] expectedCategoryColumns =
        [
            "categories.id:uuid",
            "categories.tenant_id:uuid",
            "categories.name:character varying",
            "categories.name_key:text",
            "categories.created_at:timestamp with time zone",
            "category_books.id:uuid",
            "category_books.tenant_id:uuid",
            "category_books.lock_version:bigint",
            "category_books.starter_offer:character varying",
            "category_books.created_at:timestamp with time zone",
            "subcategories.id:uuid",
            "subcategories.tenant_id:uuid",
            "subcategories.category_id:uuid",
            "subcategories.name:character varying",
            "subcategories.name_key:text",
            "subcategories.created_at:timestamp with time zone",
        ];
        categoryColumns.Should().BeEquivalentTo(expectedCategoryColumns);
    }
}
