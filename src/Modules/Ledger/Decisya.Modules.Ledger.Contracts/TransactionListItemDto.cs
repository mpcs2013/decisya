using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// One register line (issue #413): the <see cref="TransactionDto"/> members plus the balance after it in the stable
/// order (the opening-anchor rule: forward from the anchor for counting items, backward for history items).
/// </summary>
public sealed record TransactionListItemDto(
    Guid Id,
    Guid AccountId,
    string Date,
    string Direction,
    string Kind,
    MoneyDto Amount,
    [property: Sensitive] string? Payee,
    [property: Sensitive] string? Note,
    string CreatedBy,
    string LastEditedBy,
    string Version,
    MoneyDto BalanceAfter,
    Guid? CategoryId,
    Guid? SubcategoryId);
