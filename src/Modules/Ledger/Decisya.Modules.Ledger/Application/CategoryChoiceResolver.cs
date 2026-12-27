using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Checks a transaction's requested choice against the space's entries, through the tenant filter (issue #460, G2;
/// G3 M460-01 (b)). An unknown, deleted or another space's id and a sub-category of another category all give the
/// same answer: <see langword="null"/>.
/// </summary>
internal static class CategoryChoiceResolver
{
    public static async Task<CategoryChoice?> ResolveAsync(
        LedgerDbContext db, Guid? categoryId, Guid? subcategoryId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (categoryId is not { } category)
        {
            // The endpoint already refuses a sub-category without a category.
            return subcategoryId is null ? CategoryChoice.None : null;
        }

        if (subcategoryId is not { } subcategory)
        {
            var exists = await db.Categories.AnyAsync(c => c.Id == category, cancellationToken).ConfigureAwait(false);
            return exists ? CategoryChoice.CategoryOnly(category) : null;
        }

        var belongs = await db.Subcategories
            .AnyAsync(s => s.Id == subcategory && s.CategoryId == category, cancellationToken)
            .ConfigureAwait(false);
        return belongs ? CategoryChoice.WithSubcategory(category, subcategory) : null;
    }

    /// <summary>The effective category of a stored pair: the category itself, or the sub-category's parent.</summary>
    public static async Task<Guid?> EffectiveCategoryAsync(
        LedgerDbContext db, LedgerTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(transaction);

        if (transaction.SubcategoryId is not { } subcategory)
        {
            return transaction.CategoryId;
        }

        return await db.Subcategories
            .AsNoTracking()
            .Where(s => s.Id == subcategory)
            .Select(s => (Guid?)s.CategoryId)
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
