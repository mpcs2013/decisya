using Decisya.Modules.Audit.Contracts;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Audit.Domain;

/// <summary>
/// One append-only audit record of a succeeded cross-tenant admin command (issue #24, G2).
/// <see cref="TenantId"/> is the command's target tenant and the actor has its own column
/// (G1 Q1). Immutable by construction: every property is get-only, there is no mutator and no
/// navigation, and the database role can only insert (ADR-0013).
/// </summary>
internal sealed class AuditRecord : ITenantScoped
{
    private AuditRecord()
    {
        // EF Core materialization constructor.
    }

    private AuditRecord(
        TenantId tenantId, AuditAction action, string? featureKey, PersonId actorPersonId, Instant occurredAt, string? traceId, Guid? subjectId)
    {
        Id = Guid.CreateVersion7();
        SubjectId = subjectId;
        TenantId = tenantId;
        OccurredAt = occurredAt;
        ActorPersonId = actorPersonId;
        Action = action;
        Outcome = AuditOutcome.Succeeded;
        FeatureKey = featureKey;
        TraceId = traceId;
    }

    public Guid Id { get; }

    public TenantId TenantId { get; }

    public Instant OccurredAt { get; }

    /// <summary>The person id (ADR-0028) of the caller who ran the command; never the identity id.</summary>
    public PersonId ActorPersonId { get; }

    public AuditAction Action { get; }

    public AuditOutcome Outcome { get; }

    public string? FeatureKey { get; }

    public string? TraceId { get; }

    /// <summary>The opaque id of the changed object (a ledger account's id); never a name, amount or other value (ADR-0013 amendment 1). Null for the Entitlements actions.</summary>
    public Guid? SubjectId { get; }

    public static AuditRecord Create(
        TenantId tenantId, AuditAction action, string? featureKey, PersonId actorPersonId, Instant occurredAt, string? traceId, Guid? subjectId = null) =>
        new(tenantId, action, featureKey, actorPersonId, occurredAt, traceId, subjectId);
}
