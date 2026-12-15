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
/// Corrects an account's opening balance and date while it holds no transaction (issue #393, G1 Story 2, G2 "API
/// surface"): one explicit transaction, load by id through the tenant filter, then every business refusal in the G2
/// order (M393-01: only after the tenant-filtered load), change, save, append the audit record, commit. A refusal
/// disposes the transaction uncommitted, so a refusal never leaves an audit record. The race with a first
/// transaction is EP-04's to serialize, as #341 left it for the currency change.
/// </summary>
internal sealed class CorrectOpeningBalanceHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IAccountActivity activity,
    IClock clock,
    OpeningDateLimit limit,
    ILogger<CorrectOpeningBalanceHandler> logger)
{
    public async Task<AccountCommandResult> HandleAsync(CorrectOpeningBalance command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationOpeningBalanceCorrect, LedgerTelemetry.ReasonForbidden);
            return new AccountCommandResult(LedgerOutcome.Forbidden, null);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.CorrectOpeningBalance", tenant);

        AccountCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationOpeningBalanceCorrect);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationOpeningBalanceCorrect, result);
        return result;
    }

    private async Task<AccountCommandResult> ExecuteAsync(CorrectOpeningBalance command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();
        var today = LedgerToday.From(now);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Issue #413 (G2): the account's row lock serializes this with every transaction write (the race #393 left
        // for EP-04), and the purge removes the account's expired deletions before the "holds a transaction" check.
        if (await AccountLock.TakeAsync(db, command.AccountId, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new AccountCommandResult(LedgerOutcome.NotFound, null);
        }

        var purged = await ExpiredTransactionPurge.RunAsync(db, command.AccountId, now, cancellationToken).ConfigureAwait(false);

        var account = await db.Accounts
            .SingleOrDefaultAsync(a => a.Id == command.AccountId, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            return new AccountCommandResult(LedgerOutcome.NotFound, null);
        }

        if (command.OpeningBalance is { } balance && balance.Currency != account.Currency)
        {
            return new AccountCommandResult(LedgerOutcome.CurrencyMismatch, null);
        }

        // D9 (Marco, Q2 A): only a restated date that differs from the stored one is checked.
        if (!limit.AllowsRestated(command.OpeningDate, account.OpeningDate, today))
        {
            return new AccountCommandResult(LedgerOutcome.OpeningDateTooFarAhead, null);
        }

        var summaries = await activity.SummarizeAsync([account.Id], now, cancellationToken).ConfigureAwait(false);
        var holdsTransaction = summaries.GetValueOrDefault(account.Id).HoldsTransaction;
        if (holdsTransaction)
        {
            return new AccountCommandResult(LedgerOutcome.AccountHasTransactions, null);
        }

        // Every 2xx has exactly one audit record (G1 A5), so a no-op is a refusal.
        if (account.OpeningEquals(command.OpeningBalance, command.OpeningDate))
        {
            return new AccountCommandResult(LedgerOutcome.OpeningBalanceUnchanged, null);
        }

        account.TryCorrectOpening(command.OpeningBalance, command.OpeningDate, holdsTransaction: false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerAccountOpeningBalanceCorrect, null, account.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);

        // The correction only happens while the account holds no transaction, so its net is zero.
        return new AccountCommandResult(
            LedgerOutcome.Succeeded, AccountMapper.ToDto(account, default, today), command.AccountId);
    }
}
