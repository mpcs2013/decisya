using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The transaction limits Marco decided (issue #413, G1 "Limits confirmed"; G2 "Limits"). Product rules, not
/// application-owned values, so they are constants like <see cref="AccountLimits.PerSpace"/>.
/// </summary>
internal static class TransactionLimits
{
    /// <summary>The largest amount in minor units (2^53 - 1); equal to <c>MoneyDto.MaxAmountMinor</c>.</summary>
    public const long MaxAmountMinor = 9_007_199_254_740_991;

    /// <summary>The earliest transaction date.</summary>
    public static readonly LocalDate MinDate = new(1990, 1, 1);

    /// <summary>How many days after the server's UTC date a transaction may be dated.</summary>
    public const int MaxDaysAhead = 365;

    /// <summary>The initial undo window, and the step of each extension.</summary>
    public static readonly Duration UndoWindow = Duration.FromSeconds(60);

    /// <summary>The largest transaction request body, in bytes.</summary>
    public const int MaxRequestBodyBytes = 8192;

    /// <summary>True when <paramref name="date"/> lies from <see cref="MinDate"/> to <paramref name="today"/> plus <see cref="MaxDaysAhead"/> days.</summary>
    public static bool DateAllowed(LocalDate date, LocalDate today) =>
        date >= MinDate && date <= today.PlusDays(MaxDaysAhead);
}
