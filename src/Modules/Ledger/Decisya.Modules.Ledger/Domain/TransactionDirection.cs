using Decisya.Modules.Ledger.Contracts;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>The direction of a transaction (issue #413): income is stored positive, spending negative.</summary>
internal enum TransactionDirection
{
    Income = 1,
    Spending = 2,
}

internal static class TransactionDirectionText
{
    /// <summary>Parses exactly <c>income</c> or <c>spending</c> (ordinal).</summary>
    public static bool TryParse(string? text, out TransactionDirection direction)
    {
        if (string.Equals(text, TransactionDirections.Income, StringComparison.Ordinal))
        {
            direction = TransactionDirection.Income;
            return true;
        }

        if (string.Equals(text, TransactionDirections.Spending, StringComparison.Ordinal))
        {
            direction = TransactionDirection.Spending;
            return true;
        }

        direction = default;
        return false;
    }

    /// <summary>The signed stored amount of an absolute amount in minor units.</summary>
    public static long Signed(TransactionDirection direction, long absoluteMinor) =>
        direction == TransactionDirection.Income ? absoluteMinor : -absoluteMinor;

    /// <summary>The wire text of a signed stored amount's direction.</summary>
    public static string ToWire(long signedMinor) =>
        signedMinor >= 0 ? TransactionDirections.Income : TransactionDirections.Spending;
}
