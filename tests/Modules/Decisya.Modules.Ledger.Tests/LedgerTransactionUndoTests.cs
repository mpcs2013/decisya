using System.Text.Json;
using System.Text.RegularExpressions;
using Decisya.Infrastructure.Persistence;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Story 4 (delete, undo, extension, expiry and purge), NFR-101 and G3 M413-01 (a), M413-02 (a), (b), (d),
/// (e), M413-03 (b) at the handler level, as the real <c>decisya_ledger</c> role on a migrated Postgres 18 database,
/// with the injected clock standing in for the passage of time: a pending and an expired-but-unpurged canary row are in
/// no read, list or balance and in no "holds a transaction" result; the next write to the account purges the expired
/// rows before its checks; a refused write rolls the purge back; reads, writes to other accounts and writes of other spaces
/// never purge; the extension limit and the deadline edges. Test names follow the Gherkin scenario titles.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerTransactionUndoTests(PostgresFixture pg)
{
    private static readonly LocalDate Day = new(2026, 12, 10);

    private static TxInput Tx(Guid account, long minor = 4550, string payee = "Shop", string? note = "n", LocalDate? date = null) =>
        new(account, date ?? Day, minor, TransactionDirection.Spending, "EUR", payee, note);

    private static Instant After(long seconds) => Today + Duration.FromSeconds(seconds);

    // ---- delete, undo ----

    [Fact]
    public async Task A_confirmed_delete_removes_it_from_the_balance_and_offers_undo()
    {
        // Story 4 "A confirmed delete removes it from the balance and offers undo"; Q-4 A (60 s, extensions remaining).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95450);

        var deleted = await h.DeleteTransactionAsync(Space, added.Id, ct);

        deleted.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var deletion = deleted.Deletion!;
        deletion.TransactionId.Should().Be(added.Id);
        deletion.UndoUntil.Should().Be("2026-12-12T12:01:00.000Z");
        deletion.UndoRemainingMilliseconds.Should().Be(60_000);
        deletion.ExtensionsLeft.Should().Be(10);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(100000);
        (await h.GetTransactionAsync(Space, added.Id, ct)).Should().BeNull("a read of it answers not found");
        (await h.ListAllAsync(Space, account, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task Undo_restores_it_exactly()
    {
        // Story 4 "Undo restores it exactly" (NFR-98; R-413-12: the creator and the last editor are untouched by delete and undo).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        h.Members.Add(PersonA);
        h.Members.Add(PersonB);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account, payee: "Albert Heijn", note: "weekly shop"), ct, PersonA);
        var storedBefore = (await h.StoredTransactionsAsync(ct)).Single();
        (await h.DeleteTransactionAsync(Space, added.Id, ct, PersonB)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromMilliseconds(59_000));

        var undone = await h.UndoDeleteAsync(Space, added.Id, ct, PersonB);

        undone.Outcome.Should().Be(TransactionOutcome.Succeeded);
        var dto = undone.Transaction!;
        dto.Id.Should().Be(added.Id);
        dto.AccountId.Should().Be(account);
        dto.Amount.Should().Be(added.Amount);
        dto.Direction.Should().Be(added.Direction);
        dto.Date.Should().Be(added.Date);
        dto.Payee.Should().Be("Albert Heijn");
        dto.Note.Should().Be("weekly shop");
        dto.Version.Should().Be(added.Version);
        dto.CreatedBy.Should().Be("member");
        dto.LastEditedBy.Should().Be("member", "the caller who deleted and undid it did not edit it");
        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.Should().BeEquivalentTo(storedBefore, "the row is exactly what it was before the deletion");
        stored.Live.Should().BeTrue();
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95450);
        (await h.AuditActionsAsync(Space, ct)).Where(a => a.StartsWith("ledger.transaction.", StringComparison.Ordinal)).Should().Equal(
            "ledger.transaction.create", "ledger.transaction.delete", "ledger.transaction.undo");
    }

    [Theory]
    [InlineData(59_900L, true)]
    [InlineData(60_000L, false)]
    [InlineData(61_000L, false)]
    public async Task The_undo_edge(long milliseconds, bool restored)
    {
        // Story 4 outline "The undo edge" and M413-02 (d): at exactly T + 60 s the undo answers expired (410) and the row stays stored.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        h.Clock.Advance(Duration.FromMilliseconds(milliseconds));

        var undone = await h.UndoDeleteAsync(Space, added.Id, ct);

        if (restored)
        {
            undone.Outcome.Should().Be(TransactionOutcome.Succeeded);
            (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95450);
            return;
        }

        undone.Outcome.Should().Be(TransactionOutcome.UndoExpired);
        (await h.StoredTransactionsAsync(ct)).Should().ContainSingle("a refused undo purges nothing").Which.Deleted.Should().BeTrue();
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(100000);
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    [Fact]
    public async Task Each_extension_adds_60_seconds_to_the_current_deadline()
    {
        // Story 4 "Each extension adds 60 seconds to the current deadline" (Q-4 A); M413-04 (b): one record, the transaction id as subject.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(30));
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        var extended = await h.ExtendUndoAsync(Space, added.Id, ct);

        extended.Outcome.Should().Be(TransactionOutcome.Succeeded);
        extended.Deletion!.UndoUntil.Should().Be("2026-12-12T12:02:00.000Z", "T + 120 s: 60 s added to the current deadline");
        extended.Deletion.UndoRemainingMilliseconds.Should().Be(90_000);
        extended.Deletion.ExtensionsLeft.Should().Be(9);
        var audit = (await h.AuditRowsOfAsync(Space, ct)).Skip(auditBefore).ToList();
        audit.Should().ContainSingle();
        audit[0].Action.Should().Be("ledger.transaction.undo_extend");
        audit[0].SubjectId.Should().Be(added.Id);
        (await h.StoredTransactionsAsync(ct)).Single().UndoUntil.Should().Be(After(120).ToDateTimeOffset());
    }

    [Fact]
    public async Task The_eleventh_extension_is_refused_at_the_default()
    {
        // Story 4 "The eleventh extension is refused at the default" (Q-4 A; NFR-101: undo_until <= deleted_at + 60 s x (1 + 10)).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        for (var i = 1; i <= 10; i++)
        {
            h.Clock.Advance(Duration.FromSeconds(1));
            var extended = await h.ExtendUndoAsync(Space, added.Id, ct);
            extended.Outcome.Should().Be(TransactionOutcome.Succeeded, $"extension {i}");
            extended.Deletion!.ExtensionsLeft.Should().Be(10 - i);
        }

        var auditBefore = await h.AuditActionsAsync(Space, ct);
        var storedBefore = (await h.StoredTransactionsAsync(ct)).Single();
        storedBefore.UndoUntil.Should().Be(After(660).ToDateTimeOffset(), "11 minutes");

        var eleventh = await h.ExtendUndoAsync(Space, added.Id, ct);

        eleventh.Outcome.Should().Be(TransactionOutcome.UndoExtensionLimit);
        (await h.StoredTransactionsAsync(ct)).Single().Should().BeEquivalentTo(storedBefore, "the deadline is unchanged");
        (await h.AuditActionsAsync(Space, ct)).Should().Equal(auditBefore, "no audit record for the refusal");
        auditBefore.Count(a => a == "ledger.transaction.undo_extend").Should().Be(10);

        h.Clock.Advance(Duration.FromSeconds(648));
        (await h.UndoDeleteAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded, "it can still be undone before T + 660 s");
    }

    [Fact]
    public async Task The_extension_limit_is_the_validated_server_setting()
    {
        // Story 4 outline "The extension limit is a validated server setting": a limit of 15 allows 15 extensions (16 minutes) and no more.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct, services => services.AddSingleton(UndoExtensionLimit.Create(15)));
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        for (var i = 1; i <= 15; i++)
        {
            (await h.ExtendUndoAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded, $"extension {i}");
        }

        (await h.ExtendUndoAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.UndoExtensionLimit);
        var stored = (await h.StoredTransactionsAsync(ct)).Single();
        stored.UndoExtensions.Should().Be(15);
        stored.UndoUntil.Should().Be(After(60 * 16).ToDateTimeOffset(), "60 s x (1 + 15)");
    }

    [Fact]
    public async Task An_extension_after_the_deadline_is_refused()
    {
        // Story 4 "An extension after the deadline is refused": expired (410) until a write purges the row, then the generic not-found.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(60));
        var before = await h.StoredTransactionsAsync(ct);

        (await h.ExtendUndoAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.UndoExpired);
        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(before, "nothing changes");

        await h.AddOkAsync(Space, Tx(account, 100), ct);

        (await h.ExtendUndoAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.UndoDeleteAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.NotFound);
    }

    [Fact]
    public async Task The_deadline_is_inclusive_at_the_extended_deadline_too()
    {
        // M413-02 (d): at now == undo_until the row is out of "holds a transaction" and undo and extension answer expired (extended deadline).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(30));
        (await h.ExtendUndoAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromMilliseconds(89_999));
        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeTrue("one millisecond before the extended deadline it is still pending");

        h.Clock.Advance(Duration.FromMilliseconds(1));

        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeFalse("at the deadline it is out of every result");
        (await h.ExtendUndoAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.UndoExpired);
        (await h.UndoDeleteAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.UndoExpired);
        (await h.StoredTransactionsAsync(ct)).Should().ContainSingle("the row is stored until a write purges it");
        (await h.AddOkAsync(Space, Tx(account, 100), ct)).Should().NotBeNull();
        (await h.StoredTransactionsAsync(ct)).Should().ContainSingle("the purge matches the row at now == undo_until: only the new one remains")
            .Which.Deleted.Should().BeFalse();
    }

    // ---- invisible and out of every balance (NFR-101; M413-02 (e)) ----

    [Fact]
    public async Task From_the_final_deadline_the_transaction_is_invisible_and_out_of_every_balance()
    {
        // Story 4 "From the final deadline ..." and "A deleted transaction, pending or expired, is never listed or counted" (Story 5b);
        // M413-02 (e): a pending and an expired-but-unpurged canary row are in no get, register, balance or account read.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var live = await h.AddOkAsync(Space, Tx(account, 1000, "Live shop", null, new LocalDate(2026, 12, 5)), ct);
        var expired = await h.AddOkAsync(Space, Tx(account, 7777, "EXPIRED-PAYEE-CANARY", "EXPIRED-NOTE-CANARY", new LocalDate(2026, 12, 6)), ct);
        var pending = await h.AddOkAsync(Space, Tx(account, 5555, "PENDING-PAYEE-CANARY", "PENDING-NOTE-CANARY", new LocalDate(2026, 12, 7)), ct);
        (await h.DeleteTransactionAsync(Space, expired.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(30));
        (await h.DeleteTransactionAsync(Space, pending.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(31));

        // The owner connection pins what is stored: both rows are still there.
        var stored = await h.StoredTransactionsAsync(ct);
        stored.Should().HaveCount(3);
        stored.Single(t => t.Id == expired.Id).Deleted.Should().BeTrue("the expired row is stored until a write purges it");
        stored.Single(t => t.Id == pending.Id).Deleted.Should().BeTrue();

        (await h.GetTransactionAsync(Space, expired.Id, ct)).Should().BeNull();
        (await h.GetTransactionAsync(Space, pending.Id, ct)).Should().BeNull();
        var page = (await h.ListTransactionsAsync(Space, account, ct))!;
        page.Items.Select(i => i.Id).Should().Equal(live.Id);
        page.Items.Single().BalanceAfter.AmountMinor.Should().Be(99000);
        page.Balance.AmountMinor.Should().Be(99000);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(99000);
        (await h.ListAsync(Space, ct)).Accounts.Single().Balance.AmountMinor.Should().Be(99000);
        var json = JsonSerializer.Serialize(page) + JsonSerializer.Serialize(await h.GetAccountAsync(Space, account, ct));
        json.Should().NotContain("CANARY");
        (await h.StoredTransactionsAsync(ct)).Should().HaveCount(3, "no read purged anything");
    }

    [Fact]
    public async Task A_pending_and_an_expired_row_are_in_no_holds_a_transaction_result()
    {
        // Story 4 / M413-02 (e): the account's currencyLocked, over the pending row, then over the expired-but-unpurged one.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeTrue("pending");
        h.Clock.Advance(Duration.FromSeconds(60));

        (await h.GetAccountAsync(Space, account, ct))!.CurrencyLocked.Should().BeFalse("expired");
        (await h.ListAsync(Space, ct)).Accounts.Single().CurrencyLocked.Should().BeFalse();
        (await h.StoredTransactionsAsync(ct)).Should().ContainSingle("no read purged it");
    }

    [Fact]
    public async Task The_account_cannot_be_deleted_or_corrected_while_an_undo_is_pending()
    {
        // Story 4 "The account cannot be deleted or corrected while an undo is pending"; after the final deadline the same requests succeed.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        (await h.DeleteAsync(Space, account, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.CorrectAsync(Space, account, "EUR", 90000, Anchor, ct)).Outcome.Should().Be(LedgerOutcome.AccountHasTransactions);
        (await h.StoredTransactionsAsync(ct)).Should().ContainSingle();

        h.Clock.Advance(Duration.FromSeconds(60));

        (await h.CorrectAsync(Space, account, "EUR", 90000, Anchor, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await h.StoredTransactionsAsync(ct)).Should().BeEmpty("the correction's own purge removed the expired row first");
        (await h.DeleteAsync(Space, account, ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
    }

    [Fact]
    public async Task The_undo_cannot_restore_into_a_different_state()
    {
        // Story 4: the account is renamed meanwhile; the undo restores on the same account.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(10));
        (await h.RenameAccountAsync(Space, account, "Renamed", ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);

        var undone = await h.UndoDeleteAsync(Space, added.Id, ct);

        undone.Outcome.Should().Be(TransactionOutcome.Succeeded);
        undone.Transaction!.AccountId.Should().Be(account);
        (await h.BalanceOfAsync(Space, account, ct)).Should().Be(95450);
    }

    [Fact]
    public async Task A_second_delete_and_a_second_undo()
    {
        // Story 4 "A second delete and a second undo": the generic not-found, no audit record.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var account = await h.OpenAccountAsync(Space, ct);
        var added = await h.AddOkAsync(Space, Tx(account), ct);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.DeleteTransactionAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.NotFound, "a pending row is not there to delete");
        (await h.UndoDeleteAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;

        (await h.UndoDeleteAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.NotFound, "a live row is not pending");
        (await h.ExtendUndoAsync(Space, added.Id, ct)).Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.DeleteTransactionAsync(Space, Guid.CreateVersion7(), ct)).Outcome.Should().Be(TransactionOutcome.NotFound);

        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore);
    }

    // ---- the purge (Q-3 C; M413-02) ----

    /// <summary>Account A with an expired-but-unpurged deletion (and, when asked, one live and one pending transaction); returns the ids.</summary>
    private static async Task<(Guid Account, Guid Other, Guid Expired, Guid? Live)> SeedExpiredAsync(
        LedgerHarness h, bool withLive, bool pendingLive, CancellationToken ct)
    {
        var account = await h.OpenAccountAsync(Space, ct, "Everyday", "EUR", 100000);
        var other = await h.OpenAccountAsync(Space, ct, "Savings", "EUR", 20000);
        Guid? live = null;
        if (withLive)
        {
            live = (await h.AddOkAsync(Space, Tx(account, 300, "Live shop"), ct)).Id;
        }

        var expired = await h.AddOkAsync(Space, Tx(account, 4550, "EXPIRED-PAYEE-CANARY", "EXPIRED-NOTE-CANARY"), ct);
        (await h.DeleteTransactionAsync(Space, expired.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(30));
        if (pendingLive)
        {
            (await h.DeleteTransactionAsync(Space, live!.Value, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        }

        h.Clock.Advance(Duration.FromSeconds(31));
        (await h.StoredTransactionsAsync(ct)).Should().Contain(t => t.Id == expired.Id, "the expired row is stored, unpurged");
        return (account, other, expired.Id, live);
    }

    [Theory]
    [InlineData("adds")]
    [InlineData("edits")]
    [InlineData("moves")]
    [InlineData("deletes")]
    [InlineData("undoes")]
    [InlineData("extends")]
    [InlineData("renames")]
    [InlineData("changes its currency")]
    [InlineData("corrects its opening balance")]
    [InlineData("deletes the account")]
    public async Task The_next_successful_write_to_the_account_purges_the_expired_row(string write)
    {
        // Story 4 "The next successful write to the account purges the expired row" (Q-3 C; M413-02 (b)): no row of that
        // transaction remains, the purge writes no audit record of its own and the balance is the stored sum.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var needsLive = write is "edits" or "moves" or "deletes" or "undoes" or "extends";
        var (account, other, expired, live) = await SeedExpiredAsync(h, needsLive, write is "undoes" or "extends", ct);
        var auditBefore = (await h.AuditRowsOfAsync(Space, ct)).Count;
        var version = live is { } id ? (await h.GetTransactionAsync(Space, id, ct))?.VersionOf() ?? 1 : 1;

        var succeeded = write switch
        {
            "adds" => (await h.AddTransactionAsync(Space, Tx(account, 100), ct)).Outcome == TransactionOutcome.Succeeded,
            "edits" => (await h.EditTransactionAsync(Space, live!.Value, version, Tx(account, 500, "Live shop"), ct)).Outcome == TransactionOutcome.Succeeded,
            "moves" => (await h.EditTransactionAsync(Space, live!.Value, version, Tx(other, 300, "Live shop"), ct)).Outcome == TransactionOutcome.Succeeded,
            "deletes" => (await h.DeleteTransactionAsync(Space, live!.Value, ct)).Outcome == TransactionOutcome.Succeeded,
            "undoes" => (await h.UndoDeleteAsync(Space, live!.Value, ct)).Outcome == TransactionOutcome.Succeeded,
            "extends" => (await h.ExtendUndoAsync(Space, live!.Value, ct)).Outcome == TransactionOutcome.Succeeded,
            "renames" => (await h.RenameAccountAsync(Space, account, "Renamed", ct)).Outcome == LedgerOutcome.Succeeded,
            "changes its currency" => (await h.ChangeCurrencyAsync(Space, account, "JPY", 700, ct)).Outcome == LedgerOutcome.Succeeded,
            "corrects its opening balance" => (await h.CorrectAsync(Space, account, "EUR", 90000, Anchor, ct)).Outcome == LedgerOutcome.Succeeded,
            "deletes the account" => (await h.DeleteAsync(Space, account, ct)).Outcome == LedgerOutcome.Succeeded,
            _ => throw new ArgumentOutOfRangeException(nameof(write)),
        };

        succeeded.Should().BeTrue($"the account {write}");
        (await h.StoredTransactionsAsync(ct)).Should().NotContain(t => t.Id == expired, "after the write no row of that transaction remains");
        (await h.AuditRowsOfAsync(Space, ct)).Should().HaveCount(auditBefore + 1, "one record for the write and none for the purge");
        if (write != "deletes the account")
        {
            (await h.BalanceOfAsync(Space, account, ct)).Should().Be(await h.ExpectedBalanceAsync(account, ct));
        }
    }

    [Fact]
    public async Task A_refused_write_rolls_its_purge_back_and_a_read_or_a_write_to_another_account_purges_nothing()
    {
        // Story 4 "A refused write rolls its purge back; a read and a write to another account purge nothing" (Q-3 C; M413-02 (b)).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (account, other, expired, _) = await SeedExpiredAsync(h, withLive: false, pendingLive: false, ct);

        // A refused write to the account (a currency mismatch, a missing transaction).
        (await h.AddTransactionAsync(Space, new TxInput(account, Day, 100, TransactionDirection.Spending, "USD"), ct))
            .Outcome.Should().Be(TransactionOutcome.CurrencyMismatch);
        (await h.DeleteTransactionAsync(Space, Guid.CreateVersion7(), ct)).Outcome.Should().Be(TransactionOutcome.NotFound);
        (await h.CorrectAsync(Space, account, "JPY", 1, Anchor, ct)).Outcome.Should().Be(LedgerOutcome.CurrencyMismatch);
        (await h.StoredTransactionsAsync(ct)).Should().Contain(t => t.Id == expired);

        // Reads.
        await h.GetAccountAsync(Space, account, ct);
        await h.ListAsync(Space, ct);
        await h.ListTransactionsAsync(Space, account, ct);
        await h.GetTransactionAsync(Space, expired, ct);
        (await h.StoredTransactionsAsync(ct)).Should().Contain(t => t.Id == expired);

        // A successful write to another account of the same space.
        (await h.AddTransactionAsync(Space, Tx(other, 100), ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.RenameAccountAsync(Space, other, "Renamed", ct)).Outcome.Should().Be(LedgerOutcome.Succeeded);
        (await h.StoredTransactionsAsync(ct)).Should().Contain(t => t.Id == expired, "another account's write never purges this one");

        // The write that finally purges it.
        (await h.AddTransactionAsync(Space, Tx(account, 100), ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.StoredTransactionsAsync(ct)).Should().NotContain(t => t.Id == expired);
    }

    [Fact]
    public async Task A_spaces_write_never_purges_another_spaces_rows()
    {
        // Story 4 "A space's write never purges another space's rows" (Q-3 C; M413-02 (b)).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var accountA = await h.OpenAccountAsync(Space, ct);
        var accountB = await h.OpenAccountAsync(OtherSpace, ct);
        var inA = await h.AddOkAsync(Space, Tx(accountA, 100, "EXPIRED-PAYEE-CANARY"), ct);
        var inB = await h.AddOkAsync(OtherSpace, Tx(accountB, 100, "EXPIRED-PAYEE-CANARY"), ct);
        (await h.DeleteTransactionAsync(Space, inA.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        (await h.DeleteTransactionAsync(OtherSpace, inB.Id, ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);
        h.Clock.Advance(Duration.FromSeconds(61));

        (await h.AddTransactionAsync(Space, Tx(accountA, 200), ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var stored = await h.StoredTransactionsAsync(ct);
        stored.Should().NotContain(t => t.Id == inA.Id, "space A's own expired row is purged");
        stored.Should().Contain(t => t.Id == inB.Id, "space B's expired row is still stored");
    }

    [Fact]
    public async Task The_purge_and_the_lock_are_filtered_by_tenant_and_run_before_the_balance_checks()
    {
        // M413-02 (a): the captured SQL of the lock and of the purge, once each, carries tenant_id; the purge also holds
        // account_id, deleted_at IS NOT NULL and undo_until <= now; and (M413-02 (b), R-413-2) it runs after the lock and
        // before the first balance sum.
        var ct = TestContext.Current.CancellationToken;
        var capture = new SqlCapture();
        await using var h = await StartAsync(pg, ct, LedgerFaults.Intercept(capture));
        var (account, _, _, _) = await SeedExpiredAsync(h, withLive: false, pendingLive: false, ct);
        capture.Clear();

        (await h.AddTransactionAsync(Space, Tx(account, 100), ct)).Outcome.Should().Be(TransactionOutcome.Succeeded);

        var texts = capture.Texts.ToList();
        var lockIndex = texts.FindIndex(t => Regex.IsMatch(t, @"UPDATE\s+""?ledger""?\.""?accounts""?", RegexOptions.IgnoreCase));
        var purgeIndex = texts.FindIndex(t => Regex.IsMatch(t, @"DELETE\s+FROM\s+""?ledger""?\.""?transactions""?", RegexOptions.IgnoreCase));
        var sumIndex = texts.FindIndex(t => t.Contains("SUM(", StringComparison.OrdinalIgnoreCase));
        lockIndex.Should().BeGreaterThanOrEqualTo(0);
        purgeIndex.Should().BeGreaterThan(lockIndex, "the purge runs after the account lock");
        sumIndex.Should().BeGreaterThan(purgeIndex, "and before the balance checks");

        var lockSql = texts[lockIndex];
        var purgeSql = texts[purgeIndex];
        Regex.IsMatch(lockSql, @"WHERE.*\btenant_id\b", RegexOptions.Singleline | RegexOptions.IgnoreCase).Should().BeTrue(lockSql);
        Regex.IsMatch(lockSql, @"lock_version", RegexOptions.IgnoreCase).Should().BeTrue(lockSql);
        Regex.IsMatch(purgeSql, @"WHERE.*\btenant_id\b", RegexOptions.Singleline | RegexOptions.IgnoreCase).Should().BeTrue(purgeSql);
        Regex.IsMatch(purgeSql, @"WHERE.*\baccount_id\b", RegexOptions.Singleline | RegexOptions.IgnoreCase).Should().BeTrue(purgeSql);
        Regex.IsMatch(purgeSql, @"deleted_at""?\s+IS\s+NOT\s+NULL", RegexOptions.IgnoreCase).Should().BeTrue(purgeSql);
        Regex.IsMatch(purgeSql, @"undo_until""?\s*<=", RegexOptions.IgnoreCase).Should().BeTrue(purgeSql);
        texts.Count(t => Regex.IsMatch(t, @"DELETE\s+FROM", RegexOptions.IgnoreCase)).Should().Be(1, "the purge is the only DELETE of an add");
    }

    [Fact]
    public async Task Under_no_tenant_the_purge_deletes_nothing_and_under_an_invalid_one_it_throws_before_any_SQL()
    {
        // M413-02 (a): under None the purge deletes 0 rows of a seeded tenant; under Invalid it throws before SQL.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var (account, _, expired, _) = await SeedExpiredAsync(h, withLive: false, pendingLive: false, ct);
        var now = h.Clock.GetCurrentInstant();

        await using (var none = new LedgerDbContext(h.NewOptions(), new TestCurrentTenant { Resolution = TenantResolution.NoTenant }))
        {
            (await ExpiredTransactionPurge.RunAsync(none, account, now, ct)).Should().Be(0);
        }

        await using (var invalid = new LedgerDbContext(h.NewOptions(), new TestCurrentTenant { Resolution = default }))
        {
            var act = () => ExpiredTransactionPurge.RunAsync(invalid, account, now, ct);
            await act.Should().ThrowAsync<TenantIsolationException>();
        }

        await using (var other = h.Context(OtherSpace))
        {
            (await ExpiredTransactionPurge.RunAsync(other, account, now, ct)).Should().Be(0, "another space's context matches no row");
        }

        (await h.StoredTransactionsAsync(ct)).Should().Contain(t => t.Id == expired);
        await using (var owner = h.Context(Space))
        {
            (await ExpiredTransactionPurge.RunAsync(owner, account, now, ct)).Should().Be(1, "the same call under the right tenant removes exactly the expired row");
        }
    }
}
