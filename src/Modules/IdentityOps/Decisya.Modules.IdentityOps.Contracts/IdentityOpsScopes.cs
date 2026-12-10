using Decisya.SharedKernel.Tenancy;

namespace Decisya.Modules.IdentityOps.Contracts;

/// <summary>
/// The reserved identity-link scope of platform admins (ADR-0028 decision 4): an admin has no tenant, so
/// the link is stored under this fixed id, which is never a real tenant. The value is a random version-4
/// GUID, kept in this file and in its pin test only, and never quoted anywhere else. It never changes once
/// any link row exists: a change would orphan every platform admin's link.
/// </summary>
public static class IdentityOpsScopes
{
    private static readonly TenantId PlatformScope = TenantId.From(new Guid("c73b285b-365c-4aba-b486-59f70ab86cd2"));

    /// <summary>
    /// The platform scope. A get-only property, not a field, so the IL method-reference scan sees every
    /// reader (rule R-P11).
    /// </summary>
    public static TenantId Platform => PlatformScope;
}
