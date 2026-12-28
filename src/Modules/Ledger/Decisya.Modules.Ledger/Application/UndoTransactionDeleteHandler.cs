using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Tenancy.Contracts;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Undoes a deletion inside its window (issue #413, G2 "UndoTransactionDeleteHandler"). Pre-read a pending row, lock its
/// account, then read the instant (G3 S413-01: after the lock, so a wait on the lock cannot let an expired window
/// pass). The row's own expiry is checked first, so an expired row that no write has purged yet still answers 410 and
/// a purged one the generic 404. The same id, fields, creator, editor and version come back.
/// </summary>
internal sealed class UndoTransactionDeleteHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    ITenantMemberSet memberSet,
    IAuditWriter audit,
    IClock clock,
    ILogger<UndoTransactionDeleteHandler> logger)
{
    public async Task<TransactionCommandResult> HandleAsync(UndoTransactionDelete command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationTransactionUndo, LedgerTelemetry.ReasonForbidden);
            return new TransactionCommandResult(TransactionOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.UndoTransactionDelete", tenant);

        TransactionCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationTransactionUndo);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationTransactionUndo, result);
        return result;
    }

    private async Task<TransactionCommandResult> ExecuteAsync(UndoTransactionDelete command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;

        var members = await memberSet.GetCurrentAsync(cancellationToken).ConfigureAwait(false);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // The pre-read: a pending row only (undone already, never deleted, purged or another space's: not found).
        var transactionId = command.TransactionId;
        var accountId = await db.Transactions
            .AsNoTracking()
            .Where(t => t.Id == transactionId && t.DeletedAt != null)
            .Select(t => (Guid?)t.AccountId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (accountId is not { } lockedId)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        if (await AccountLock.TakeAsync(db, lockedId, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        // S413-01: the instant is read after the lock, not before.
        var now = clock.GetCurrentInstant();

        var transaction = await db.Transactions
            .SingleOrDefaultAsync(t => t.Id == transactionId && t.DeletedAt != null, cancellationToken)
            .ConfigureAwait(false);
        if (transaction is null || transaction.AccountId != lockedId)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        // The target's own expiry first: nothing is purged, and the transaction rolls back.
        if (!transaction.IsPendingAt(now))
        {
            return new TransactionCommandResult(TransactionOutcome.UndoExpired);
        }

        // The target is not among the purged rows: its deadline is after now.
        var purged = await ExpiredTransactionPurge.RunAsync(db, lockedId, now, cancellationToken).ConfigureAwait(false);

        if (transaction.TryRestore(now) != UndoOutcome.Restored)
        {
            return new TransactionCommandResult(TransactionOutcome.UndoExpired);
        }

        var account = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == lockedId, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        var restored = new PathItem(transaction.OccurredOn, transaction.CreatedAt, transaction.Id, transaction.AmountMinor);
        if (!await BalanceGuard.AllowsAsync(db, account, null, restored, cancellationToken).ConfigureAwait(false))
        {
            return new TransactionCommandResult(TransactionOutcome.BalanceOutOfRange);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // A balance adjustment has no payee (issue #394, A16): read one only when the row names one.
        string? payee = null;
        if (transaction.PayeeId is { } payeeId)
        {
            payee = await db.Payees
                .AsNoTracking()
                .Where(p => p.Id == payeeId)
                .Select(p => p.Name)
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // Issue #460: the restored row keeps its stored choice; a delete of the entry has already cleared it.
        var categoryId = await CategoryChoiceResolver
            .EffectiveCategoryAsync(db, transaction, cancellationToken)
            .ConfigureAwait(false);

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerTransactionUndo, null, transaction.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);
        return new TransactionCommandResult(
            TransactionOutcome.Succeeded,
            TransactionMapper.ToDto(transaction, payee, categoryId, caller.PersonId, members),
            null,
            transaction.Id);
    }
}
