using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>One starter category's name and its sub-category names, in the set's order (issue #462).</summary>
/// <param name="Name">Constant product text; personal data once accepted, so never logged.</param>
/// <param name="Subcategories">The names, in the set's order.</param>
public sealed record StarterCategoryDto(
    [property: Sensitive] string Name,
    [property: Sensitive] IReadOnlyList<string> Subcategories);
