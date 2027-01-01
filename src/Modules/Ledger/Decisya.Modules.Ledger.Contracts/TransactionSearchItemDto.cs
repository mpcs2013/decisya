using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// One line of the space's list (issue #477, A3): no note, actor, version or balance. <see cref="Payee"/> is null exactly
/// for a balance adjustment. <see cref="CategoryId"/> is the effective category (over the sub-category's current parent).
/// </summary>
public sealed record TransactionSearchItemDto(
    Guid Id,
    Guid AccountId,
    string Date,
    string Direction,
    string Kind,
    MoneyDto Amount,
    [property: Sensitive] string? Payee,
    Guid? CategoryId,
    Guid? SubcategoryId);
