namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// A transaction's choice (issue #460, G1 D2; G2 Q3): none, a category only, or a category and one of its
/// sub-categories. The row stores one id only: <see cref="StoredCategoryId"/> for a category-only choice,
/// <see cref="StoredSubcategoryId"/> otherwise, whose category is the sub-category's current parent.
/// </summary>
internal readonly record struct CategoryChoice
{
    private CategoryChoice(Guid? categoryId, Guid? subcategoryId)
    {
        CategoryId = categoryId;
        SubcategoryId = subcategoryId;
    }

    public static CategoryChoice None => default;

    /// <summary>The effective category, or null for no choice.</summary>
    public Guid? CategoryId { get; }

    public Guid? SubcategoryId { get; }

    public Guid? StoredCategoryId => SubcategoryId is null ? CategoryId : null;

    public Guid? StoredSubcategoryId => SubcategoryId;

    public static CategoryChoice CategoryOnly(Guid category) => new(category, null);

    public static CategoryChoice WithSubcategory(Guid category, Guid subcategory) => new(category, subcategory);
}
