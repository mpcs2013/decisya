using System.Net;
using Decisya.ServiceDefaults.Logging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Decisya.Api.Tests;

/// <summary>
/// Story 2 (health/liveness) and Story 5 scenario 4 (the skeleton exposes only the two
/// health endpoints, anonymous). G4-15-01, G4-15-02. #20 (G2 "Existing tests to update"):
/// outside Development, /alive and /health now answer 401 (the fallback policy, since no
/// endpoint exists there any more); the Production endpoint set is exactly /api/whoami; the
/// Development set is /health, /alive and /api/whoami; only the health pair carries
/// IAllowAnonymous.
/// </summary>
public class HealthEndpointTests
{
    [Fact]
    public async Task Alive_and_health_return_200_in_Development_when_every_check_is_healthy()
    {
        await using var factory = CreateFactory("Development");
        using var client = factory.CreateClient();

        (await client.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Health_returns_503_with_the_default_body_and_alive_still_returns_200()
    {
        var canary = Canaries.Unique("health-check-detail");
        await using var factory = CreateFactory("Development", services =>
        {
            services.AddHealthChecks().AddCheck(
                "failing",
                () => HealthCheckResult.Unhealthy(canary, new InvalidOperationException(canary)));
        });
        using var client = factory.CreateClient();

        var healthResponse = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        healthResponse.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var body = await healthResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().Be("Unhealthy");
        body.Should().NotContain(canary);

        (await client.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Test")]
    public async Task Health_endpoints_return_401_outside_Development(string environmentName)
    {
        await using var factory = CreateFactory(environmentName);
        using var client = factory.CreateClient();

        (await client.GetAsync("/alive", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_Production_endpoint_set_is_exactly_api_whoami_capabilities_tenancy_admin_and_ledger_endpoints()
    {
        await using var factory = CreateFactory("Production");
        using var scope = factory.Services.CreateScope();

        var dataSource = scope.ServiceProvider.GetRequiredService<EndpointDataSource>();

        // #21: the Tenancy module's two endpoints join /api/whoami; they carry no
        // AllowAnonymous metadata of their own, so they still require the fallback policy.
        dataSource.Endpoints.OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText)
            .Should().BeEquivalentTo(
            [
                "/api/whoami", "/api/tenancy/me", "/api/tenancy/members", "/api/capabilities",
                "/api/admin/tenants/{tenantId}/trial",
                "/api/admin/tenants/{tenantId}/overrides/{featureKey}",
                "/api/admin/tenants/{tenantId}/overrides/{featureKey}",
                "/api/ledger/accounts", "/api/ledger/accounts", "/api/ledger/accounts/{accountId}",
                "/api/ledger/accounts/{accountId}/name", "/api/ledger/accounts/{accountId}/currency",
                "/api/ledger/accounts/{accountId}/opening-balance", "/api/ledger/accounts/{accountId}",
                // #413: the seven transaction operations (create, read, edit, delete, undo, undo extension, register).
                "/api/ledger/transactions", "/api/ledger/transactions/{transactionId}",
                "/api/ledger/transactions/{transactionId}", "/api/ledger/transactions/{transactionId}",
                "/api/ledger/transactions/{transactionId}/undo", "/api/ledger/transactions/{transactionId}/undo-extension",
                "/api/ledger/accounts/{accountId}/transactions",
                // #394: set a balance (create) and edit a balance adjustment.
                "/api/ledger/accounts/{accountId}/balance-adjustments", "/api/ledger/transactions/{transactionId}/balance-adjustment",
                // #460: the nine category and sub-category operations.
                "/api/ledger/categories", "/api/ledger/categories", "/api/ledger/categories/{categoryId}",
                "/api/ledger/categories/{categoryId}", "/api/ledger/categories/{categoryId}/name",
                "/api/ledger/categories/{categoryId}/subcategories", "/api/ledger/subcategories/{subcategoryId}/name",
                "/api/ledger/subcategories/{subcategoryId}/category", "/api/ledger/subcategories/{subcategoryId}",
                // #462: the two starter set answers.
                "/api/ledger/category-starter-set/accept", "/api/ledger/category-starter-set/decline",
                // #463: mark and unmark, at both levels.
                "/api/ledger/categories/{categoryId}/favourite", "/api/ledger/categories/{categoryId}/favourite",
                "/api/ledger/subcategories/{subcategoryId}/favourite", "/api/ledger/subcategories/{subcategoryId}/favourite",
                // #477: the space's transaction search (a read by POST).
                "/api/ledger/transactions/search",
            ]);
    }

    [Fact]
    public async Task The_Development_endpoint_set_is_health_alive_api_whoami_and_the_tenancy_admin_and_ledger_endpoints_and_only_the_health_pair_is_anonymous()
    {
        await using var factory = CreateFactory("Development");
        using var scope = factory.Services.CreateScope();

        var dataSource = scope.ServiceProvider.GetRequiredService<EndpointDataSource>();
        var routeEndpoints = dataSource.Endpoints.OfType<RouteEndpoint>().ToArray();

        routeEndpoints.Select(e => e.RoutePattern.RawText).Should().BeEquivalentTo(
            [
                "/health", "/alive", "/api/whoami", "/api/tenancy/me", "/api/tenancy/members", "/api/capabilities",
                "/api/admin/tenants/{tenantId}/trial",
                "/api/admin/tenants/{tenantId}/overrides/{featureKey}",
                "/api/admin/tenants/{tenantId}/overrides/{featureKey}",
                "/api/ledger/accounts", "/api/ledger/accounts", "/api/ledger/accounts/{accountId}",
                "/api/ledger/accounts/{accountId}/name", "/api/ledger/accounts/{accountId}/currency",
                "/api/ledger/accounts/{accountId}/opening-balance", "/api/ledger/accounts/{accountId}",
                // #413: the seven transaction operations (create, read, edit, delete, undo, undo extension, register).
                "/api/ledger/transactions", "/api/ledger/transactions/{transactionId}",
                "/api/ledger/transactions/{transactionId}", "/api/ledger/transactions/{transactionId}",
                "/api/ledger/transactions/{transactionId}/undo", "/api/ledger/transactions/{transactionId}/undo-extension",
                "/api/ledger/accounts/{accountId}/transactions",
                // #394: set a balance (create) and edit a balance adjustment.
                "/api/ledger/accounts/{accountId}/balance-adjustments", "/api/ledger/transactions/{transactionId}/balance-adjustment",
                // #460: the nine category and sub-category operations.
                "/api/ledger/categories", "/api/ledger/categories", "/api/ledger/categories/{categoryId}",
                "/api/ledger/categories/{categoryId}", "/api/ledger/categories/{categoryId}/name",
                "/api/ledger/categories/{categoryId}/subcategories", "/api/ledger/subcategories/{subcategoryId}/name",
                "/api/ledger/subcategories/{subcategoryId}/category", "/api/ledger/subcategories/{subcategoryId}",
                // #462: the two starter set answers.
                "/api/ledger/category-starter-set/accept", "/api/ledger/category-starter-set/decline",
                // #463: mark and unmark, at both levels.
                "/api/ledger/categories/{categoryId}/favourite", "/api/ledger/categories/{categoryId}/favourite",
                "/api/ledger/subcategories/{subcategoryId}/favourite", "/api/ledger/subcategories/{subcategoryId}/favourite",
                // #477: the space's transaction search (a read by POST).
                "/api/ledger/transactions/search",
            ]);

        foreach (var endpoint in routeEndpoints)
        {
            var isHealthPair = endpoint.RoutePattern.RawText is "/health" or "/alive";
            var isAnonymous = endpoint.Metadata.OfType<IAllowAnonymous>().Any();
            isAnonymous.Should().Be(isHealthPair, endpoint.RoutePattern.RawText);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string environmentName, Action<IServiceCollection>? configureServices = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            // #21, G2: Program.cs reads ConnectionStrings:tenancy eagerly, before Build() — see
            // Decisya.Api.Tests.Authentication.ApiTestFactory's remarks for why that requires
            // UseSetting, not ConfigureAppConfiguration.
            builder.UseSetting(
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderTenancyConnectionStringKey,
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderTenancyConnectionString);
            builder.UseSetting(
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderEntitlementsConnectionStringKey,
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderEntitlementsConnectionString);
            builder.UseSetting(
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderLedgerConnectionStringKey,
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderLedgerConnectionString);
            // #401 (G2 "Test hosts"): identity_ops placeholder plus the in-memory IPersonResolver.
            builder.UseSetting(
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderIdentityOpsConnectionStringKey,
                Decisya.Api.Tests.Authentication.ApiTestFactory.PlaceholderIdentityOpsConnectionString);
            builder.ConfigureTestServices(Decisya.Api.Tests.Authentication.ApiTestFactory.UseInMemoryPersonResolver);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            [
                new(DecisyaObservabilityOptions.UserIdHashKeyPath, Canaries.HashKey()),
                new("Api:Jwt:Authority", "https://issuer.test/realms/decisya"),
                // #120: outside Development a named AllowedHosts is required; the test server sends Host: localhost.
                new("AllowedHosts", "localhost"),
            ]));

            if (configureServices is not null)
            {
                builder.ConfigureServices(configureServices);
            }
        });
}
