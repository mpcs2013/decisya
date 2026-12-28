using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// <c>POST /api/ledger/transactions</c> (issue #413, G2 "Contracts"). No default except <see cref="Note"/>: every
/// other member must be present. No tenant, id, creator or editor member can be expressed; an unknown member is refused.
/// </summary>
/// <param name="AccountId">The account's id, canonical hyphenated uuid text.</param>
/// <param name="Date">ISO calendar date <c>yyyy-MM-dd</c>.</param>
/// <param name="Direction">One of <see cref="TransactionDirections"/>.</param>
/// <param name="Amount">ADR-0027 Money: <c>amountMinor</c> 1 to 2^53-1; the currency must equal the account's, else <c>ledger.currency_mismatch</c> (no conversion).</param>
/// <param name="Payee">1 to 80 characters after trimming. Personal data: never logged.</param>
/// <param name="Note">Optional, at most 500 characters after trimming. Personal data: never logged.</param>
/// <param name="CategoryId">Optional category, canonical uuid text (issue #460). Absent or null: uncategorised.</param>
/// <param name="SubcategoryId">Optional sub-category of <paramref name="CategoryId"/>; needs it.</param>
public sealed record CreateTransactionRequest(
    string AccountId,
    string Date,
    string Direction,
    MoneyDto Amount,
    [property: Sensitive] string Payee,
    [property: Sensitive] string? Note = null,
    string? CategoryId = null,
    string? SubcategoryId = null);
