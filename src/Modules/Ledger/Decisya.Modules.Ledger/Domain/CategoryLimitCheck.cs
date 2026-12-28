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
}
