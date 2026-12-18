using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Deletes an account that holds no transaction (issue #393, G1 Story 3; issue #413, G2 "Changes to the account
/// handlers"). One explicit transaction at READ COMMITTED: take the space's book lock, then the account's row lock,
/// purge the account's expired deletions, load by id through the tenant filter, ask <see cref="IAccountActivity"/> under
/// the lock, then delete. A positive answer disposes the transaction uncommitted, so nothing is written, purged or
/// audited. The <c>fk_transactions_account</c> foreign key (23503) is the second guard. There is no isolation-level
/// argument and no retry. A <see cref="DbUpdateConcurrencyException"/> is not caught: it reaches the API's generic 404 handler.
/// </summary>
internal sealed class DeleteAccountHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IAccountActivity activity,
    IClock clock,
    ILogger<DeleteAccountHandler> logger)
{
    private const string TransactionAccountForeignKey = "fk_transactions_account";

    public async Task<AccountCommandResult> HandleAsync(DeleteAccount command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationDelete, LedgerTelemetry.ReasonForbidden);
            return new AccountCommandResult(LedgerOutcome.Forbidden, null);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.DeleteAccount", tenant);

        AccountCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationDelete);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationDelete, result);
        return result;
    }

    private async Task<AccountCommandResult> ExecuteAsync(DeleteAccount command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Lock order (G2): the book row (class 1), then the account row (class 2); never the reverse.
        var locked = await AccountBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false);
        if (locked == 0)
        {
            return new AccountCommandResult(LedgerOutcome.NotFound, null);
        }

        if (locked > 1)
        {
            throw new InvalidOperationException("The account book lock did not match exactly one row.");
        }

        if (await AccountLock.TakeAsync(db, command.AccountId, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new AccountCommandResult(LedgerOutcome.NotFound, null);
        }

        // Under the account lock no transaction can be added: complete the expired deletions, then check (issue #413).
        var purged = await ExpiredTransactionPurge.RunAsync(db, command.AccountId, now, cancellationToken).ConfigureAwait(false);

        var account = await db.Accounts
            .SingleOrDefaultAsync(a => a.Id == command.AccountId, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            return new AccountCommandResult(LedgerOutcome.NotFound, null);
        }

        var summaries = await activity.SummarizeAsync([account.Id], now, cancellationToken).ConfigureAwait(false);
        if (summaries.GetValueOrDefault(account.Id).HoldsTransaction)
        {
            return new AccountCommandResult(LedgerOutcome.AccountHasTransactions, null);
        }

        db.Accounts.Remove(account);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ForeignKeyViolation.Is(ex, TransactionAccountForeignKey))
        {
            // The foreign key is the second guard: a transaction row the check did not count.
            return new AccountCommandResult(LedgerOutcome.AccountHasTransactions, null);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerAccountDelete, null, account.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);

        return new AccountCommandResult(LedgerOutcome.Succeeded, null, command.AccountId);
    }
}
