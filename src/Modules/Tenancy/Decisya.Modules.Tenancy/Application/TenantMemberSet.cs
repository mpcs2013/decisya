using System.Collections.Frozen;
using Decisya.Modules.Tenancy.Contracts;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Tenancy.Application;

/// <summary>
/// <see cref="ITenantMemberSet"/> (issue #402, ADR-0028 decision 6). Reads the ambient tenant's members through
/// <see cref="TenancyDbContext"/>'s tenant filter and runs no query unless the ambient resolution is
/// <c>Tenant</c>. The tenant is read at use time, never in the constructor (R16). Has no catch: a database
/// failure propagates. Never ignores the query filter.
/// </summary>
internal sealed class TenantMemberSet(TenancyDbContext db, ICurrentTenant tenant) : ITenantMemberSet
{
    public async Task<IReadOnlySet<PersonId>> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            return FrozenSet<PersonId>.Empty;
        }

        var persons = await db.Memberships
            .AsNoTracking()
            .Select(m => m.PersonId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return persons.ToFrozenSet();
    }
}
