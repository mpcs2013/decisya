// #20 (0.08): JWT bearer validation, the fallback authorization policy, generic exception
// handling in every environment, and the first endpoint (GET /api/whoami). Since #164 the
// validation is Ostium.Authentication.Jwt's; Program.cs calls Decisya's AddDecisyaApiAuthentication
// and Ostium's UseNoStoreResponses, and never references JwtBearer or Microsoft.IdentityModel
// types directly (NetArchTest boundary rule).
// #21 (0.09): the Tenancy module, the request-scoped caller context and its membership gate,
// and the concurrency-conflict exception handler. Program.cs still calls only entry points:
// AddDecisyaApiAuthentication (which calls Ostium.Authentication.Jwt's AddApiAuthentication,
// #164), AddTenancyModule, UseCallerContext, UseTenancyMembership,
// MapTenancyEndpoints.
using Decisya.Api.Authentication;
using Decisya.Api.Authorization;
using Decisya.Api.Capabilities;
using Decisya.Api.Configuration;
using Decisya.Api.Errors;
using Decisya.Api.Messaging;
using Decisya.Api.OpenApi;
using Decisya.Modules.Admin;
using Decisya.Modules.Audit;
using Decisya.Modules.Entitlements;
using Decisya.Modules.IdentityOps;
using Decisya.Modules.Ledger;
using Decisya.Modules.Tenancy;
using Decisya.SharedKernel.Identity;
using Ostium.Authentication.Jwt;

// #120: the Compose healthcheck runs this binary with --health-probe (no shell in the image).
HealthProbe.ExitIfRequested(args);

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// G2 (#21): registered before AddProblemDetails() so a DbUpdateConcurrencyException is always
// reported as the generic 404 this handler writes, never the host's own fallback ProblemDetails
// behaviour.
builder.Services.AddExceptionHandler<ConcurrencyConflictExceptionHandler>();
builder.Services.AddProblemDetails();

// #374 (G3 M-6): the Wolverine log floor goes in before Ostium's 0.6.x block. The block adds its level-None
// rules for JwtBearer and IdentityModel per provider name only for the providers present when it runs, and
// the floor names Console and OpenTelemetry. AddDecisyaMessaging registers it again as a no-op.
builder.AddDecisyaMessagingLogFloor();

builder.AddDecisyaApiAuthentication();

// #231 (ADR-0024): Wolverine as an in-process mediator with the envelope-tenant pipeline; after authentication, once, no handler lists yet.
// The log floor it registers is already in place from above (TryAddEnumerable keeps the earlier position).
builder.AddDecisyaMessaging();

// #401 (ADR-0028): the reserved scopes go to Tenancy as a parameter; IdentityOps owns the identity link.
builder.Services.AddTenancyModule(builder.Configuration.GetConnectionString("tenancy")!, ReservedScopes.TenantIds);
builder.Services.AddIdentityOpsModule(builder.Configuration.GetConnectionString("identity_ops")!);

// #401 (ADR-0028 decision 1, R-P12): no person id ever crosses the HTTP boundary.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new PersonIdRefusingJsonConverter()));
builder.Services.AddAuditModule();
builder.Services.AddEntitlementsModule(builder.Configuration.GetConnectionString("entitlements")!);
builder.Services.AddLedgerOpeningDateOptions();
builder.Services.AddLedgerUndoOptions();
builder.Services.AddLedgerModule(
    builder.Configuration.GetConnectionString("ledger")!,
    LedgerOpeningDateOptionsExtensions.MaxDaysAheadFrom,
    LedgerUndoOptionsExtensions.MaxExtensionsFrom);
builder.Services.AddEntitlementPolicies();
builder.Services.AddLedgerOpenApi();
builder.Services.AddAdminModule();

// G3 G4-21-01 (closes #22 B-1): DI scope validation in every environment, not just
// Development, so a singleton that captures a scoped service (ICurrentTenant, ICurrentCaller,
// TenancyDbContext) fails the build instead of silently sharing one tenant's data across
// concurrent requests.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

var app = builder.Build();

// G2 middleware order: UseExceptionHandler first, in every environment (Story 4; the second
// layer behind #19's G4-19-02), then authentication, then the caller context (#21; a malformed
// tenant_id or an untrustworthy identity is rejected here, before routing), then routing
// (explicit, so that rejection runs before endpoint selection), then the Tenancy membership
// gate (JIT provisioning; fail-closed for every endpoint that has not opted out), then
// authorization.
// #25 (0.13): UseNoStoreResponses goes before everything, so every response carries
// Cache-Control: no-store, including the 401 challenge and the exception handler's 500.
// #120: forwarded headers first, trusted from Caddy's address only, so everything below sees
// the real client address and scheme.
app.UseDecisyaForwardedHeaders();
app.UseNoStoreResponses();
app.UseExceptionHandler();

app.UseAuthentication();
app.UseCallerContext();
app.UseRouting();
app.UseTenancyMembership();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapWhoAmI();
app.MapTenancyEndpoints();
app.MapLedgerEndpoints();

// #26 (0.14): the capability manifest (ADR-0008 amendment 1). Fallback policy, membership gate.
app.MapCapabilities();

// G3 G4-25-02: the policy (Admin.PlatformAdmin) is on this group inside MapAdminEndpoints, and the
// membership opt-out goes on the same group here, so the two stay coupled: a tenant caller's 403
// runs no database command, and no tenant-data route carries the skip without an admin-only policy.
// #121 G4-121-01: the second policy (Api.AdminMfa, the access token proves MFA) goes on the same group;
// AdminMfaCouplingTests fails if any /api/admin endpoint carries one policy without the other.
app.MapAdminEndpoints().SkipTenantMembership().RequireAdminMfa();

app.Run();
