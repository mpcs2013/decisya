using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Finds or creates the payee of a transaction (issue #413, G1 Story 7 "the payee race"). The name matches exactly and
/// case-sensitively within the space. A concurrent add of the same name raises 23505 on <c>ux_payees_tenant_name</c>
/// only after the winner commits; EF's savepoint has rolled the insert back, so only that one <see cref="Payee"/>
/// entry is detached (never <c>ChangeTracker.Clear()</c>, which would drop the tracked transaction) and the lookup
/// then finds the winner. Any other failure propagates. Must be called with no unrelated pending change in the tracker.
/// </summary>
internal static class PayeeBook
{
    private const string TenantNameIndex = "ux_payees_tenant_name";

    public static async Task<Guid> ResolveAsync(
        LedgerDbContext db, TenantId tenantId, PayeeName name, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        var existing = await FindAsync(db, name, cancellationToken).ConfigureAwait(false);
        if (existing is { } found)
        {
            return found;
        }

        var payee = Payee.Create(tenantId, name, now);
        db.Payees.Add(payee);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return payee.Id;
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, TenantNameIndex))
        {
            db.Entry(payee).State = EntityState.Detached;

            var winner = await FindAsync(db, name, cancellationToken).ConfigureAwait(false);
            return winner ?? throw new InvalidOperationException("The payee race left no payee.");
        }
    }

    private static Task<Guid?> FindAsync(LedgerDbContext db, PayeeName name, CancellationToken cancellationToken)
    {
        var text = name.Value;
        return db.Payees
            .AsNoTracking()
            .Where(p => p.Name == text)
            .Select(p => (Guid?)p.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
