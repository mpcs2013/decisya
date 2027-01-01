using Decisya.Modules.Ledger.Domain;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>Which category filter a search carries (issue #477, A6 and A7).</summary>
internal enum CategoryFilterKind
{
    Any = 0,
    Uncategorised = 1,
    Category = 2,
    Subcategory = 3,
}

/// <summary>
/// A validated search (issue #477). <see cref="CategoryId"/> is set for <see cref="CategoryFilterKind.Category"/> and
/// <see cref="CategoryFilterKind.Subcategory"/>, <see cref="SubcategoryId"/> for the latter only. Every value is
/// personal data: never logged.
/// </summary>
internal sealed record TransactionSearch(
    Guid? AccountId,
    PayeeSearchText? Payee,
    CategoryFilterKind CategoryKind,
    Guid? CategoryId,
    Guid? SubcategoryId,
    LocalDate? From,
    LocalDate? To,
    int PageSize,
    TransactionCursor? After);
