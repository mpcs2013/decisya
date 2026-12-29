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
/// Declines the starter set for good (issue #462, G2; G3 M462-04). One transaction at READ COMMITTED, no retry: ensure
/// and lock the category book (class 0), count, ask <see cref="StarterOfferRule"/>, decline, audit, commit. A space with
/// no book row gets one and declines in the same transaction, so the answer survives any later request.
/// </summary>
internal sealed class DeclineStarterSetHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    ILogger<DeclineStarterSetHandler> logger)
{
    public async Task<CategoryCommandResult> HandleAsync(CancellationToken cancellationToken)
    {
        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationStarterSetDecline, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.DeclineStarterSet", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationStarterSetDecline);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationStarterSetDecline, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await CategoryBooks.EnsureAsync(db, tenantId, now, cancellationToken).ConfigureAwait(false);
        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException("The category book lock did not match exactly one row.");
        }

        var book = await db.CategoryBooks.SingleAsync(cancellationToken).ConfigureAwait(false);
        var used = await db.Categories.CountAsync(cancellationToken).ConfigureAwait(false);
        if (!StarterOfferRule.IsOpen(book.StarterOffer, used))
        {
            return new CategoryCommandResult(CategoryOutcome.StarterSetUnavailable);
        }

        book.Decline();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerStarterSetDecline, null, book.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CategoryCommandResult(CategoryOutcome.Succeeded, EntryId: book.Id);
    }
}
