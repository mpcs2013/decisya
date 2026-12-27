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
/// Adds a transaction (issue #413, G2 "CreateTransactionHandler"; G3 M413-01 to M413-04). One explicit transaction at READ
/// COMMITTED, no retry: take the account's row lock, purge the account's expired deletions, check the currency and the
/// balance range, find or create the payee, add the transaction and its audit record, commit. A refusal disposes the
/// transaction uncommitted, so it leaves no audit record, no lock change and no purge.
/// </summary>
internal sealed class CreateTransactionHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    ITenantMemberSet memberSet,
    IAuditWriter audit,
    IClock clock,
    ILogger<CreateTransactionHandler> logger)
{
    private const string AccountForeignKey = "fk_transactions_account";
    private const string CategoryForeignKey = "fk_transactions_category";
    private const string SubcategoryForeignKey = "fk_transactions_subcategory";

    public async Task<TransactionCommandResult> HandleAsync(CreateTransaction command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationTransactionCreate, LedgerTelemetry.ReasonForbidden);
            return new TransactionCommandResult(TransactionOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.CreateTransaction", tenant);

        TransactionCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationTransactionCreate);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationTransactionCreate, result);
        return result;
    }

    private async Task<TransactionCommandResult> ExecuteAsync(CreateTransaction command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();
        var today = LedgerToday.From(now);

        // Before any query, so a request with an unreachable database still gets its 400.
        if (!TransactionLimits.DateAllowed(command.Date, today))
        {
            return new TransactionCommandResult(TransactionOutcome.DateInvalid);
        }

        // A separate Tenancy connection, read before the transaction begins; a failure here writes nothing.
        var members = await memberSet.GetCurrentAsync(cancellationToken).ConfigureAwait(false);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await AccountLock.TakeAsync(db, command.AccountId, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        var purged = await ExpiredTransactionPurge.RunAsync(db, command.AccountId, now, cancellationToken).ConfigureAwait(false);

        var account = await db.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == command.AccountId, cancellationToken)
            .ConfigureAwait(false);
        if (account is null)
        {
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }

        // Q-2 B: the account's currency applies; there is no conversion.
        if (command.Amount.Currency != account.Currency)
        {
            return new TransactionCommandResult(TransactionOutcome.CurrencyMismatch);
        }

        // Issue #460: one answer for every choice that is not the space's (G3 M460-01 (b)).
        var resolved = await CategoryChoiceResolver
            .ResolveAsync(db, command.CategoryId, command.SubcategoryId, cancellationToken)
            .ConfigureAwait(false);
        if (resolved is not { } choice)
        {
            return new TransactionCommandResult(TransactionOutcome.CategoryUnavailable);
        }

        var amountMinor = command.Amount.ToMinorUnits();
        var id = Guid.CreateVersion7();
        var added = new PathItem(
            command.Date, LedgerTransaction.StoredInstant(now), id, TransactionDirectionText.Signed(command.Direction, amountMinor));
        if (!await BalanceGuard.AllowsAsync(db, account, null, added, cancellationToken).ConfigureAwait(false))
        {
            return new TransactionCommandResult(TransactionOutcome.BalanceOutOfRange);
        }

        var payeeId = await PayeeBook.ResolveAsync(db, tenantId, command.Payee, now, cancellationToken).ConfigureAwait(false);

        var actor = caller.PersonId;
        var transaction = LedgerTransaction.Record(
            tenantId, account.Id, account.Currency, command.Date, command.Direction, amountMinor, payeeId, command.Note, choice, actor, now, id);
        db.Transactions.Add(transaction);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ForeignKeyViolation.Is(ex, AccountForeignKey))
        {
            // The account was deleted between the lock and the insert: the foreign key is the second guard.
            return new TransactionCommandResult(TransactionOutcome.NotFound);
        }
        catch (DbUpdateException ex) when (ForeignKeyViolation.Is(ex, CategoryForeignKey)
            || ForeignKeyViolation.Is(ex, SubcategoryForeignKey))
        {
            return new TransactionCommandResult(TransactionOutcome.CategoryUnavailable);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerTransactionCreate, null, transaction.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        LedgerTelemetry.RecordPurged(purged);
        return new TransactionCommandResult(
            TransactionOutcome.Succeeded,
            TransactionMapper.ToDto(transaction, command.Payee.Value, choice.CategoryId, actor, members),
            null,
            transaction.Id);
    }
}
