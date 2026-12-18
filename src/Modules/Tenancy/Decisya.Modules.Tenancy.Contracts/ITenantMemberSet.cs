using Decisya.SharedKernel.Identity;

namespace Decisya.Modules.Tenancy.Contracts;

/// <summary>
/// The ambient tenant's current members (ADR-0028 decision 6; a building block for EP-04#5). Runs no query and
/// returns an empty set unless the ambient resolution is a tenant. Reads through the tenant filter only. A
/// database failure propagates. Registered scoped.
/// </summary>
public interface ITenantMemberSet
{
    /// <summary>The person ids of the ambient tenant's members; empty when there is no ambient tenant.</summary>
    Task<IReadOnlySet<PersonId>> GetCurrentAsync(CancellationToken cancellationToken = default);
}
