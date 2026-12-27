using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Makes sure the space has its <see cref="AccountBook"/> row, for an account create and for a category delete
/// (issue #341; extracted in #460).
/// </summary>
internal static class AccountBooks
{
    private const string BookTenantIndex = "ux_account_books_tenant";

    /// <summary>
    /// A concurrent first insert may win: Postgres raises the 23505 on the unique index only after the winner commits,
    /// and EF's savepoint has rolled this insert back, so the tracker is cleared and the lock statement that follows
    /// finds the winner's row. Any other failure propagates.
    /// </summary>
    public static async Task EnsureAsync(LedgerDbContext db, TenantId tenantId, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (await db.AccountBooks.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        db.AccountBooks.Add(AccountBook.Open(tenantId, now));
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
