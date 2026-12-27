using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Contracts;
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
/// Sets an account's balance by adding one balance adjustment (issue #394, G2 D6; G3 M394-01 to M394-05). One explicit
/// transaction at READ COMMITTED, no retry, the #413 shape: take the account's row lock, purge the account's expired
/// deletions, compute the current balance under the lock, refuse a stale view, an unchanged balance and a difference
/// beyond one transaction, add the adjustment and its one audit record, commit. A refusal disposes the transaction
/// uncommitted, so it leaves no audit record, no lock change and no purge. The handler never touches payees (A16).
/// </summary>
internal sealed class CreateBalanceAdjustmentHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    ITenantMemberSet memberSet,
    IAccountActivity activity,
    IAuditWriter audit,
    IClock clock,
    ILogger<CreateBalanceAdjustmentHandler> logger)
{
    private const string AccountForeignKey = "fk_transactions_account";

    public async Task<BalanceAdjustmentCommandResult> HandleAsync(CreateBalanceAdjustment command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationBalanceAdjustmentCreate, LedgerTelemetry.ReasonForbidden);
            return new BalanceAdjustmentCommandResult(TransactionOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.CreateBalanceAdjustment", tenant);

        BalanceAdjustmentCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationBalanceAdjustmentCreate);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationBalanceAdjustmentCreate, result);
        return result;
    }

    private async Task<BalanceAdjustmentCommandResult> ExecuteAsync(CreateBalanceAdjustment command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();
        var today = LedgerToday.From(now);

        // A separate Tenancy connection, read before the transaction begins; a failure here writes nothing.
        var members = await memberSet.GetCurrentAsync(cancellationToken).ConfigureAwait(false);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Missing, malformed and another space's account all answer 0 rows through the tenant filter (BOLA).
        if (await AccountLock.TakeAsync(db, command.AccountId, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new BalanceAdjustmentCommandResult(TransactionOutcome.NotFound);
        }

        var purged = await ExpiredTransactionPurge.RunAsync(db, command.AccountId, now, cancellationToken).ConfigureAwait(false);

        var account = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == command.AccountId, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            return new BalanceAdjustmentCommandResult(TransactionOutcome.NotFound);
        }

        if (command.NewBalance.Currency != account.Currency || command.ExpectedBalance.Currency != account.Currency)
        {
            return new BalanceAdjustmentCommandResult(TransactionOutcome.CurrencyMismatch);
        }

        // The current balance under the lock: the register's counting rule (live rows on or after the opening date).
        var summaries = await activity.SummarizeAsync([account.Id], now, cancellationToken).ConfigureAwait(false);
        var current = checked(account.OpeningBalanceMinor + summaries.GetValueOrDefault(account.Id).NetMinor);

        // A stale view is reported even when the new balance happens to equal the current one.
        if (current != command.ExpectedBalance.ToMinorUnits())
        {
            return new BalanceAdjustmentCommandResult(TransactionOutcome.BalanceChanged);
        }

        var newMinor = command.NewBalance.ToMinorUnits();
        if (newMinor == current)
        {
            return new BalanceAdjustmentCommandResult(TransactionOutcome.BalanceUnchanged);
        }

        // Both values lie within +/-(2^53-1) (the endpoint and the register's range rule), so this cannot overflow a long.
        var delta = checked(newMinor - current);
        var magnitude = Math.Abs(delta);
        if (magnitude > TransactionLimits.MaxAmountMinor)
        {
            return new BalanceAdjustmentCommandResult(TransactionOutcome.AdjustmentOutOfRange);
        }

        // The server picks the date (Q6 A): today, or the opening date when that is later, so the row always counts.
        var date = account.OpeningDate is { } opening && opening > today ? opening : today;
        var direction = delta > 0 ? TransactionDirection.Income : TransactionDirection.Spending;

        var id = Guid.CreateVersion7();
        var added = new PathItem(date, LedgerTransaction.StoredInstant(now), id, delta);
        if (!await BalanceGuard.AllowsAsync(db, account, null, added, cancellationToken).ConfigureAwait(false))
        {
            return new BalanceAdjustmentCommandResult(TransactionOutcome.BalanceOutOfRange);
        }

        var actor = caller.PersonId;
        var transaction = LedgerTransaction.RecordAdjustment(
            tenantId, account.Id, account.Currency, date, direction, magnitude, actor, now, id);
        db.Transactions.Add(transaction);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ForeignKeyViolation.Is(ex, AccountForeignKey))
        {
            // The account was deleted between the lock and the insert: the foreign key is the second guard.
            return new BalanceAdjustmentCommandResult(TransactionOutcome.NotFound);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerBalanceAdjustmentCreate, null, transaction.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);

        var dto = new BalanceAdjustmentDto(
            TransactionMapper.ToDto(transaction, null, null, actor, members),
            TransactionMapper.MoneyOf(checked(current + delta), account.Currency));
        return new BalanceAdjustmentCommandResult(TransactionOutcome.Succeeded, dto, transaction.Id);
    }
}
