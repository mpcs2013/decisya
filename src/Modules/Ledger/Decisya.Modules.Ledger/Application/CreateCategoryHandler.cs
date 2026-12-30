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
/// Creates a category (issue #460, G2; G3 M460-03). One transaction at READ COMMITTED, no retry: ensure and lock the
/// category book (class 0), then count, check the name, add, withdraw a pending starter offer, audit, commit. A refusal
/// disposes the transaction uncommitted. The unique index is the authority on names.
/// </summary>
internal sealed class CreateCategoryHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    ILogger<CreateCategoryHandler> logger)
{
    private const string NameIndex = "ux_categories_tenant_name_key";

    public async Task<CategoryCommandResult> HandleAsync(CreateCategory command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationCategoryCreate, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.CreateCategory", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationCategoryCreate);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationCategoryCreate, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(CreateCategory command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var now = clock.GetCurrentInstant();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await CategoryBooks.EnsureAsync(db, tenantId, now, cancellationToken).ConfigureAwait(false);
        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            throw new InvalidOperationException("The category book lock did not match exactly one row.");
        }

        var used = await db.Categories.CountAsync(cancellationToken).ConfigureAwait(false);
        if (!CategoryLimitCheck.AllowsCategory(used))
        {
            return new CategoryCommandResult(CategoryOutcome.CategoryLimitReached);
        }

        var folded = command.Name.Key;
        if (await db.Categories.AnyAsync(c => c.NameKey == folded, cancellationToken).ConfigureAwait(false))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        var category = Category.Create(tenantId, command.Name, now);
        db.Categories.Add(category);

        var book = await db.CategoryBooks.SingleAsync(cancellationToken).ConfigureAwait(false);
        if (book.StarterOffer == StarterOffer.Pending)
        {
            book.Withdraw();
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, NameIndex))
        {
            return new CategoryCommandResult(CategoryOutcome.NameInUse);
        }

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerCategoryCreate, null, category.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        // A new id has no mark.
        var dto = CategoryMapper.ToDto(new CategoryRow(category.Id, category.Name, 0, [], Favourite: false));
        return new CategoryCommandResult(CategoryOutcome.Succeeded, dto, null, category.Id);
    }
}
