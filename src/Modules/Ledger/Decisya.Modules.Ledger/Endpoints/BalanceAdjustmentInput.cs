using Decisya.Modules.Ledger.Contracts;
using Decisya.SharedKernel;

namespace Decisya.Modules.Ledger.Endpoints;

/// <summary>
/// The shape checks of a set-balance request, after parsing and before any database access (issue #394, G2 D6). The
/// order: the new balance's currency, its amount range, the expected balance's currency, its amount range, then the
/// two currencies' equality. The match with the account's currency needs the account and is the handler's check under
/// the lock. Nothing here logs or echoes a value.
/// </summary>
internal static class BalanceAdjustmentInput
{
    /// <summary>Returns a <see cref="LedgerErrorCodes"/> value, or <see langword="null"/> when both balances are valid.</summary>
    public static string? Read(MoneyDto newBalance, MoneyDto expectedBalance, out Money newMoney, out Money expectedMoney)
    {
        newMoney = default;
        expectedMoney = default;

        if (!AccountInput.TryReadCurrency(newBalance.Currency, out var newCurrency))
        {
            return LedgerErrorCodes.CurrencyInvalid;
        }

        if (newBalance.AmountMinor is < MoneyDto.MinAmountMinor or > MoneyDto.MaxAmountMinor)
        {
            return LedgerErrorCodes.AmountInvalid;
        }

        if (!AccountInput.TryReadCurrency(expectedBalance.Currency, out var expectedCurrency))
        {
            return LedgerErrorCodes.CurrencyInvalid;
        }

        if (expectedBalance.AmountMinor is < MoneyDto.MinAmountMinor or > MoneyDto.MaxAmountMinor)
        {
            return LedgerErrorCodes.AmountInvalid;
        }

        if (newCurrency != expectedCurrency)
        {
            return LedgerErrorCodes.CurrencyMismatch;
        }

        newMoney = Money.FromMinorUnits(newBalance.AmountMinor, newCurrency);
        expectedMoney = Money.FromMinorUnits(expectedBalance.AmountMinor, expectedCurrency);
        return null;
    }
}
