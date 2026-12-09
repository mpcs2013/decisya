using System.Collections.Frozen;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.Modules.Tenancy.Application;

/// <summary>
/// The tenant ids no tenant or membership row may ever be created for (issue #401, S334-01; ADR-0028 decision
/// 4). The application owns the set and hands it to <c>AddTenancyModule</c>; Tenancy never learns where a
/// value comes from, so it references nothing new. A frozen set, registered as a singleton.
/// </summary>
internal sealed class ReservedTenantIds
{
    private readonly FrozenSet<TenantId> _ids;

    public ReservedTenantIds(IReadOnlyCollection<TenantId> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        foreach (var id in ids)
        {
            if (!id.IsInitialized)
            {
                throw new ArgumentException("A reserved tenant id must be an initialized TenantId.", nameof(ids));
            }
        }

        _ids = ids.ToFrozenSet();
    }

    public bool Contains(TenantId tenantId) => _ids.Contains(tenantId);
}
