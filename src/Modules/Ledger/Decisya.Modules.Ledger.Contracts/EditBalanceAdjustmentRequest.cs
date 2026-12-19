namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// <c>PUT /api/ledger/transactions/{transactionId}/balance-adjustment</c> (issue #394, A17). Every member required.
/// The #413 edit without payee and note: an adjustment has neither. Another account of the space is a move.
/// </summary>
/// <param name="Version">The opaque version the caller read (decimal text).</param>
/// <param name="AccountId">The transaction's account after the edit.</param>
/// <param name="Date">ISO calendar date <c>yyyy-MM-dd</c>.</param>
/// <param name="Direction">One of <see cref="TransactionDirections"/>.</param>
/// <param name="Amount">ADR-0027 Money in the (destination) account's currency.</param>
public sealed record EditBalanceAdjustmentRequest(
    string Version,
    string AccountId,
    string Date,
    string Direction,
    MoneyDto Amount);
