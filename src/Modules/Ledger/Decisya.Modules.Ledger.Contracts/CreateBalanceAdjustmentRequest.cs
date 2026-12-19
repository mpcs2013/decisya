namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// <c>POST /api/ledger/accounts/{accountId}/balance-adjustments</c> (issue #394). Both members required.
/// </summary>
/// <param name="NewBalance">The balance the caller wants, within +/-(2^53-1), in the account's currency.</param>
/// <param name="ExpectedBalance">The account's current balance as the caller last read it (the register's balance), in the account's currency.</param>
public sealed record CreateBalanceAdjustmentRequest(MoneyDto NewBalance, MoneyDto ExpectedBalance);
