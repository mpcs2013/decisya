using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The bulk statements of a category or sub-category delete (issue #460, G2 "Delete semantics"; G3 M460-02). Called
/// only by the two delete handlers, after the category book, the account book and every account are locked. The tenant
/// filter applies to every statement, the subquery included. The clears cover live, pending and expired rows and change
/// neither the version nor the last editor. No TenantId expression appears here (BulkTenantMoveRule).
/// </summary>
internal static class CategoryRemoval
{
    /// <summary>Makes every transaction of the category, directly or through a sub-category, uncategorised.</summary>
    public static async Task ClearCategoryAsync(LedgerDbContext db, Guid categoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        await db.Transactions
            .Where(t => t.CategoryId == categoryId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(t => t.CategoryId, (Guid?)null),
                cancellationToken)
            .ConfigureAwait(false);

        await db.Transactions
            .Where(t => db.Subcategories
                .Where(s => s.CategoryId == categoryId)
                .Select(s => (Guid?)s.Id)
                .Contains(t.SubcategoryId))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(t => t.SubcategoryId, (Guid?)null),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The transactions of a sub-category keep its category (D13).</summary>
    public static Task<int> ClearSubcategoryAsync(
        LedgerDbContext db, Guid subcategoryId, Guid parentCategoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        Guid? parent = parentCategoryId;
        return db.Transactions
            .Where(t => t.SubcategoryId == subcategoryId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.CategoryId, parent)
                    .SetProperty(t => t.SubcategoryId, (Guid?)null),
                cancellationToken);
    }

    /// <summary>
    /// Removes every person's mark of the category and of each sub-category it holds now (issue #463, M463-03). Runs
    /// before the sub-categories are deleted: the foreign keys do not cascade.
    /// </summary>
    public static async Task DeleteFavouritesOfCategoryAsync(
        LedgerDbContext db, Guid categoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        await db.CategoryFavourites
            .Where(f => f.CategoryId == categoryId)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

        await db.CategoryFavourites
            .Where(f => db.Subcategories
                .Where(s => s.CategoryId == categoryId)
                .Select(s => (Guid?)s.Id)
                .Contains(f.SubcategoryId))
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Removes every person's mark of the sub-category (issue #463).</summary>
    public static Task<int> DeleteFavouritesOfSubcategoryAsync(
        LedgerDbContext db, Guid subcategoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.CategoryFavourites.Where(f => f.SubcategoryId == subcategoryId).ExecuteDeleteAsync(cancellationToken);
    }

    public static Task<int> DeleteSubcategoriesOfAsync(LedgerDbContext db, Guid categoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.Subcategories.Where(s => s.CategoryId == categoryId).ExecuteDeleteAsync(cancellationToken);
    }

    public static Task<int> DeleteSubcategoryAsync(LedgerDbContext db, Guid subcategoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.Subcategories.Where(s => s.Id == subcategoryId).ExecuteDeleteAsync(cancellationToken);
    }

    public static Task<int> DeleteCategoryAsync(LedgerDbContext db, Guid categoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.Categories.Where(c => c.Id == categoryId).ExecuteDeleteAsync(cancellationToken);
    }
}
