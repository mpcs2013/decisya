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
/// Adds the starter set (issue #462, G2; G3 M462-03, M462-04). One transaction at READ COMMITTED, no retry: ensure and
/// lock the category book (class 0), count, ask <see cref="StarterOfferRule"/>, add the 16 entries, accept the offer,
/// audit, commit. All or nothing: a refusal or a failure disposes the transaction uncommitted. No unique or foreign key
/// violation is mapped: under class 0 the space is empty and the set's keys are unique, so either is a defect.
/// </summary>
internal sealed class AcceptStarterSetHandler(
    LedgerDbContext db,
    ICurrentTenant tenant,
    IAuditWriter audit,
    IClock clock,
    ILogger<AcceptStarterSetHandler> logger)
{
    public async Task<CategoryCommandResult> HandleAsync(AcceptStarterSet command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            LedgerWriteReport.Refused(logger, null, LedgerTelemetry.OperationStarterSetAccept, LedgerTelemetry.ReasonForbidden);
            return new CategoryCommandResult(CategoryOutcome.Forbidden);
        }

        using var span = LedgerTelemetry.StartSpan("Ledger.AcceptStarterSet", tenant);

        CategoryCommandResult result;
        try
        {
            result = await ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, LedgerTelemetry.OperationStarterSetAccept);
            throw;
        }

        LedgerWriteReport.Completed(logger, span, LedgerTelemetry.OperationStarterSetAccept, result);
        return result;
    }

    private async Task<CategoryCommandResult> ExecuteAsync(AcceptStarterSet command, CancellationToken cancellationToken)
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

        // Unreachable on Free (an open offer means 0 categories); a set that would not fit is refused whole.
        if (!CategoryLimitCheck.AllowsCategories(used, StarterSet.CategoryCount))
        {
            return new CategoryCommandResult(CategoryOutcome.CategoryLimitReached);
        }

        if (!CategoryLimitCheck.AllowsSubcategories(0, StarterSet.SubcategoryCount))
        {
            return new CategoryCommandResult(CategoryOutcome.SubcategoryLimitReached);
        }

        foreach (var starter in StarterSet.For(command.Language))
        {
            var category = Category.Create(tenantId, Named(starter.Name), now);
            db.Categories.Add(category);
            foreach (var name in starter.Subcategories)
            {
                db.Subcategories.Add(Subcategory.Create(tenantId, category.Id, Named(name), now));
            }
        }

        book.Accept();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await audit.AppendAsync(
            new AuditEntry(tenantId, AuditAction.LedgerStarterSetAccept, null, book.Id),
            tx.GetDbTransaction(),
            cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);

        return new CategoryCommandResult(CategoryOutcome.Succeeded, EntryId: book.Id);
    }

    // The message holds no name: a constant that fails the name rules is a defect the unit tests prevent.
    private static CategoryName Named(string raw) =>
        CategoryName.TryCreate(raw, out var name)
            ? name
            : throw new InvalidOperationException("A starter set name does not pass the category name rules.");
}
