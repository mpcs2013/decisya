using Decisya.Api.Authorization;
using Decisya.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// ADR-0008 amendment 1 / #26 G2 D3: every <c>/api</c> endpoint of the real host is either gated by
/// an entitlement policy or carries <see cref="NoEntitlementRequiredAttribute"/>. Since #341 the ledger
/// group is gated by the <c>Entitlement:ledger.transactions</c> policy; every other endpoint carries the
/// marker, and the marked set is exactly the seven endpoints of D3.
/// </summary>
[Trait("Category", "Unit")]
public class EntitlementMarkerTests : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose()
    {
        _issuer.Dispose();
        GC.SuppressFinalize(this);
    }

    private const string Trial = "/api/admin/tenants/{tenantId}/trial";
    private const string Override = "/api/admin/tenants/{tenantId}/overrides/{featureKey}";

    // #477: the one ledger read that is a POST, so that its filters never travel in a URL (NFR-107).
    private const string ReadByPost = "POST /api/ledger/transactions/search";

    [Fact]
    public async Task The_marked_set_is_exactly_the_seven_api_endpoints()
    {
        var endpoints = await ApiEndpointsAsync();

        endpoints.Where(endpoint => endpoint.Metadata.OfType<NoEntitlementRequiredAttribute>().Any())
            .Select(Describe)
            .Should().BeEquivalentTo(
            [
                "GET /api/whoami",
                "GET /api/tenancy/me",
                "GET /api/tenancy/members",
                $"POST {Trial}",
                $"PUT {Override}",
                $"DELETE {Override}",
                "GET /api/capabilities",
            ]);
    }

    [Fact]
    public async Task Every_api_endpoint_carries_the_marker_or_an_entitlement_policy_and_none_is_anonymous()
    {
        var endpoints = await ApiEndpointsAsync();

        endpoints.Should().NotBeEmpty();
        foreach (var endpoint in endpoints)
        {
            var description = Describe(endpoint);
            endpoint.Metadata.OfType<IAllowAnonymous>().Should().BeEmpty(description);

            // #341 G2 D4: the ledger group is gated by an Entitlement:<key> policy; every other endpoint carries the marker.
            var hasMarker = endpoint.Metadata.OfType<NoEntitlementRequiredAttribute>().Any();
            var hasEntitlementPolicy = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Any(data => data.Policy?.StartsWith("Entitlement:", StringComparison.Ordinal) == true);
            (hasMarker || hasEntitlementPolicy).Should().BeTrue(
                $"{description} must carry NoEntitlementRequiredAttribute or an Entitlement:<key> policy");
        }
    }

    [Fact]
    public async Task Api_capabilities_uses_the_fallback_policy_and_the_membership_gate()
    {
        var endpoints = await ApiEndpointsAsync();

        var capabilities = endpoints.Single(endpoint => endpoint.RoutePattern.RawText == "/api/capabilities");

        // No RequireAuthorization(): that would replace the fallback policy (which requires sub).
        capabilities.Metadata.GetOrderedMetadata<IAuthorizeData>().Should().BeEmpty();
        capabilities.Metadata.Any(metadata => metadata.GetType().Name == "SkipTenantMembershipMetadata")
            .Should().BeFalse("the membership gate must run for tenant callers");
    }

    // ---- G6-341-03: M341-01 (c) and R-L13 ----

    /// <summary>
    /// M341-01 (c): a group policy replaces the fallback's requirements, so the combined policy of every ledger
    /// endpoint must hold every requirement type, every claim requirement and every scheme of the live fallback,
    /// read at run time from <see cref="IAuthorizationPolicyProvider.GetFallbackPolicyAsync"/>, plus the
    /// entitlement requirement. Removing the <c>Combine</c> in <c>AddEntitlementPolicies</c> drops the schemes.
    /// </summary>
    [Fact]
    public async Task Every_ledger_endpoints_combined_policy_holds_the_live_fallback_policy_and_the_entitlement_requirement()
    {
        var (fallback, resolved) = await ServicesAsync("/api/ledger");

        fallback.AuthenticationSchemes.Should().NotBeEmpty("the live fallback names its scheme, so a dropped Combine is visible here");
        resolved.Should().HaveCount(32, "the thirty-two ledger operations (seven for accounts, ten for transactions, nine for categories, two for the starter set, four for favourites)");
        foreach (var (endpoint, combined) in resolved)
        {
            combined.Should().NotBeNull(Describe(endpoint));
            AssertHoldsFallback(combined!, fallback, requireSchemes: true, Describe(endpoint));
            combined!.Requirements.OfType<EntitlementRequirement>().Should().ContainSingle(Describe(endpoint));
        }
    }

    /// <summary>
    /// The same check for <c>Api.AdminMfa</c> (its policy copies the fallback's requirements by hand): the combined
    /// policy of every admin endpoint holds every requirement type and claim of the live fallback plus the MFA requirement.
    /// The hand-built policies name no scheme, so the Bearer scheme reaches them as the one default scheme
    /// (<c>AuthenticationSchemeSetTests</c>); the schemes are therefore not required here, but none may differ from the fallback's.
    /// </summary>
    [Fact]
    public async Task Every_admin_endpoints_combined_policy_holds_the_live_fallback_policy_and_the_MFA_requirement()
    {
        var (fallback, resolved) = await ServicesAsync("/api/admin");

        resolved.Should().NotBeEmpty();
        foreach (var (endpoint, combined) in resolved)
        {
            combined.Should().NotBeNull(Describe(endpoint));
            AssertHoldsFallback(combined!, fallback, requireSchemes: false, Describe(endpoint));
            combined!.Requirements.OfType<Decisya.Api.Authentication.AdminMfaRequirement>().Should().ContainSingle(Describe(endpoint));
        }
    }

    [Fact]
    public async Task Every_ledger_account_write_carries_the_owner_policy_no_transaction_write_does_and_no_ledger_GET_does()
    {
        var (_, resolved) = await ServicesAsync("/api/ledger");
        var endpoints = resolved.Select(r => r.Endpoint).ToList();

        endpoints.Should().HaveCount(32);
        var readsByPost = 0;
        var favouriteWrites = 0;
        var starterSetAnswers = 0;
        var accountWrites = 0;
        var transactionWrites = 0;
        var categoryOwnerWrites = 0;
        var categoryMemberWrites = 0;
        var reads = 0;
        foreach (var endpoint in endpoints)
        {
            var method = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single();
            endpoint.Metadata.Any(m => m.GetType().Name == "SkipTenantMembershipMetadata")
                .Should().BeFalse($"{Describe(endpoint)}: the membership gate runs for every ledger endpoint (R-L13)");
            endpoint.Metadata.OfType<NoEntitlementRequiredAttribute>()
                .Should().BeEmpty($"{Describe(endpoint)}: a ledger endpoint is gated by its entitlement policy (R-L13)");
            var carriesOwner = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Any(data => string.Equals(data.Policy, Decisya.Modules.Ledger.LedgerModule.OwnerPolicy, StringComparison.Ordinal));
            var carriesOperation = endpoint.Metadata.Any(m => m.GetType().Name == "LedgerOperationMetadata");
            var isAccountRoute = endpoint.RoutePattern.RawText!.StartsWith("/api/ledger/accounts", StringComparison.OrdinalIgnoreCase)
                && !endpoint.RoutePattern.RawText!.EndsWith("/transactions", StringComparison.OrdinalIgnoreCase)
                && !endpoint.RoutePattern.RawText!.EndsWith("/balance-adjustments", StringComparison.OrdinalIgnoreCase);

            if (HttpMethods.IsGet(method))
            {
                reads++;
                carriesOwner.Should().BeFalse($"{Describe(endpoint)}: members read (R-L13)");
                carriesOperation.Should().BeFalse($"{Describe(endpoint)}: a read carries no operation metadata");
            }
            else if (Describe(endpoint) == ReadByPost)
            {
                // #477 (R-477-3): one exact route, a read whose filters travel in the body. It is not a write.
                readsByPost++;
                carriesOwner.Should().BeFalse($"{Describe(endpoint)}: owners and members read");
                carriesOperation.Should().BeFalse($"{Describe(endpoint)}: a read carries no operation metadata");
                endpoint.Metadata.Any(m => m is Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata)
                    .Should().BeFalse($"{Describe(endpoint)}: the body is read by the endpoint, after authentication");
                endpoint.RoutePattern.Parameters.Should().BeEmpty(Describe(endpoint));
            }
            else if (endpoint.RoutePattern.RawText!.EndsWith("/favourite", StringComparison.OrdinalIgnoreCase))
            {
                // #463 (R-463-6): each person marks for themselves, owner and member alike.
                favouriteWrites++;
                carriesOwner.Should().BeFalse($"{Describe(endpoint)}: a mark is the caller's own (D11)");
                carriesOperation.Should().BeTrue($"{Describe(endpoint)}: every write carries its operation metadata");
                endpoint.Metadata.Any(m => m is Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata)
                    .Should().BeFalse($"{Describe(endpoint)}: no body is bound");
                endpoint.RoutePattern.Parameters.Should().ContainSingle(Describe(endpoint));
            }
            else if (endpoint.RoutePattern.RawText!.StartsWith("/api/ledger/category-starter-set", StringComparison.OrdinalIgnoreCase))
            {
                // #462 (R-462-5): both answers are the owner's.
                starterSetAnswers++;
                carriesOwner.Should().BeTrue($"{Describe(endpoint)}: only the owner answers the starter offer");
                carriesOperation.Should().BeTrue($"{Describe(endpoint)}: every write carries its operation metadata");
            }
            else if (endpoint.RoutePattern.RawText!.StartsWith("/api/ledger/categories", StringComparison.OrdinalIgnoreCase)
                || endpoint.RoutePattern.RawText!.StartsWith("/api/ledger/subcategories", StringComparison.OrdinalIgnoreCase))
            {
                // #460 (A9): owners and members create; rename, move and delete are the owner's.
                carriesOperation.Should().BeTrue($"{Describe(endpoint)}: every write carries its operation metadata");
                if (carriesOwner)
                {
                    categoryOwnerWrites++;
                }
                else
                {
                    categoryMemberWrites++;
                    method.Should().Be("POST", $"{Describe(endpoint)}: only the two creates are open to members");
                }
            }
            else if (isAccountRoute)
            {
                accountWrites++;
                carriesOwner.Should().BeTrue($"{Describe(endpoint)}: every ledger account write needs the owner policy (R-413-7)");
                carriesOperation.Should().BeTrue($"{Describe(endpoint)}: every write carries its operation metadata");
            }
            else
            {
                transactionWrites++;
                carriesOwner.Should().BeFalse($"{Describe(endpoint)}: owners and members write transactions (R-413-7)");
                carriesOperation.Should().BeTrue($"{Describe(endpoint)}: every write carries its operation metadata");
            }
        }

        reads.Should().Be(6, "accounts list, account, transaction, register, categories list, category");
        readsByPost.Should().Be(1, "the space's transaction search (#477)");
        categoryOwnerWrites.Should().Be(5, "two renames, the move and two deletes");
        categoryMemberWrites.Should().Be(2, "the two creates");
        starterSetAnswers.Should().Be(2, "the accept and the decline");
        favouriteWrites.Should().Be(4, "mark and unmark at both levels");
        accountWrites.Should().Be(5);
        transactionWrites.Should().Be(7, "five transaction writes plus the set-balance create and the balance-adjustment edit (#394, Q4 A)");
    }

    /// <summary>
    /// Issue #394, G2 R-394-6 and G3 M394-01 (b), extended by #460 (R-460-6) and #462 (R-462-5): a positive list, so no test exempts a path prefix and no
    /// count is lowered. Extended by #477 (R-477-3): the search, a read by POST, carries neither. The thirty-two ledger operations by method and pattern: exactly the five account writes, the five category renames, move and
    /// deletes and the two starter set answers carry the owner policy; the seven transaction writes, the two category creates and the four favourite
    /// writes (#463) carry an operation and no owner policy; the six reads carry neither. None carries the membership skip or the no-entitlement marker, and every one holds the entitlement
    /// policy of the group.
    /// </summary>
    [Fact]
    public async Task The_ledger_operations_are_exactly_these_thirty_two_with_the_owner_policy_on_exactly_the_account_category_and_starter_set_owner_writes()
    {
        var (_, resolved) = await ServicesAsync("/api/ledger");

        var actual = resolved
            .Select(r => r.Endpoint)
            .Select(endpoint => (
                Route: Describe(endpoint),
                Owner: endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Any(data => string.Equals(data.Policy, Decisya.Modules.Ledger.LedgerModule.OwnerPolicy, StringComparison.Ordinal)),
                Operation: endpoint.Metadata.Any(m => m.GetType().Name == "LedgerOperationMetadata"),
                Entitled: endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Any(data => string.Equals(data.Policy, "Entitlement:ledger.transactions", StringComparison.Ordinal)),
                Skipped: endpoint.Metadata.Any(m => m.GetType().Name == "SkipTenantMembershipMetadata")
                    || endpoint.Metadata.OfType<NoEntitlementRequiredAttribute>().Any()))
            .ToList();

        var expected = new (string Route, bool Owner, bool Operation)[]
        {
            ("GET /api/ledger/accounts", false, false),
            ("GET /api/ledger/accounts/{accountId}", false, false),
            ("GET /api/ledger/transactions/{transactionId}", false, false),
            ("GET /api/ledger/accounts/{accountId}/transactions", false, false),
            ("POST /api/ledger/accounts", true, true),
            ("PUT /api/ledger/accounts/{accountId}/name", true, true),
            ("PUT /api/ledger/accounts/{accountId}/currency", true, true),
            ("PUT /api/ledger/accounts/{accountId}/opening-balance", true, true),
            ("DELETE /api/ledger/accounts/{accountId}", true, true),
            ("POST /api/ledger/transactions", false, true),
            ("PUT /api/ledger/transactions/{transactionId}", false, true),
            ("DELETE /api/ledger/transactions/{transactionId}", false, true),
            ("POST /api/ledger/transactions/{transactionId}/undo", false, true),
            ("POST /api/ledger/transactions/{transactionId}/undo-extension", false, true),
            ("POST /api/ledger/accounts/{accountId}/balance-adjustments", false, true),
            ("PUT /api/ledger/transactions/{transactionId}/balance-adjustment", false, true),
            ("GET /api/ledger/categories", false, false),
            ("GET /api/ledger/categories/{categoryId}", false, false),
            ("POST /api/ledger/categories", false, true),
            ("PUT /api/ledger/categories/{categoryId}/name", true, true),
            ("DELETE /api/ledger/categories/{categoryId}", true, true),
            ("POST /api/ledger/categories/{categoryId}/subcategories", false, true),
            ("PUT /api/ledger/subcategories/{subcategoryId}/name", true, true),
            ("PUT /api/ledger/subcategories/{subcategoryId}/category", true, true),
            ("DELETE /api/ledger/subcategories/{subcategoryId}", true, true),
            ("POST /api/ledger/category-starter-set/accept", true, true),
            ("POST /api/ledger/category-starter-set/decline", true, true),
            ("PUT /api/ledger/categories/{categoryId}/favourite", false, true),
            ("DELETE /api/ledger/categories/{categoryId}/favourite", false, true),
            ("PUT /api/ledger/subcategories/{subcategoryId}/favourite", false, true),
            ("DELETE /api/ledger/subcategories/{subcategoryId}/favourite", false, true),
            (ReadByPost, false, false),
        };

        actual.Select(a => (a.Route, a.Owner, a.Operation)).Should().BeEquivalentTo(expected);
        actual.Should().OnlyContain(a => a.Entitled && !a.Skipped, "every ledger operation holds the entitlement policy and is behind the membership gate");
    }

    private static void AssertHoldsFallback(AuthorizationPolicy combined, AuthorizationPolicy fallback, bool requireSchemes, string because)
    {
        foreach (var requirement in fallback.Requirements)
        {
            if (requirement is ClaimsAuthorizationRequirement claim)
            {
                combined.Requirements.OfType<ClaimsAuthorizationRequirement>()
                    .Should().Contain(c => c.ClaimType == claim.ClaimType, $"{because}: claim requirement {claim.ClaimType}");
            }
            else
            {
                combined.Requirements.Should().Contain(r => r.GetType() == requirement.GetType(), $"{because}: {requirement.GetType().Name}");
            }
        }

        if (requireSchemes)
        {
            combined.AuthenticationSchemes.Should().Contain(fallback.AuthenticationSchemes, because);
        }
        else
        {
            combined.AuthenticationSchemes.Should().BeSubsetOf(fallback.AuthenticationSchemes, because);
        }
    }

    private async Task<(AuthorizationPolicy Fallback, List<(RouteEndpoint Endpoint, AuthorizationPolicy? Combined)> Resolved)> ServicesAsync(string prefix)
    {
        await using var factory = ApiTestFactory.Create(_issuer);
        using var client = factory.CreateClient();

        var policies = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var fallback = await policies.GetFallbackPolicyAsync();
        fallback.Should().NotBeNull();

        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText is { } text
                && (text.Equals(prefix, StringComparison.OrdinalIgnoreCase) || text.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var resolved = new List<(RouteEndpoint, AuthorizationPolicy?)>();
        foreach (var endpoint in endpoints)
        {
            resolved.Add((endpoint, await AuthorizationPolicy.CombineAsync(policies, endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>())));
        }

        return (fallback!, resolved);
    }

    private async Task<List<RouteEndpoint>> ApiEndpointsAsync()
    {
        await using var factory = ApiTestFactory.Create(_issuer);
        using var client = factory.CreateClient();

        return factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/api", StringComparison.Ordinal) == true)
            .ToList();
    }

    private static string Describe(RouteEndpoint endpoint) =>
        $"{endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single()} {endpoint.RoutePattern.RawText}";
}
