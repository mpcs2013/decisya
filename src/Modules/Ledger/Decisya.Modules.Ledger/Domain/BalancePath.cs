using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The balance after each transaction under the opening-anchor rule (issue #413, G1 A1; G2 "Balance"). Pure, with
/// checked arithmetic: an overflow throws <see cref="OverflowException"/>. A transaction counts when the account has no
/// opening date or it is dated on or after it; an earlier one is history. For a counting item the balance after it is
/// the anchor plus the counting amounts up to and including it; for a history item it is the anchor minus the amounts
/// of the history items after it in the stable order.
/// </summary>
internal static class BalancePath
{
    /// <summary>True when the transaction dated <paramref name="occurredOn"/> is in the current balance of an account with <paramref name="openingDate"/>.</summary>
    public static bool Counts(LocalDate? openingDate, LocalDate occurredOn) =>
        openingDate is not { } opening || occurredOn >= opening;

    /// <summary>
    /// The balance after each item, in the order given (the stable order: date, creation instant, id, ascending).
    /// </summary>
    public static long[] Compute(long anchorMinor, LocalDate? openingDate, IReadOnlyList<(LocalDate OccurredOn, long AmountMinor)> ordered)
    {
        ArgumentNullException.ThrowIfNull(ordered);

        checked
        {
            long historyTotal = 0;
            foreach (var item in ordered)
            {
                if (!Counts(openingDate, item.OccurredOn))
                {
                    historyTotal += item.AmountMinor;
                }
            }

            var result = new long[ordered.Count];
            var remainingHistory = historyTotal;
            long counted = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                if (Counts(openingDate, ordered[i].OccurredOn))
                {
                    counted += ordered[i].AmountMinor;
                    result[i] = anchorMinor + counted;
                }
                else
                {
                    remainingHistory -= ordered[i].AmountMinor;
                    result[i] = anchorMinor - remainingHistory;
                }
            }

            return result;
        }
    }

    /// <summary>
    /// The balance after each item of one register page, newest first. <paramref name="countingNet"/> is the sum of
    /// every counting amount of the account, <paramref name="countingNewer"/> and <paramref name="historyNewer"/> the sums of
    /// the counting and the history amounts on the earlier pages (newer than the whole page). The values equal
    /// <see cref="Compute"/> over the whole account.
    /// </summary>
    public static long[] ForPage(
        long anchorMinor,
        LocalDate? openingDate,
        long countingNet,
        long countingNewer,
        long historyNewer,
        IReadOnlyList<(LocalDate OccurredOn, long AmountMinor)> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);

        checked
        {
            var result = new long[newestFirst.Count];
            var countingAbove = countingNewer;
            var historyAbove = historyNewer;
            for (var i = 0; i < newestFirst.Count; i++)
            {
                if (Counts(openingDate, newestFirst[i].OccurredOn))
                {
                    result[i] = anchorMinor + countingNet - countingAbove;
                    countingAbove += newestFirst[i].AmountMinor;
                }
                else
                {
                    result[i] = anchorMinor - historyAbove;
                    historyAbove += newestFirst[i].AmountMinor;
                }
            }

            return result;
        }
    }
}
