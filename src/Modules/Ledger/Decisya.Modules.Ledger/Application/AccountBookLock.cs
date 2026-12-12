using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// G3 M341-02, M393-03: the only bulk statement in the module. The tenant filter limits it to the space's own row,
/// and the UPDATE holds that row's lock until commit or rollback, so a second create or delete in the same space
/// waits here. Kept in its own method with no TenantId expression, so BulkTenantMoveRule never sees SetProperty next to one.
/// </summary>
internal static class AccountBookLock
{
    /// <summary>Returns the number of rows locked: 1 when the space has a book, 0 when it never held an account.</summary>
    public static Task<int> TakeAsync(LedgerDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.AccountBooks.ExecuteUpdateAsync(
            setters => setters.SetProperty(book => book.LockVersion, book => book.LockVersion + 1),
            cancellationToken);
    }
}
