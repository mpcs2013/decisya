namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The Free limits of categories (issue #460, G1 D3; G2 Q2). The only places the values appear. No configuration,
/// option, plan, trial or override reads or changes them; EP-03 lifts them with one Pro feature key. Only
/// <see cref="CategoryLimitCheck"/> references them.
/// </summary>
internal static class CategoryLimits
{
    internal const int CategoriesPerSpace = 5;

    internal const int SubcategoriesPerCategory = 5;
}
