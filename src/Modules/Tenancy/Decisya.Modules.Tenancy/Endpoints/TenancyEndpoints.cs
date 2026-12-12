using Decisya.Modules.Tenancy.Contracts;
using Decisya.Modules.Tenancy.Domain;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.SharedKernel.Authorization;
using Decisya.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.Tenancy.Endpoints;

/// <summary>
/// <c>GET /api/tenancy/me</c> and <c>GET /api/tenancy/members</c> (issue #21, Stories 2 and 3;
/// G2). Exposed as <c>TenancyModule.MapTenancyEndpoints</c>. Neither endpoint is
/// <c>AllowAnonymous</c>, so the API's fallback authorization policy still applies; every
/// response carries <c>Cache-Control: no-store</c>.
/// </summary>
internal static class TenancyEndpoints
{
    public static IEndpointRouteBuilder Map(IEndpointRouteBuilder endpoints)
    {
        // ADR-0008 amendment 1: tenancy endpoints are deliberately not gated by a feature key.
        var group = endpoints.MapGroup("/api/tenancy").WithMetadata(new NoEntitlementRequiredAttribute());

        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context).ConfigureAwait(false);
        });

        group.MapGet("/me", GetMeAsync);
        group.MapGet("/members", GetMembersAsync).RequireAuthorization(TenancyPolicies.OwnerPolicyName);

        return endpoints;
    }

    /// <summary>
    /// Story 2: <c>None</c> gives <c>{}</c> (no "tenant" and no "membership" field, never every
    /// tenant's rows). <c>Tenant</c> gives the caller's own tenant and her own membership's
    /// role, read through the filter and matched to <see cref="ICurrentCaller.PersonId"/> (BOLA).
    /// </summary>
    private static async Task<Ok<TenancyMeResponse>> GetMeAsync(
        TenancyDbContext db,
        ICurrentTenant currentTenant,
        ICurrentCaller caller,
        CancellationToken cancellationToken)
    {
        if (currentTenant.Resolution.Kind != TenantResolutionKind.Tenant)
        {
            return TypedResults.Ok(new TenancyMeResponse(null, null));
        }

        var person = caller.PersonId;
        var ownRole = await db.Memberships
            .Where(m => m.PersonId == person)
            .Select(m => (TenantRole?)m.Role)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (ownRole is null)
        {
            // The membership gate already ensured a row exists before this handler runs.
            // A missing row here means the gate did not run (a wiring mistake) — fail closed,
            // never invent a tenant or a role from the claim alone (BOLA).
            return TypedResults.Ok(new TenancyMeResponse(null, null));
        }

        return TypedResults.Ok(new TenancyMeResponse(
            new TenantDto(currentTenant.Resolution.TenantId),
            new MembershipDto(ownRole.Value.ToString())));
    }

    /// <summary>Story 3: the <c>Tenancy.Owner</c> policy already refused anyone else. Ordered by <c>created_at</c>, then <c>person_id</c> (no paging in phase 0). Carries no id: the caller's own row is flagged.</summary>
    private static async Task<Ok<TenancyMembersResponse>> GetMembersAsync(
        TenancyDbContext db, ICurrentCaller caller, CancellationToken cancellationToken)
    {
        var person = caller.PersonId;
        var members = await db.Memberships
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.PersonId)
            .Select(m => new MemberDto(m.Role.ToString(), m.PersonId == person))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return TypedResults.Ok(new TenancyMembersResponse(members));
    }
}
