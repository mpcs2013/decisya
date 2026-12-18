using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>One live transaction as the balance path sees it: its place in the stable order and its signed amount.</summary>
internal readonly record struct PathItem(LocalDate OccurredOn, Instant CreatedAt, Guid Id, long AmountMinor);

/// <summary>
/// The range check of a write (issue #413, G2 "Range check on every write"). Every balance of an account's path,
/// the current balance included, must stay within plus or minus 2^53 - 1 so that ADR-0027's "out of range is a
/// defect" stays unreachable. Pure: the handler loads the account's live rows and passes them in.
/// </summary>
internal static class BalanceImpact
{
    /// <summary>True when <paramref name="value"/> is within plus or minus 2^53 - 1.</summary>
    public static bool InRange(long value) =>
        value is >= -TransactionLimits.MaxAmountMinor and <= TransactionLimits.MaxAmountMinor;

    /// <summary>
    /// The fast path: when the anchor's magnitude plus the sum of the live magnitudes plus the written magnitude fits,
    /// every value of the path fits (triangle inequality). <paramref name="sumOfMagnitudes"/> is a decimal so that
    /// the sum itself cannot overflow.
    /// </summary>
    public static bool FastPathHolds(long anchorMinor, decimal sumOfMagnitudes, long writtenMinor) =>
        (Math.Abs((decimal)anchorMinor) + sumOfMagnitudes + Math.Abs((decimal)writtenMinor)) <= TransactionLimits.MaxAmountMinor;

    /// <summary>
    /// The exact path: <paramref name="live"/> is the account's live rows in no particular order; one id is removed and one
    /// row added, the result is put in the stable order, and every balance of the path is checked.
    /// </summary>
    public static bool PathInRange(
        long anchorMinor, LocalDate? openingDate, IReadOnlyCollection<PathItem> live, Guid? removeId, PathItem? add)
    {
        ArgumentNullException.ThrowIfNull(live);

        var items = new List<PathItem>(live.Count + 1);
        foreach (var item in live)
        {
            if (removeId is not { } id || item.Id != id)
            {
                items.Add(item);
            }
        }

        if (add is { } added)
        {
            items.Add(added);
        }

        items.Sort(CompareStable);

        var ordered = new List<(LocalDate OccurredOn, long AmountMinor)>(items.Count);
        foreach (var item in items)
        {
            ordered.Add((item.OccurredOn, item.AmountMinor));
        }

        try
        {
            var path = BalancePath.Compute(anchorMinor, openingDate, ordered);
            foreach (var value in path)
            {
                if (!InRange(value))
                {
                    return false;
                }
            }

            return InRange(anchorMinor);
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>The stable order: date, creation instant, then the id's canonical text (equal to Postgres's uuid order).</summary>
    private static int CompareStable(PathItem left, PathItem right)
    {
        var byDate = left.OccurredOn.CompareTo(right.OccurredOn);
        if (byDate != 0)
        {
            return byDate;
        }

        var byCreated = left.CreatedAt.CompareTo(right.CreatedAt);
        return byCreated != 0
            ? byCreated
            : string.CompareOrdinal(left.Id.ToString("D"), right.Id.ToString("D"));
    }
}
