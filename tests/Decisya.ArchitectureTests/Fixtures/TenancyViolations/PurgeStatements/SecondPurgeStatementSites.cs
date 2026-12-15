using Microsoft.EntityFrameworkCore;

namespace Decisya.ArchitectureTests.Fixtures.TenancyViolations.PurgeStatements;

/// <summary>
/// #413 R-413-1 red fixture: two bulk-delete call sites, so the module has more than the one permitted purge. The first
/// stands for the permitted purge, the second is the bypass the rule must find.
/// </summary>
public static class TwoDeleteSites
{
    public static Task<int> PurgeAsync(IQueryable<ScopedProbe> probes) => probes.ExecuteDeleteAsync();

    public static Task<int> SecondBulkDeleteAsync(IQueryable<ScopedProbe> probes) => probes.ExecuteDeleteAsync();
}
