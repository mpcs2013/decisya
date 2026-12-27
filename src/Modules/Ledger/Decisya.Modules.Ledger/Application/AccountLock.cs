using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Ledger.Application;

/// <summary>Which of the one or two requested accounts were locked.</summary>
internal readonly record struct AccountLocks(bool FirstLocked, bool SecondLocked);

/// <summary>
/// G3 M413-03; one of the module's two bulk update statements. Locks one account row of the ambient space until
/// commit or rollback: an UPDATE of <c>lock_version</c> through the tenant filter (a non-key update, so a
/// FOR NO KEY UPDATE row lock). Every write to a transaction row, and every write to an account row, happens
/// under this lock (G2 "Write serialization"). Kept free of any TenantId expression, so BulkTenantMoveRule never sees SetProperty next to one.
/// </summary>
internal static class AccountLock
{
    /// <summary>Returns 1 when the account is locked, 0 when it is missing or another space's.</summary>
    public static Task<int> TakeAsync(LedgerDbContext db, Guid accountId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.Accounts
            .Where(a => a.Id == accountId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(a => a.LockVersion, a => a.LockVersion + 1),
                cancellationToken);
    }

    /// <summary>
    /// Locks every account of the space, in the same ascending ordinal order as <see cref="TakeInOrderAsync"/>, one
    /// statement per row (issue #460, G2 "Concurrency"). The caller holds the account book, so no account can be
    /// created or deleted meanwhile. Returns the number of accounts locked.
    /// </summary>
    public static async Task<int> TakeAllInOrderAsync(LedgerDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var ids = await db.Accounts
            .AsNoTracking()
            .Select(a => a.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        ids.Sort(static (x, y) => string.CompareOrdinal(x.ToString("D"), y.ToString("D")));

        foreach (var id in ids)
        {
            if (await TakeAsync(db, id, cancellationToken).ConfigureAwait(false) != 1)
            {
                throw new InvalidOperationException("The account lock did not match exactly one row.");
            }
        }

        return ids.Count;
    }

    /// <summary>
    /// Locks one or two accounts, always in ascending order of <c>id.ToString("D")</c> (ordinal), which equals Postgres's
    /// uuid byte order, one statement per row (never one multi-row statement: its row order is not defined). When both
    /// ids are the same account it is locked once and both flags report that one result.
    /// </summary>
    public static async Task<AccountLocks> TakeInOrderAsync(
        LedgerDbContext db, Guid first, Guid? second, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (second is not { } other || other == first)
        {
            var only = await TakeAsync(db, first, cancellationToken).ConfigureAwait(false) == 1;
            return new AccountLocks(only, only);
        }

        var firstText = first.ToString("D");
        var secondText = other.ToString("D");

        bool firstLocked;
        bool secondLocked;
        if (string.CompareOrdinal(firstText, secondText) < 0)
        {
            firstLocked = await TakeAsync(db, first, cancellationToken).ConfigureAwait(false) == 1;
            secondLocked = await TakeAsync(db, other, cancellationToken).ConfigureAwait(false) == 1;
        }
        else
        {
            secondLocked = await TakeAsync(db, other, cancellationToken).ConfigureAwait(false) == 1;
            firstLocked = await TakeAsync(db, first, cancellationToken).ConfigureAwait(false) == 1;
        }

        return new AccountLocks(firstLocked, secondLocked);
    }
}
