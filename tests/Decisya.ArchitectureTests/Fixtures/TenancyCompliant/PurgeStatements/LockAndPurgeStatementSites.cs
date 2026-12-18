using Microsoft.EntityFrameworkCore;

namespace Decisya.ArchitectureTests.Fixtures.TenancyCompliant.PurgeStatements;

/// <summary>
/// #413 R-413-1 green fixture: two bulk-update sites (the two row locks) and exactly one bulk-delete site (the purge),
/// the shape of the Ledger module. The setter targets an ordinary column, never <c>TenantId</c>.
/// </summary>
public static class LockAndPurgeStatementSites
{
    public static Task<int> BookLockAsync(IQueryable<ScopedEntity> entities) =>
        entities.ExecuteUpdateAsync(s => s.SetProperty(e => e.Name, "locked"));

    public static Task<int> AccountLockAsync(IQueryable<ScopedEntity> entities) =>
        entities.ExecuteUpdateAsync(s => s.SetProperty(e => e.Name, "locked"));

    public static Task<int> PurgeAsync(IQueryable<ScopedEntity> entities) => entities.ExecuteDeleteAsync();
}
