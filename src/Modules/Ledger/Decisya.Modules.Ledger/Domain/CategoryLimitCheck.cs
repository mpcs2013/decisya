namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The one place the category limits are applied (issue #460, G2 Q2; D7, A12). A new entry is allowed while the level
/// holds fewer than the limit; a level above the limit keeps everything it has.
/// </summary>
internal static class CategoryLimitCheck
{
    internal static int ShownCategoryLimit => CategoryLimits.CategoriesPerSpace;

    internal static int ShownSubcategoryLimit => CategoryLimits.SubcategoriesPerCategory;

    internal static bool AllowsCategory(int used) => used < CategoryLimits.CategoriesPerSpace;

    internal static bool AllowsSubcategory(int usedInTarget) => usedInTarget < CategoryLimits.SubcategoriesPerCategory;

    /// <summary>Whether <paramref name="adding"/> categories all fit (issue #462: a set is added whole or not at all).</summary>
    internal static bool AllowsCategories(int used, int adding) => used + adding <= CategoryLimits.CategoriesPerSpace;

    /// <summary>Whether <paramref name="adding"/> sub-categories all fit in one category (issue #462).</summary>
    internal static bool AllowsSubcategories(int usedInTarget, int adding) =>
        usedInTarget + adding <= CategoryLimits.SubcategoriesPerCategory;
}
