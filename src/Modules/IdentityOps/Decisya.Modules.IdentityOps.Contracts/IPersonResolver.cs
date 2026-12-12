using Decisya.SharedKernel.Tenancy;

namespace Decisya.Modules.IdentityOps.Contracts;

/// <summary>
/// Resolves, or on the first request provisions, the person id of an authenticated identity (ADR-0028
/// decision 4; ADR-0012 point 6 extended to one write). Only <c>Decisya.Api.Authentication.CallerContextMiddleware</c>
/// calls it (rule R-P02).
/// </summary>
public interface IPersonResolver
{
    /// <summary>
    /// Reads the identity's link under the scope's tenant, or inserts one with a new person id. One unique
    /// violation on the identity index is caught by name and re-read once under the same scope. Any other
    /// failure propagates.
    /// </summary>
    /// <param name="scope">The scope to read and write under: a <see cref="TenantResolutionKind.Tenant"/> resolution.</param>
    /// <param name="subject">The validated identity.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <exception cref="InvalidOperationException"><paramref name="scope"/> is not a tenant resolution; thrown before any query.</exception>
    Task<PersonResolution> ResolveOrProvisionAsync(
        TenantResolution scope, IdentitySubject subject, CancellationToken cancellationToken);
}
