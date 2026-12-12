using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.Api.Authentication;

/// <summary>
/// The production, request-scoped <see cref="ICurrentTenant"/> and <see cref="ICurrentCaller"/>
/// (issue #21, G2 D5; G3 G4-21-01, closes #22 B-1). Registered exactly once, as
/// <c>AddScoped&lt;RequestCaller&gt;()</c>; both interfaces are forwarded to the very same
/// scoped instance (<c>DecisyaApiAuthenticationExtensions.AddDecisyaApiAuthentication</c>), so a
/// request's tenant and caller can never diverge from one another mid-request. Populated
/// exactly once per request or job, by <see cref="CallerContextMiddleware"/>, from the
/// validated principal's own claims.
/// </summary>
internal sealed class RequestCaller : ICurrentTenant, ICurrentCaller
{
    private bool _isSet;
    private PersonId? _person;

    /// <summary>
    /// Before <see cref="Set"/> runs, this is <c>default(TenantResolution)</c> —
    /// <see cref="TenantResolution.Invalid"/> — the same fail-closed default
    /// <see cref="ICurrentTenant"/> documents: a query that somehow reaches
    /// <c>TenantDbContext</c> before the caller-context middleware has run fails closed
    /// instead of quietly behaving like "no tenant" or a specific tenant.
    /// </summary>
    public TenantResolution Resolution { get; private set; }

    /// <summary>
    /// False before <see cref="Set"/> runs (and never throws), then exactly what <see cref="Set"/>
    /// assigned: the validated role <b>and</b> a tenant-less resolution (issue #25, G3 G4-25-01).
    /// Assigned nowhere else. Authorization code combines it with
    /// <c>Resolution.Kind == None</c> and never reads it alone.
    /// </summary>
    public bool IsPlatformAdmin { get; private set; }

    /// <summary>
    /// False before <see cref="Set"/> runs, then the validated token's MFA proof (exactly one string
    /// <c>acr</c> claim equal to "2", issue #121). Deliberately not on <see cref="ICurrentCaller"/>:
    /// only <see cref="AdminMfaAuthorizationHandler"/> reads it, and it says nothing about the role.
    /// </summary>
    public bool HasMfaLevel { get; private set; }

    /// <summary>
    /// The resolved person (ADR-0028 decision 4).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// No person was set: <see cref="Set"/> has not run, or this caller has none (a tenant-less
    /// caller that is not a platform admin, or a message scope before #402).
    /// </exception>
    public PersonId PersonId => _person ?? throw new InvalidOperationException(
        "No person is resolved for this caller.");

    /// <summary>
    /// The person as set, or <c>null</c>; never throws. For the envelope middleware's comparison
    /// only (#402). Like every other getter it must not be read at construction time (R16).
    /// </summary>
    internal PersonId? ResolvedPerson => _person;

    /// <summary>
    /// Populates the current tenant and caller, exactly once per request or job.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Set"/> was already called once on this instance — including a second call
    /// with identical values (G3 G4-21-01, T-02): the current tenant and caller must be
    /// resolved exactly once, never re-resolved mid-request.
    /// </exception>
    internal void Set(
        TenantResolution resolution,
        PersonId? person,
        bool isPlatformAdmin,
        bool hasMfaLevel = false)
    {
        // Preconditions (ADR-0028 decision 4), each checked before the once-only check.
        if (resolution.Kind == TenantResolutionKind.Invalid)
        {
            throw new ArgumentException("An invalid tenant resolution cannot be set.", nameof(resolution));
        }

        if (person is { } p && !p.IsInitialized)
        {
            throw new ArgumentException("The person id must be initialized.", nameof(person));
        }

        var personRequired = resolution.Kind == TenantResolutionKind.Tenant
            || (resolution.Kind == TenantResolutionKind.None && isPlatformAdmin);
        if (personRequired && person is null)
        {
            throw new ArgumentException(
                "A tenant caller or a platform admin requires a person.", nameof(person));
        }

        if (resolution.Kind == TenantResolutionKind.None && !isPlatformAdmin && person is not null)
        {
            throw new ArgumentException(
                "A tenant-less caller that is not a platform admin has no person.", nameof(person));
        }

        if (_isSet)
        {
            throw new InvalidOperationException(
                "RequestCaller.Set was already called for this request or job; the current " +
                "tenant and caller must be resolved exactly once.");
        }

        Resolution = resolution;
        _person = person;

        // The setter repeats the "no tenant" half itself, so the fact can never be true for a
        // tenant caller, whatever its one caller passes.
        IsPlatformAdmin = isPlatformAdmin && resolution.Kind == TenantResolutionKind.None;
        HasMfaLevel = hasMfaLevel;
        _isSet = true;
    }
}
