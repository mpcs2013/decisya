using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Renames a category (issue #460, G2; owner only at the endpoint). Under the category book lock: the filtered load
/// first, so another space's id is "not found" before any business refusal (G3 M460-01), then unchanged, name in use,
/// write, audit, commit. No version check: the last writer wins (A7).
/// </summary>
internal sealed class RenameCategoryHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    IAuditWriter audit,
    ILogger<RenameCategoryHandler> logger)
{
    private const string NameIndex = "ux_categories_tenant_name_key";

    public async Task<CategoryCommandResult> HandleAsync(RenameCategory command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationCategoryRename, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.RenameCategory", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationCategoryRename);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationCategoryRename, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(RenameCategory command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var categoryId = command.CategoryId;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        var category = await db.Categories
            .SingleOrDefaultAsync(c => c.Id == categoryId, cancellationToken)
            .ConfigureAwait(false);
        if (category is null)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        if (string.Equals(category.Name, command.Name.Value, StringComparison.Ordinal))
        {
            return new CategoryCommandResult(CategoryOutcome.Unchanged);
        }

        var folded = command.Name.Key;
        if (await db.Categories
            .AnyAsync(c => c.NameKey == folded && c.Id != categoryId, cancellationToken)
            .ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        category.Rename(command.Name);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, NameIndex))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerCategoryRename, null, categoryId),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);

        var rows = await CategoryQueries.ReadAsync(db, categoryId, caller, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CategoryCommandResult(CategoryOutcome.Succeeded, CategoryMapper.ToDto(rows[0]), null, categoryId);
    }
}
