using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Extends a pending deletion's undo window by one step of 60 s (issue #413, G2 Q-4 A; "ExtendTransactionUndoHandler"),
/// at most <see cref="UndoExtensionLimit.MaxExtensions"/> times. Each extension adds to the current deadline and writes
/// one audit record holding only the transaction id. As in the undo, the instant is read after the account lock (G3
/// S413-01).
/// </summary>
internal sealed class ExtendTransactionUndoHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    UndoExtensionLimit limit,
    ILogger<ExtendTransactionUndoHandler> logger)
{
    public async Task<TransactionCommandResult> HandleAsync(ExtendTransactionUndo command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationTransactionUndoExtend, LedgerTelemetry.ReasonForbidden);
            return new TransactionCommandResult(TransactionOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.ExtendTransactionUndo", tenant);

        TransactionCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationTransactionUndoExtend);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationTransactionUndoExtend, result);
        return result;
    }

    private async Task<TransactionCommandResult> ExecuteAsync(ExtendTransactionUndo command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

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

        if (!transaction.IsPendingAt(now))
        {
            return new TransactionCommandResult(TransactionOutcome.UndoExpired);
        }

        if (transaction.UndoExtensions >= limit.MaxExtensions)
        {
            return new TransactionCommandResult(TransactionOutcome.UndoExtensionLimit);
        }

        var purged = await ExpiredTransactionPurge.RunAsync(db, lockedId, now, cancellationToken).ConfigureAwait(false);

        switch (transaction.TryExtendUndo(now, limit))
        {
            case ExtendOutcome.Extended:
                break;
            case ExtendOutcome.LimitReached:
                return new TransactionCommandResult(TransactionOutcome.UndoExtensionLimit);
            default:
                return new TransactionCommandResult(TransactionOutcome.UndoExpired);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerTransactionUndoExtend, null, transaction.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);
        return new TransactionCommandResult(
            TransactionOutcome.Succeeded,
            null,
            TransactionMapper.ToDeletion(transaction.Id, transaction.UndoUntil!.Value, now, limit.Left(transaction.UndoExtensions)),
            transaction.Id);
    }
}
