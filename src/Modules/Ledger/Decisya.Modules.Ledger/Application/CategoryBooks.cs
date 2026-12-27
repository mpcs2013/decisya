using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>Makes sure the space has its category book row (issue #460), the <see cref="AccountBooks"/> pattern.</summary>
internal static class CategoryBooks
{
    private const string BookTenantIndex = "ux_category_books_tenant";

    /// <summary>
    /// Call first in a transaction: a concurrent winner's 23505 is rolled back to EF's savepoint and the tracker is
    /// cleared, so the lock statement that follows finds the winner's row. Any other failure propagates.
    /// </summary>
    public static async Task EnsureAsync(LedgerDbContext db, TenantId tenantId, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (await db.CategoryBooks.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        db.CategoryBooks.Add(CategoryBook.Open(tenantId, now));
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, BookTenantIndex))
        {
            db.ChangeTracker.Clear();
        }
    }
}
