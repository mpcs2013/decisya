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
/// Marks or unmarks a category or sub-category as the caller's own favourite (issue #463, G2 Q5; G3 M463-01, M463-02).
/// Under the category book lock: the entry's filtered check first, so another space's id is "not found" for both verbs,
/// then the caller's own mark. A request that changes nothing succeeds with no write and no audit record. No limit and
/// no transaction row is involved.
/// </summary>
internal sealed class SetFavouriteHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    IAuditWriter audit,
    IClock clock,
    ILogger<SetFavouriteHandler> logger)
{
    private const string CategoryIndex = "ux_category_favourites_category";
    private const string SubcategoryIndex = "ux_category_favourites_subcategory";

    public async Task<CategoryCommandResult> HandleAsync(SetFavourite command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var operation = command.Marked
            ? LedgerTelemetry.OperationFavouriteMark
            : LedgerTelemetry.OperationFavouriteUnmark;

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, operation, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan(command.Marked ? "Ledger.MarkFavourite" : "Ledger.UnmarkFavourite", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, operation);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, operation, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(SetFavourite command, CancellationToken cancellationToken)
    {
        var tenantId = tenant.Resolution.TenantId;
        var person = caller.PersonId;
        var entryId = command.EntryId;
        var isCategory = command.Level == FavouriteLevel.Category;
        var succeeded = new CategoryCommandResult(CategoryOutcome.Succeeded, null, null, entryId);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // A space with no book has no entry: nothing is created here.
        if (await CategoryBookLock.TakeAsync(db, cancellationToken).ConfigureAwait(false) != 1)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        var exists = isCategory
            ? await db.Categories.AnyAsync(c => c.Id == entryId, cancellationToken).ConfigureAwait(false)
            : await db.Subcategories.AnyAsync(s => s.Id == entryId, cancellationToken).ConfigureAwait(false);
        if (!exists)
        {
            return new CategoryCommandResult(CategoryOutcome.NotFound);
        }

        var ofEntry = isCategory
            ? db.CategoryFavourites.Where(f => f.CategoryId == entryId)
            : db.CategoryFavourites.Where(f => f.SubcategoryId == entryId);
        var mark = await ofEntry
            .SingleOrDefaultAsync(f => f.PersonId == person, cancellationToken)
            .ConfigureAwait(false);

        if (command.Marked)
        {
            if (mark is not null)
            {
                return succeeded;
            }

            var now = clock.GetCurrentInstant();
            db.CategoryFavourites.Add(isCategory
                ? CategoryFavourite.ForCategory(tenantId, person, entryId, now)
                : CategoryFavourite.ForSubcategory(tenantId, person, entryId, now));
            try
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (UniqueViolation.Is(ex, isCategory ? CategoryIndex : SubcategoryIndex))
            {
                // Already marked. Unreachable under the lock; the index is the second guard.
                db.ChangeTracker.Clear();
                return succeeded;
            }
        }
        else
        {
            if (mark is null)
            {
                return succeeded;
            }

            db.CategoryFavourites.Remove(mark);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var action = command.Marked ? AuditAction.LedgerFavouriteMark : AuditAction.LedgerFavouriteUnmark;
        await audit.AppendAsync(
            new AuditEntry(tenantId, action, null, entryId),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return succeeded;
    }
}
