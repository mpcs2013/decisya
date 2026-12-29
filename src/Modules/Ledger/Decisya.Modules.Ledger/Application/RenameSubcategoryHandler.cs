using Decisya.Modules.Audit.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Application;

/// <summary>Renames a sub-category (issue #460, G2; owner only at the endpoint). The order of <see cref="RenameCategoryHandler"/>.</summary>
internal sealed class RenameSubcategoryHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    IAuditWriter audit,
    ILogger<RenameSubcategoryHandler> logger)
{
    private const string NameIndex = "ux_subcategories_tenant_category_name_key";

    public async Task<CategoryCommandResult> HandleAsync(RenameSubcategory command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationSubcategoryRename, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.RenameSubcategory", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationSubcategoryRename);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationSubcategoryRename, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(RenameSubcategory command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var subcategoryId = command.SubcategoryId;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        var subcategory = await db.Subcategories
            .SingleOrDefaultAsync(s => s.Id == subcategoryId, cancellationToken)
            .ConfigureAwait(false);
        if (subcategory is null)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        if (string.Equals(subcategory.Name, command.Name.Value, StringComparison.Ordinal))
        {
            return new CategoryCommandResult(CategoryOutcome.Unchanged);
        }

        var folded = command.Name.Key;
        var categoryId = subcategory.CategoryId;
        if (await db.Subcategories
            .AnyAsync(s => s.CategoryId == categoryId && s.NameKey == folded && s.Id != subcategoryId, cancellationToken)
            .ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        subcategory.Rename(command.Name);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, NameIndex))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerSubcategoryRename, null, subcategoryId),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);

        var row = await CategoryQueries.ReadSubcategoryAsync(db, subcategoryId, caller, cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CategoryCommandResult(CategoryOutcome.Succeeded, null, CategoryMapper.ToDto(row), subcategoryId);
    }
}
