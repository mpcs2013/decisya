using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// One row per space: the lock that serializes every category-side write (lock class 0) and the state of the starter
/// offer (issue #460, G2 Q3). <see cref="LockVersion"/> is incremented only by <c>CategoryBookLock</c>. A missing row
/// means the offer is pending: every category create ensures the row first.
/// </summary>
internal sealed class CategoryBook : ITenantScoped
{
    private CategoryBook()
    {
        // EF Core materialization constructor.
    }

    private CategoryBook(TenantId tenantId, Instant now)
    {
        Id = Guid.CreateVersion7();
        TenantId = tenantId;
        StarterOffer = StarterOffer.Pending;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; }

    public long LockVersion { get; private set; }

    public StarterOffer StarterOffer { get; private set; }

    public Instant CreatedAt { get; private set; }

    public static CategoryBook Open(TenantId tenantId, Instant now) => new(tenantId, now);

    /// <summary>The first category a space holds withdraws the pending offer.</summary>
    /// <exception cref="InvalidOperationException">The offer is not pending.</exception>
    public void Withdraw()
    {
        if (StarterOffer != StarterOffer.Pending)
        {
            throw new InvalidOperationException("Only a pending starter offer can be withdrawn.");
        }

        StarterOffer = StarterOffer.Withdrawn;
    }

    /// <summary>The owner accepted the pending offer (issue #462). Final.</summary>
    /// <exception cref="InvalidOperationException">The offer is not pending.</exception>
    public void Accept()
    {
        if (StarterOffer != StarterOffer.Pending)
        {
            throw new InvalidOperationException("Only a pending starter offer can be accepted.");
        }

        StarterOffer = StarterOffer.Accepted;
    }

    /// <summary>The owner declined the pending offer (issue #462). Final.</summary>
    /// <exception cref="InvalidOperationException">The offer is not pending.</exception>
    public void Decline()
    {
        if (StarterOffer != StarterOffer.Pending)
        {
            throw new InvalidOperationException("Only a pending starter offer can be declined.");
        }

        StarterOffer = StarterOffer.Declined;
    }
}
