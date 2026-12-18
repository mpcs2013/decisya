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
/// Edits a transaction and moves it between accounts of the space (issue #413, G2 "EditTransactionHandler"; G3
/// M413-01, M413-03). The account to lock comes from an unlocked pre-read; after the locks (one or two accounts, in
/// ascending id order) the transaction is loaded tracked, and a row whose account is no longer the locked one is
/// <see cref="TransactionOutcome.TransactionChanged"/>. No retry. One audit record, a move included.
/// </summary>
internal sealed class EditTransactionHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    ITenantMemberSet memberSet,
    IAuditWriter audit,
    IClock clock,
    ILogger<EditTransactionHandler> logger)
{
    public async Task<TransactionCommandResult> HandleAsync(EditTransaction command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationTransactionUpdate, LedgerTelemetry.ReasonForbidden);
            return new TransactionCommandResult(TransactionOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.EditTransaction", tenant);

        TransactionCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationTransactionUpdate);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationTransactionUpdate, result);
        return result;
    }

    private async Task<TransactionCommandResult> ExecuteAsync(EditTransaction command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();
        var today = LedgerToday.From(now);

        if (!TransactionLimits.DateAllowed(command.Date, today))
        {
            return new TransactionCommandResult(TransactionOutcome.DateInvalid);
        }

        var members = await memberSet.GetCurrentAsync(cancellationToken).ConfigureAwait(false);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // The pre-read: which account to lock. A pending row is not found (G1 Story 3).
        var transactionId = command.TransactionId;
        var currentAccountId = await db.Transactions
            .AsNoTracking()
            .Where(t => t.Id == transactionId && t.DeletedAt == null)
            .Select(t => (Guid?)t.AccountId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (currentAccountId is not { } currentId)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        var destinationId = command.AccountId;
        var locks = await AccountLock.TakeInOrderAsync(db, currentId, destinationId, cancellationToken).ConfigureAwait(false);
        if (!locks.FirstLocked || !locks.SecondLocked)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        var purged = await ExpiredTransactionPurge.RunAsync(db, currentId, now, cancellationToken).ConfigureAwait(false);
        if (destinationId != currentId)
        {
            purged += await ExpiredTransactionPurge.RunAsync(db, destinationId, now, cancellationToken).ConfigureAwait(false);
        }

        var transaction = await db.Transactions
            .SingleOrDefaultAsync(t => t.Id == transactionId && t.DeletedAt == null, cancellationToken)
            .ConfigureAwait(false);
        if (transaction is null)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        if (transaction.AccountId != currentId)
        {
            return new TransactionCommandResult(TransactionOutcome.TransactionChanged);
        }

        if (transaction.Version != command.Version)
        {
            return new TransactionCommandResult(TransactionOutcome.TransactionChanged);
        }

        var source = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == currentId, cancellationToken)
            .ConfigureAwait(false);
        var destination = destinationId == currentId
            ? source
            : await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == destinationId, cancellationToken).ConfigureAwait(false);
        if (source is null || destination is null)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        // On a move the destination's currency applies; the amount may change in the same request (no conversion).
        if (command.Amount.Currency != destination.Currency)
        {
            return new TransactionCommandResult(TransactionOutcome.CurrencyMismatch);
        }

        var storedPayee = await db.Payees
            .AsNoTracking()
            .Where(p => p.Id == transaction.PayeeId)
            .Select(p => p.Name)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        var amountMinor = command.Amount.ToMinorUnits();
        var signed = TransactionDirectionText.Signed(command.Direction, amountMinor);
        if (transaction.SameAs(destinationId, command.Date, signed, command.Payee.Value, storedPayee, command.Note))
        {
            return new TransactionCommandResult(TransactionOutcome.TransactionUnchanged);
        }

        var written = new PathItem(command.Date, transaction.CreatedAt, transaction.Id, signed);
        bool withinRange;
        if (destinationId == currentId)
        {
            withinRange = await BalanceGuard.AllowsAsync(db, source, transaction.Id, written, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // A move: the source loses the row, the destination gains it, each under its own anchor.
            withinRange =
                await BalanceGuard.AllowsAsync(db, source, transaction.Id, null, cancellationToken).ConfigureAwait(false)
                && await BalanceGuard.AllowsAsync(db, destination, null, written, cancellationToken).ConfigureAwait(false);
        }

        if (!withinRange)
        {
            return new TransactionCommandResult(TransactionOutcome.BalanceOutOfRange);
        }

        var payeeId = await PayeeBook.ResolveAsync(db, tenantId, command.Payee, now, cancellationToken).ConfigureAwait(false);

        var actor = caller.PersonId;
        transaction.Edit(destinationId, destination.Currency, command.Date, command.Direction, amountMinor, payeeId, command.Note, actor);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerTransactionUpdate, null, transaction.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);
        return new TransactionCommandResult(
            TransactionOutcome.Succeeded,
            TransactionMapper.ToDto(transaction, command.Payee.Value, actor, members),
            null,
            transaction.Id);
    }
}
