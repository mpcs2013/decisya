using System.Diagnostics;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Domain;
using Decisya.Modules.IdentityOps.Infrastructure;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.IdentityOps.Application;

/// <summary>
/// Resolves, or on the first request provisions, an identity's person id (issue #401, ADR-0028 decision 4).
/// Builds its own <see cref="IdentityOpsDbContext"/> under the scope it was given, on the IdentityOps
/// connection and role, and reads and writes through the ordinary tenant filter. Never <c>IgnoreQueryFilters</c>,
/// never an explicit transaction (an outer one would turn the re-read after a unique violation into
/// <c>25P02</c>), never raw ADO.NET.
/// </summary>
/// <remarks>
/// Why one re-read is enough (NFR-32 argument of the tenancy gate): Postgres raises <c>23505</c> only after the
/// competing transaction commits, so the re-read sees the winner's row. A re-read that finds nothing means the
/// identity's row is not visible under this scope, which can only be a link under another scope: refused.
/// The failure path logs nothing here: the exception handler logs it once, with the trace id.
/// </remarks>
internal sealed class PersonResolver(
    DbContextOptions<IdentityOpsDbContext> options,
    IClock clock,
    ILogger<PersonResolver> logger) : IPersonResolver
{
    /// <summary>The unique index on the identity: the one constraint this resolver races on.</summary>
    internal const string IdentityUniqueIndexName = "ux_identity_links_identity";

    public async Task<PersonResolution> ResolveOrProvisionAsync(
        TenantResolution scope, IdentitySubject subject, CancellationToken cancellationToken)
    {
        if (scope.Kind != TenantResolutionKind.Tenant)
        {
            throw new InvalidOperationException("A person resolution needs a scope of kind Tenant.");
        }

        using var activity = IdentityOpsTelemetry.StartSpan();

        try
        {
            var resolution = await ResolveCoreAsync(scope, subject, cancellationToken).ConfigureAwait(false);
            IdentityOpsTelemetry.SetResult(activity, ResultText(resolution.Status));
            return resolution;
        }
        catch (Exception ex) when (RecordFailure(activity, ex, cancellationToken))
        {
            // The filter never returns true: it only counts. The exception propagates unchanged.
            throw;
        }
    }

    private async Task<PersonResolution> ResolveCoreAsync(
        TenantResolution scope, IdentitySubject subject, CancellationToken cancellationToken)
    {
        var identityId = subject.Value;

        await using var db = new IdentityOpsDbContext(options, new ResolverScope(scope));

        var existing = await FindAsync(db, identityId, cancellationToken).ConfigureAwait(false);
        if (existing.IsInitialized)
        {
            return new PersonResolution(PersonResolutionStatus.Resolved, existing);
        }

        var person = PersonId.New();
        db.Links.Add(new IdentityLink(scope.TenantId, person, subject, clock.GetCurrentInstant()));

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (UniqueViolation.Is(ex, IdentityUniqueIndexName))
        {
            db.ChangeTracker.Clear();

            var winner = await FindAsync(db, identityId, cancellationToken).ConfigureAwait(false);
            if (winner.IsInitialized)
            {
                return new PersonResolution(PersonResolutionStatus.Resolved, winner);
            }

            IdentityOpsTelemetry.RecordRefused();
            IdentityOpsLog.PersonRefused(logger);
            return new PersonResolution(PersonResolutionStatus.Refused, default);
        }

        IdentityOpsTelemetry.RecordProvisioned();
        IdentityOpsLog.PersonProvisioned(logger);
        return new PersonResolution(PersonResolutionStatus.Provisioned, person);
    }

    /// <summary>The identity's person under the context's scope, or <c>default</c> when the filter leaves no row.</summary>
    private static Task<PersonId> FindAsync(IdentityOpsDbContext db, string identityId, CancellationToken cancellationToken) =>
        db.Links
            .AsNoTracking()
            .Where(l => l.IdentityId == identityId)
            .Select(l => l.PersonId)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Exception filter: counts the failure and returns <see langword="false"/>, so nothing is caught.</summary>
    private static bool RecordFailure(Activity? activity, Exception exception, CancellationToken cancellationToken)
    {
        IdentityOpsTelemetry.SetResult(activity, IdentityOpsTelemetry.ResultError);

        // A caller that went away (a cancellation while its token is cancelled) is not an identity_ops failure.
        if (!(exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
        {
            IdentityOpsTelemetry.RecordFailed();
        }

        return false;
    }

    private static string ResultText(PersonResolutionStatus status) => status switch
    {
        PersonResolutionStatus.Resolved => IdentityOpsTelemetry.ResultResolved,
        PersonResolutionStatus.Provisioned => IdentityOpsTelemetry.ResultProvisioned,
        _ => IdentityOpsTelemetry.ResultRefused,
    };
}
