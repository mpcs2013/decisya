using Decisya.SharedKernel.Tenancy;

namespace Decisya.Modules.IdentityOps.Infrastructure;

/// <summary>
/// The ambient tenant of one resolution's own context: the scope the caller passed in. It only stores the
/// value; nothing here mints a <see cref="TenantResolution"/>. The module has no request-scoped
/// <see cref="ICurrentTenant"/> of its own (its context is not registered in DI), so no IdentityOps code can
/// open it under the ambient tenant.
/// </summary>
internal sealed class ResolverScope(TenantResolution resolution) : ICurrentTenant
{
    public TenantResolution Resolution { get; } = resolution;
}
