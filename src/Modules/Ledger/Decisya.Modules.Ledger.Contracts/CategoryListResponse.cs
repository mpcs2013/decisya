namespace Decisya.Modules.Ledger.Contracts;

/// <summary><c>GET /api/ledger/categories</c>: both levels sorted, and the space's usage (issue #460).</summary>
/// <param name="Categories">Sorted by name, ignoring case.</param>
/// <param name="Usage">Used and limit of the space's categories.</param>
/// <param name="StarterSet">Null unless the starter offer is open (issue #462); then the sets in <c>en</c>, <c>de</c>, <c>fr</c>, <c>pt</c> order.</param>
public sealed record CategoryListResponse(
    IReadOnlyList<CategoryDto> Categories,
    CategoryUsageDto Usage,
    IReadOnlyList<StarterSetLanguageDto>? StarterSet);
