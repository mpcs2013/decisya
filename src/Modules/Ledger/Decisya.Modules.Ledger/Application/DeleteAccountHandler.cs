using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Deletes an account that holds no transaction (issue #393, G1 Story 3, G2 "The delete path"; G3 M393-03). One
/// explicit transaction at READ COMMITTED: take the space's book lock, load by id through the tenant filter, delete
/// the row first (which takes its row lock), then ask <see cref="IAccountActivity"/> under that lock. A positive
/// answer disposes the transaction uncommitted, so the delete is rolled back and no audit record is written. There is
/// no <c>ExecuteDelete</c>, no isolation-level argument and no retry. A <see cref="DbUpdateConcurrencyException"/> is
/// not caught: it reaches the API's generic 404 handler.
/// </summary>
internal sealed class DeleteAccountHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IAccountActivity activity,
    ILogger<DeleteAccountHandler> logger)
{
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

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Book row first, then an account row; never the reverse (G2 lock order).
        var locked = await AccountBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false);
        if (locked == 0)
        {
            return new AccountCommandResult(LedgerOutcome.NotFound, null);
        }

        if (locked > 1)
        {
            throw new InvalidOperationException("The account book lock did not match exactly one row.");
        }

        var account = await db.Accounts
            .SingleOrDefaultAsync(a => a.Id == command.AccountId, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            return new AccountCommandResult(LedgerOutcome.NotFound, null);
        }

        // Delete first: the DELETE takes the account row's lock until commit or rollback.
        db.Accounts.Remove(account);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Then the "no transactions" check, under that lock. A positive answer rolls the delete back on disposal.
        var summaries = await activity.SummarizeAsync([account.Id], cancellationToken).ConfigureAwait(false);
        if (summaries.GetValueOrDefault(account.Id).HoldsTransaction)
        {
            return new AccountCommandResult(LedgerOutcome.AccountHasTransactions, null);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerAccountDelete, null, account.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new AccountCommandResult(LedgerOutcome.Succeeded, null, command.AccountId);
    }
}
