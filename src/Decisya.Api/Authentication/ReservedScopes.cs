using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.Api.Authentication;

/// <summary>
/// The tenant ids no tenant or membership may ever carry (issue #401, ADR-0028; G3 S334-01). The Api
/// owns the value and hands it to Tenancy as a parameter, so Tenancy references nothing new and the
/// Api's references to <c>IdentityOps.Contracts</c> stay inside <c>Decisya.Api.Authentication</c>.
/// </summary>
internal static class ReservedScopes
{
    public static IReadOnlyCollection<TenantId> TenantIds { get; } = [IdentityOpsScopes.Platform];
}
