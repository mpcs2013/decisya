using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Lock class 0 (issue #460, G2 "Concurrency"): the space's category book, taken by every category-side write before
/// any count or other row. The tenant filter limits the statement to the space's own row. Kept in its own method with
/// no TenantId expression, so BulkTenantMoveRule never sees SetProperty next to one.
/// </summary>
internal static class CategoryBookLock
{
    /// <summary>Returns the number of rows locked: 1 when the space has a book, 0 when it never held a category.</summary>
    public static Task<int> TakeAsync(LedgerDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return db.CategoryBooks.ExecuteUpdateAsync(
            setters => setters.SetProperty(book => book.LockVersion, book => book.LockVersion + 1),
            cancellationToken);
    }
}
