namespace Decisya.Modules.Ledger.Contracts;

/// <summary><c>GET /api/ledger/categories</c>: both levels sorted, and the space's usage (issue #460).</summary>
/// <param name="Categories">Sorted by name, ignoring case.</param>
/// <param name="Usage">Used and limit of the space's categories.</param>
public sealed record CategoryListResponse(IReadOnlyList<CategoryDto> Categories, CategoryUsageDto Usage);
