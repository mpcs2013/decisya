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
/// Creates a sub-category under one category (issue #460, G2; G3 M460-03). Under the category book lock: the parent's
/// filtered load first ("not found" before any business refusal), then the count, the name, add, audit, commit.
/// </summary>
internal sealed class CreateSubcategoryHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    ILogger<CreateSubcategoryHandler> logger)
{
    private const string NameIndex = "ux_subcategories_tenant_category_name_key";

    public async Task<CategoryCommandResult> HandleAsync(CreateSubcategory command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationSubcategoryCreate, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.CreateSubcategory", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationSubcategoryCreate);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationSubcategoryCreate, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(CreateSubcategory command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();
        var categoryId = command.CategoryId;

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await CategoryBooks.EnsureAsync(db, tenantId, now, cancellationToken).ConfigureAwait(false);
        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException("The category book lock did not match exactly one row.");
        }

        if (!await db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken).ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        var used = await db.Subcategories
            .CountAsync(s => s.CategoryId == categoryId, cancellationToken)
            .ConfigureAwait(false);
        if (!CategoryLimitCheck.AllowsSubcategory(used))
        {
            return new CategoryCommandResult(CategoryOutcome.SubcategoryLimitReached);
        }

        var folded = command.Name.Key;
        if (await db.Subcategories
            .AnyAsync(s => s.CategoryId == categoryId && s.NameKey == folded, cancellationToken)
            .ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        var subcategory = Subcategory.Create(tenantId, categoryId, command.Name, now);
        db.Subcategories.Add(subcategory);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, NameIndex))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerSubcategoryCreate, null, subcategory.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        // A new id has no mark.
        var dto = CategoryMapper.ToDto(
            new SubcategoryRow(subcategory.Id, categoryId, subcategory.Name, 0, Favourite: false));
        return new CategoryCommandResult(CategoryOutcome.Succeeded, null, dto, subcategory.Id);
    }
}
