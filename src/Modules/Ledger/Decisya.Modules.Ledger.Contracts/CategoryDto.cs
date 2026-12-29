using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>A category with its sub-categories (issue #460).</summary>
/// <param name="Id">The category's id.</param>
/// <param name="Name">As typed after trimming. Personal data: never logged.</param>
/// <param name="TransactionCount">The live transactions whose effective category is this one (category only or through a sub-category).</param>
/// <param name="Subcategories">Sorted by name, ignoring case.</param>
/// <param name="SubcategoryUsage">Used and limit of this category's sub-categories.</param>
/// <param name="Favourite">True when the caller has marked this category as their own favourite. It never reflects
/// another person's marks, and a marked sub-category does not set it (D11).</param>
public sealed record CategoryDto(
    Guid Id,
    [property: Sensitive] string Name,
    int TransactionCount,
    IReadOnlyList<SubcategoryDto> Subcategories,
    CategoryUsageDto SubcategoryUsage,
    bool Favourite);
