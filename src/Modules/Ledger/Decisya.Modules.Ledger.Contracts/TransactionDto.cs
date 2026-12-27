using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// A live transaction (issue #413). <see cref="Amount"/> is positive; <see cref="Direction"/> gives the sign.
/// <see cref="CreatedBy"/> and <see cref="LastEditedBy"/> are <see cref="TransactionActors"/> values only (R-P22).
/// <see cref="Version"/> is opaque text.
/// </summary>
public sealed record TransactionDto(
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
    Guid? CategoryId,
    Guid? SubcategoryId);
