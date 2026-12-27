using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// <c>PUT /api/ledger/transactions/{transactionId}</c> (issue #413, G2 "Contracts"). Every member must be present;
/// <see cref="Note"/> null or blank removes the note.
/// </summary>
/// <param name="Version">The opaque version the caller read (decimal text).</param>
/// <param name="AccountId">The transaction's account after the edit; another account of the space is a move.</param>
/// <param name="Date">ISO calendar date <c>yyyy-MM-dd</c>.</param>
/// <param name="Direction">One of <see cref="TransactionDirections"/>.</param>
/// <param name="Amount">ADR-0027 Money in the (destination) account's currency; the amount may change in the same request (no conversion).</param>
/// <param name="Payee">1 to 80 characters after trimming. Personal data: never logged.</param>
/// <param name="Note">At most 500 characters after trimming; null or blank removes it. Personal data: never logged.</param>
/// <param name="CategoryId">The category after the edit, canonical uuid text, or null for none (issue #460). Must be present.</param>
/// <param name="SubcategoryId">The sub-category of <paramref name="CategoryId"/>, or null. Must be present.</param>
public sealed record EditTransactionRequest(
    string Version,
    string AccountId,
    string Date,
    string Direction,
    MoneyDto Amount,
    [property: Sensitive] string Payee,
    [property: Sensitive] string? Note,
    string? CategoryId,
    string? SubcategoryId);
