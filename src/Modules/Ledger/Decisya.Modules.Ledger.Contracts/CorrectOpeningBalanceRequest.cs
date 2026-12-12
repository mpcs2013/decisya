namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// <c>PUT /api/ledger/accounts/{accountId}/opening-balance</c> (issue #393). No member has a default: both must be
/// present (null allowed), so a correction always restates the pair. <c>{ "openingBalance": null, "openingDate": null }</c>
/// clears the opening balance to zero with no date.
/// </summary>
/// <param name="OpeningBalance">The corrected opening balance in the account's currency, or null for none.</param>
/// <param name="OpeningDate">The corrected opening date, present exactly when the balance is.</param>
public sealed record CorrectOpeningBalanceRequest(MoneyDto? OpeningBalance, string? OpeningDate);
