using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Deletes a category with its sub-categories and leaves its transactions uncategorised (issue #460, G2 "Delete
/// semantics"; D4; G3 M460-02). Lock order: the category book (class 0), the account book (1), every account in
/// ascending order (2); only then <see cref="CategoryRemoval"/>. One audit record, none per transaction (A5).
/// </summary>
internal sealed class DeleteCategoryHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    ILogger<DeleteCategoryHandler> logger)
{
    public async Task<CategoryCommandResult> HandleAsync(DeleteCategory command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationCategoryDelete, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.DeleteCategory", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationCategoryDelete);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationCategoryDelete, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(DeleteCategory command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();
        var categoryId = command.CategoryId;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        // Before any account lock: an unknown or another space's id takes none.
        if (!await db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        await AccountBooks.EnsureAsync(db, tenantId, now, cancellationToken).ConfigureAwait(false);
        if (await AccountBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException("The account book lock did not match exactly one row.");
        }

        await AccountLock.TakeAllInOrderAsync(db, cancellationToken).ConfigureAwait(false);

        await CategoryRemoval.ClearCategoryAsync(db, categoryId, cancellationToken).ConfigureAwait(false);
        await CategoryRemoval.DeleteFavouritesOfCategoryAsync(db, categoryId, cancellationToken).ConfigureAwait(false);
        await CategoryRemoval.DeleteSubcategoriesOfAsync(db, categoryId, cancellationToken).ConfigureAwait(false);
        if (await CategoryRemoval.DeleteCategoryAsync(db, categoryId, cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException("The category delete did not match exactly one row.");
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerCategoryDelete, null, categoryId),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CategoryCommandResult(CategoryOutcome.Succeeded, null, null, categoryId);
    }
}
