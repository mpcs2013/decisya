using Decisya.SharedKernel.Observability;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// A payee of a space, created on first use (issue #413, G1 Q1 B; G2 "Payee"). The name is stored exactly as typed
/// after trimming; the match is exact and case-sensitive. Never updated or deleted in this issue (Q-5 A).
/// </summary>
internal sealed class Payee : ITenantScoped
{
    private Payee()
    {
        // EF Core materialization constructor.
    }

    private Payee(TenantId tenantId, PayeeName name, Instant now)
    {
        Id = Guid.CreateVersion7();
        TenantId = tenantId;
        Name = name.Value;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; }

    [Sensitive]
    public string Name { get; private set; } = string.Empty;

    /// <summary>The payee filter's match column (issues #477, #478), computed by the database from <see cref="Name"/>; never written here.</summary>
    [Sensitive]
    public string SearchKey { get; private set; } = string.Empty;

    public Instant CreatedAt { get; private set; }

    /// <exception cref="ArgumentException">The name is not initialized.</exception>
    public static Payee Create(TenantId tenantId, PayeeName name, Instant now)
    {
        if (name.Value is null)
        {
            throw new ArgumentException("The payee name is not initialized.", nameof(name));
        }

        return new Payee(tenantId, name, now);
    }
}
