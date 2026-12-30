using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Moves a sub-category to another category (issue #460, D5; owner only at the endpoint). Under the category book lock,
/// both the sub-category and the target are loaded through the filter before any name or limit check (G3 M460-01 (a)).
/// One row is written; no transaction row changes, and the audit record holds the sub-category id only.
/// </summary>
internal sealed class MoveSubcategoryHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    IAuditWriter audit,
    ILogger<MoveSubcategoryHandler> logger)
{
    private const string NameIndex = "ux_subcategories_tenant_category_name_key";

    public async Task<CategoryCommandResult> HandleAsync(MoveSubcategory command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationSubcategoryMove, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.MoveSubcategory", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationSubcategoryMove);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationSubcategoryMove, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(MoveSubcategory command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var subcategoryId = command.SubcategoryId;
        var targetId = command.CategoryId;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        var subcategory = await db.Subcategories
            .SingleOrDefaultAsync(s => s.Id == subcategoryId, cancellationToken)
            .ConfigureAwait(false);
        if (subcategory is null
            || !await db.Categories.AnyAsync(c => c.Id == targetId, cancellationToken).ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        if (subcategory.CategoryId == targetId)
        {
            return new CategoryCommandResult(CategoryOutcome.Unchanged);
        }

        var used = await db.Subcategories
            .CountAsync(s => s.CategoryId == targetId, cancellationToken)
            .ConfigureAwait(false);
        if (!CategoryLimitCheck.AllowsSubcategory(used))
        {
            return new CategoryCommandResult(CategoryOutcome.SubcategoryLimitReached);
        }

        var folded = subcategory.NameKey;
        if (await db.Subcategories
            .AnyAsync(s => s.CategoryId == targetId && s.NameKey == folded, cancellationToken)
            .ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        subcategory.MoveTo(targetId);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, NameIndex))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerSubcategoryMove, null, subcategoryId),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);

        var row = await CategoryQueries.ReadSubcategoryAsync(db, subcategoryId, caller, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CategoryCommandResult(CategoryOutcome.Succeeded, null, CategoryMapper.ToDto(row), subcategoryId);
    }
}
