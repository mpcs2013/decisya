using Decisya.Modules.IdentityOps.Contracts;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Observability;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.IdentityOps.Domain;

/// <summary>
/// The one link between an identity-service subject and a person id (ADR-0028). It holds exactly these five
/// values and nothing else: no email, name or other personal value. <see cref="TenantId"/> is the scope the
/// link was created under (a tenant's id, or <see cref="IdentityOpsScopes.Platform"/> for a platform admin).
/// Immutable: every property is get-only, and the database role can only select and insert.
/// </summary>
internal sealed class IdentityLink : ITenantScoped
{
    private IdentityLink()
    {
        // EF Core materialization constructor.
    }

    public IdentityLink(TenantId tenantId, PersonId personId, IdentitySubject identity, Instant now)
    {
        TenantId = tenantId;
        PersonId = personId;
        IdentityId = identity.Value;
        CreatedAt = now;
        LinkedAt = now;
    }

    public TenantId TenantId { get; }

    public PersonId PersonId { get; }

    /// <summary>The identity service's <c>sub</c>. Pseudonymous personal data: masked if ever rendered.</summary>
    [Sensitive]
    public string IdentityId { get; } = string.Empty;

    public Instant CreatedAt { get; }

    public Instant LinkedAt { get; }
}
