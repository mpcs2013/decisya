using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The two category reads (issue #460, G2 "CategoryQueries"): the space's categories and one by id, through the tenant
/// filter. The categories are read in one SQL statement, so names and counts come from one snapshot; no explicit
/// transaction. A count covers live transactions only. The write handlers use the static readers inside their own
/// transaction. A list with no category reads the book in a second statement, after the categories (issue #462): a
/// book read as pending at that point means the space had never held a category then, so an open offer is never shown
/// wrongly. Each entry's <c>Favourite</c> is the viewer's own mark only (issue #463, NFR-106).
/// </summary>
internal sealed class CategoryQueries(
    LedgerDbContext db, ICurrentTenant tenant, ICurrentCaller caller, ILogger<CategoryQueries> logger)
{
    public async Task<CategoryListResponse> ListAsync(CancellationToken cancellationToken)
    {
        using var span = LedgerTelemetry.StartSpan("Ledger.ListCategories", tenant);

        try
        {
            var rows = await ReadAsync(db, null, caller, cancellationToken).ConfigureAwait(false);

            // The order matters (G3 M462-04 (c)): the categories first, then the book.
            var offered = false;
            if (rows.Count == 0)
            {
                var stored = await db.CategoryBooks
                    .AsNoTracking()
                    .Select(b => (StarterOffer?)b.StarterOffer)
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);
                offered = StarterOfferRule.IsOpen(stored, 0);
            }

            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(LedgerTelemetry.OperationCategoryList, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);

            return CategoryMapper.ToList(rows, offered);
        }
        catch (Exception)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultError);
            LedgerTelemetry.Record(LedgerTelemetry.OperationCategoryList, LedgerTelemetry.ResultError, LedgerTelemetry.ReasonNone);
            throw;
        }
    }

    /// <summary>The category, or <see langword="null"/> when it is missing or another space's (the two cannot be told apart).</summary>
    public async Task<CategoryDto?> GetAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        using var span = LedgerTelemetry.StartSpan("Ledger.GetCategory", tenant);

        try
        {
            var rows = await ReadAsync(db, categoryId, caller, cancellationToken).ConfigureAwait(false);
            if (rows.Count == 0)
            {
                LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultRefused);
                LedgerTelemetry.Record(LedgerTelemetry.OperationCategoryGet, LedgerTelemetry.ResultRefused, LedgerTelemetry.ReasonNotFound);
                LedgerLog.Refused(logger, LedgerTelemetry.OperationCategoryGet, LedgerTelemetry.ResultRefused, LedgerTelemetry.ReasonNotFound);
                return null;
            }

            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(LedgerTelemetry.OperationCategoryGet, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);

            return CategoryMapper.ToDto(rows[0]);
        }
        catch (Exception)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultError);
            LedgerTelemetry.Record(LedgerTelemetry.OperationCategoryGet, LedgerTelemetry.ResultError, LedgerTelemetry.ReasonNone);
            throw;
        }
    }

    /// <summary>Every category of the space, or only <paramref name="categoryId"/>, unsorted.</summary>
    internal static async Task<List<CategoryRow>> ReadAsync(
        LedgerDbContext db, Guid? categoryId, ICurrentCaller viewer, CancellationToken cancellationToken)
    {
        var person = viewer.PersonId;
        var categories = db.Categories.AsNoTracking();
        if (categoryId is { } only)
        {
            categories = categories.Where(c => c.Id == only);
        }

        var found = await categories
            .Select(c => new
            {
                c.Id,
                c.Name,
                DirectCount = db.Transactions.Count(t => t.CategoryId == c.Id && t.DeletedAt == null),
                Subcategories = db.Subcategories
                    .Where(s => s.CategoryId == c.Id)
                    .Select(s => new
                    {
                        s.Id,
                        s.CategoryId,
                        s.Name,
                        TransactionCount = db.Transactions.Count(t => t.SubcategoryId == s.Id && t.DeletedAt == null),
                        Favourite = db.CategoryFavourites.Any(f => f.SubcategoryId == s.Id && f.PersonId == person),
                    })
                    .ToList(),
                Favourite = db.CategoryFavourites.Any(f => f.CategoryId == c.Id && f.PersonId == person),
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return found.ConvertAll(c => new CategoryRow(
            c.Id,
            c.Name,
            c.DirectCount,
            c.Subcategories.ConvertAll(s =>
                new SubcategoryRow(s.Id, s.CategoryId, s.Name, s.TransactionCount, s.Favourite)),
            c.Favourite));
    }

    /// <summary>One sub-category with its count. The caller has already found it in this transaction.</summary>
    internal static async Task<SubcategoryRow> ReadSubcategoryAsync(
        LedgerDbContext db, Guid subcategoryId, ICurrentCaller viewer, CancellationToken cancellationToken)
    {
        var person = viewer.PersonId;
        var found = await db.Subcategories
            .AsNoTracking()
            .Where(s => s.Id == subcategoryId)
            .Select(s => new
            {
                s.Id,
                s.CategoryId,
                s.Name,
                TransactionCount = db.Transactions.Count(t => t.SubcategoryId == s.Id && t.DeletedAt == null),
                Favourite = db.CategoryFavourites.Any(f => f.SubcategoryId == s.Id && f.PersonId == person),
            })
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        return new SubcategoryRow(found.Id, found.CategoryId, found.Name, found.TransactionCount, found.Favourite);
    }
}
