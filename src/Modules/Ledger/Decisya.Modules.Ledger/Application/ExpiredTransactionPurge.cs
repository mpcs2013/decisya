using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// G3 M413-02; the module's only <c>ExecuteDelete</c> site. Removes one account's deleted rows whose undo deadline has
/// passed (G2 "Expired deletions"), inside the next successful write to that account, in the same database transaction,
/// under the account's lock and before the write's own checks. The tenant filter applies to the statement. A bulk
/// delete never raises a concurrency exception, so two purges of the same rows cannot turn into a 404. No reader
/// depends on it: every read already excludes an expired row by predicate.
/// </summary>
internal static class ExpiredTransactionPurge
{
    /// <summary>Returns the number of rows removed.</summary>
    public static Task<int> RunAsync(LedgerDbContext db, Guid accountId, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.Transactions
            .Where(t => t.AccountId == accountId && t.DeletedAt != null && t.UndoUntil <= now)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
