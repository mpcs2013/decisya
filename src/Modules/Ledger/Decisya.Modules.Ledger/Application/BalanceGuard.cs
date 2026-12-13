using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The range check every transaction write runs under the account's lock (issue #413, G2 "Range check on every
/// write"). It refuses a write that would take the account's balance, or any balance of its register, outside plus or
/// minus 2^53 - 1. Fast path: one statement sums the live magnitudes, and when the anchor, that sum and the written
/// amount fit together every value of the path fits. Exact path otherwise: the live rows are loaded in memory, the write
/// is applied and <see cref="BalanceImpact"/> walks the whole path.
/// </summary>
internal static class BalanceGuard
{
    /// <param name="db">The ledger context of the current tenant scope.</param>
    /// <param name="account">The account whose path is checked; its lock is held by the caller.</param>
    /// <param name="removeId">A live row the write removes from the path (a delete, the old row of an edit, a move's source), or null.</param>
    /// <param name="add">A row the write adds to the path (an add, an undo, the new row of an edit, a move's destination), or null.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    public static async Task<bool> AllowsAsync(
        LedgerDbContext db, Account account, Guid? removeId, PathItem? add, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(account);

        var accountId = account.Id;
        var sumOfMagnitudes = await db.Transactions
            .AsNoTracking()
            .Where(t => t.AccountId == accountId && t.DeletedAt == null)
            .SumAsync(t => (decimal)Math.Abs(t.AmountMinor), cancellationToken)
            .ConfigureAwait(false);

        if (BalanceImpact.FastPathHolds(account.OpeningBalanceMinor, sumOfMagnitudes, add?.AmountMinor ?? 0))
        {
            return true;
        }

        var live = await db.Transactions
            .AsNoTracking()
            .Where(t => t.AccountId == accountId && t.DeletedAt == null)
            .Select(t => new PathItem(t.OccurredOn, t.CreatedAt, t.Id, t.AmountMinor))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return BalanceImpact.PathInRange(account.OpeningBalanceMinor, account.OpeningDate, live, removeId, add);
    }
}
