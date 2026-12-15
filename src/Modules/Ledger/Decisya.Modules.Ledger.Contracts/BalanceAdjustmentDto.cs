namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// The answer to a set-balance write (issue #394): the adjustment as stored (Kind = balanceAdjustment, Payee = null,
/// Note = null) and the account's current balance after it, from the same database transaction. <see cref="Balance"/>
/// equals the request's NewBalance.
/// </summary>
public sealed record BalanceAdjustmentDto(TransactionDto Transaction, MoneyDto Balance);
