using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Deletes a sub-category; its transactions keep the category (issue #460, D13; G3 M460-02). The lock order of
/// <see cref="DeleteCategoryHandler"/>, then <see cref="CategoryRemoval"/>. One audit record.
/// </summary>
internal sealed class DeleteSubcategoryHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    ILogger<DeleteSubcategoryHandler> logger)
{
    public async Task<CategoryCommandResult> HandleAsync(DeleteSubcategory command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationSubcategoryDelete, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.DeleteSubcategory", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationSubcategoryDelete);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationSubcategoryDelete, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(DeleteSubcategory command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();
        var subcategoryId = command.SubcategoryId;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        // Before any account lock. The parent cannot change: a move needs the lock held here.
        var parentId = await db.Subcategories
            .AsNoTracking()
            .Where(s => s.Id == subcategoryId)
            .Select(s => (Guid?)s.CategoryId)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (parentId is not { } parent)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        await AccountBooks.EnsureAsync(db, tenantId, now, cancellationToken).ConfigureAwait(false);
        if (await AccountBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException("The account book lock did not match exactly one row.");
        }

        await AccountLock.TakeAllInOrderAsync(db, cancellationToken).ConfigureAwait(false);

        await CategoryRemoval.ClearSubcategoryAsync(db, subcategoryId, parent, cancellationToken).ConfigureAwait(false);
        await CategoryRemoval.DeleteFavouritesOfSubcategoryAsync(db, subcategoryId, cancellationToken).ConfigureAwait(false);
        if (await CategoryRemoval.DeleteSubcategoryAsync(db, subcategoryId, cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException("The sub-category delete did not match exactly one row.");
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerSubcategoryDelete, null, subcategoryId),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CategoryCommandResult(CategoryOutcome.Succeeded, null, null, subcategoryId);
    }
}
