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
/// Deletes a transaction softly and opens its undo window (issue #413, G2 "DeleteTransactionHandler"). The endpoint has
/// already checked the confirmation header. Pre-read the live row, lock its account, purge the account's expired
/// deletions, reload tracked (a row that moved meanwhile is <see cref="TransactionOutcome.TransactionChanged"/>), check
/// the balance range without it, mark it deleted, audit, commit. The row stays, out of every read and balance, until
/// its deadline passes and a write to the account purges it.
/// </summary>
internal sealed class DeleteTransactionHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    UndoExtensionLimit limit,
    ILogger<DeleteTransactionHandler> logger)
{
    public async Task<TransactionCommandResult> HandleAsync(DeleteTransaction command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationTransactionDelete, LedgerTelemetry.ReasonForbidden);
            return new TransactionCommandResult(TransactionOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.DeleteTransaction", tenant);

        TransactionCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationTransactionDelete);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationTransactionDelete, result);
        return result;
    }

    private async Task<TransactionCommandResult> ExecuteAsync(DeleteTransaction command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var transactionId = command.TransactionId;
        var accountId = await db.Transactions
            .AsNoTracking()
            .Where(t => t.Id == transactionId && t.DeletedAt == null)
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

        var purged = await ExpiredTransactionPurge.RunAsync(db, lockedId, now, cancellationToken).ConfigureAwait(false);

        var transaction = await db.Transactions
            .SingleOrDefaultAsync(t => t.Id == transactionId && t.DeletedAt == null, cancellationToken)
            .ConfigureAwait(false);
        if (transaction is null)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        if (transaction.AccountId != lockedId)
        {
            return new TransactionCommandResult(TransactionOutcome.TransactionChanged);
        }

        var account = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == lockedId, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        if (!await BalanceGuard.AllowsAsync(db, account, transaction.Id, null, cancellationToken).ConfigureAwait(false))
        {
            return new TransactionCommandResult(TransactionOutcome.BalanceOutOfRange);
        }

        transaction.MarkDeleted(now);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerTransactionDelete, null, transaction.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);
        return new TransactionCommandResult(
            TransactionOutcome.Succeeded,
            null,
            TransactionMapper.ToDeletion(transaction.Id, transaction.UndoUntil!.Value, now, limit.Left(0)),
            transaction.Id);
    }
}
