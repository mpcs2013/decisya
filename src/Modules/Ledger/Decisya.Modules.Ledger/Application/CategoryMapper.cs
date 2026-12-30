using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// One sub-category as read, with its live transaction count. <paramref name="Favourite"/> is the caller's own mark.
/// </summary>
internal sealed record SubcategoryRow(Guid Id, Guid CategoryId, string Name, int TransactionCount, bool Favourite);

/// <summary>
/// One category as read: <paramref name="DirectCount"/> counts the live category-only choices and
/// <paramref name="Favourite"/> is the caller's own mark.
/// </summary>
internal sealed record CategoryRow(
    Guid Id, string Name, int DirectCount, IReadOnlyList<SubcategoryRow> Subcategories, bool Favourite);

/// <summary>Maps the category reads to the wire (issue #460): sorted, with counts and the shown limits.</summary>
internal static class CategoryMapper
{
    public static SubcategoryDto ToDto(SubcategoryRow row) =>
        new(row.Id, row.CategoryId, row.Name, row.TransactionCount, row.Favourite);

    public static CategoryDto ToDto(CategoryRow row)
    {
        var subcategories = new List<SubcategoryRow>(row.Subcategories);
        subcategories.Sort(static (a, b) => CategoryOrder.Compare(a.Name, a.Id, b.Name, b.Id));

        var total = row.DirectCount;
        var items = new List<SubcategoryDto>(subcategories.Count);
        foreach (var subcategory in subcategories)
        {
            total += subcategory.TransactionCount;
            items.Add(ToDto(subcategory));
        }

        return new CategoryDto(
            row.Id,
            row.Name,
            total,
            items,
            new CategoryUsageDto(items.Count, CategoryLimitCheck.ShownSubcategoryLimit),
            row.Favourite);
    }

    public static CategoryListResponse ToList(IReadOnlyList<CategoryRow> rows, bool offered)
    {
        var sorted = new List<CategoryRow>(rows);
        sorted.Sort(static (a, b) => CategoryOrder.Compare(a.Name, a.Id, b.Name, b.Id));

        var items = new List<CategoryDto>(sorted.Count);
        foreach (var row in sorted)
        {
            items.Add(ToDto(row));
        }

        return new CategoryListResponse(
            items,
            new CategoryUsageDto(items.Count, CategoryLimitCheck.ShownCategoryLimit),
            offered ? StarterSetMapper.Dto : null);
    }
}
