using Decisya.Modules.IdentityOps.Contracts;
using Decisya.ServiceDefaults.Logging;
using Decisya.TestInfrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Harness A (G2): a <c>Decisya.Api</c> host whose <c>JwtBearerOptions.ConfigurationManager</c>
/// is replaced with a <see cref="Ostium.Authentication.Jwt.Testing.StaticConfigurationManager{T}"/> built from
/// <see cref="TestTokenIssuer"/>'s keys, so no test ever contacts the network. The
/// <c>ConfigurationManager</c> must be replaced wholesale, not <c>Configuration</c> alone: the
/// framework's own post-configure has already built a manager from <c>Authority</c> by the
/// time a test's <c>ConfigureTestServices</c> callback runs.
/// </summary>
/// <remarks>
/// <see cref="Decisya.Api"/>'s <c>Program.cs</c> reads <c>ConnectionStrings:tenancy</c> eagerly
/// (<c>builder.Configuration.GetConnectionString("tenancy")</c>, before <c>Build()</c>, to pass
/// to <c>AddTenancyModule</c>). Found empirically (#21): <c>WithWebHostBuilder</c>'s
/// <c>ConfigureAppConfiguration</c>/<c>AddInMemoryCollection</c> override is applied by
/// <c>WebApplicationFactory</c>'s <c>HostFactoryResolver</c> interception only at the moment
/// <c>Build()</c> itself runs — a diagnostic added directly to <c>Program.cs</c> and removed
/// again confirmed <c>builder.Configuration.GetConnectionString("tenancy")</c> is still empty
/// immediately before that line, and already carries the override immediately after — so any
/// value Program.cs reads eagerly, before <c>Build()</c>, never sees a
/// <c>ConfigureAppConfiguration</c> override. <c>IWebHostBuilder.UseSetting</c> (the same
/// mechanism behind the already-reliable <c>UseEnvironment</c> call below) is applied earlier,
/// so it is the only reliable way to hand this specific key to Program.cs's eager read.
/// </remarks>
internal static class ApiTestFactory
{
    internal const string PlaceholderTenancyConnectionStringKey = "ConnectionStrings:tenancy";

    internal const string PlaceholderTenancyConnectionString =
        "Host=db.invalid;Port=5432;Database=decisya;Username=decisya_tenancy;Password=placeholder";

    // #23: Program.cs also reads ConnectionStrings:entitlements eagerly; same UseSetting reason.
    internal const string PlaceholderEntitlementsConnectionStringKey = "ConnectionStrings:entitlements";

    internal const string PlaceholderEntitlementsConnectionString =
        "Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder";

    // #341: Program.cs also reads ConnectionStrings:ledger eagerly; same UseSetting reason.
    internal const string PlaceholderLedgerConnectionStringKey = "ConnectionStrings:ledger";

    internal const string PlaceholderLedgerConnectionString =
        "Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder";

    // #401 (G2 "Test hosts"): Program.cs also reads ConnectionStrings:identity_ops eagerly; same UseSetting reason.
    // Every host built here replaces IPersonResolver with the in-memory double, so no request needs the database.
    internal const string PlaceholderIdentityOpsConnectionStringKey = "ConnectionStrings:identity_ops";

    internal const string PlaceholderIdentityOpsConnectionString =
        "Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder";

    /// <summary>Replaces <see cref="IPersonResolver"/> with one shared <see cref="InMemoryPersonResolver"/> (S401-02).</summary>
    internal static void UseInMemoryPersonResolver(IServiceCollection services)
    {
        services.RemoveAll<IPersonResolver>();
        services.AddSingleton<IPersonResolver, InMemoryPersonResolver>();
    }

    internal static WebApplicationFactory<Program> Create(
        TestTokenIssuer issuer,
        string environmentName = "Development",
        Ostium.Authentication.Jwt.Testing.StaticConfigurationManager<OpenIdConnectConfiguration>? configurationManager = null,
        Action<IServiceCollection>? configureServices = null,
        IEnumerable<KeyValuePair<string, string?>>? extraConfiguration = null,
        string? testEndpointsCanary = null,
        Action<ILoggingBuilder>? configureLogging = null,
        IConfigurationManager<OpenIdConnectConfiguration>? frameworkKeySource = null)
    {
        if (configurationManager is not null && frameworkKeySource is not null)
        {
            throw new ArgumentException(
                "configurationManager and frameworkKeySource are mutually exclusive; pass only one.",
                nameof(configurationManager));
        }

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);

            // #21, G2: AddTenancyModule throws if ConnectionStrings:tenancy is missing. A
            // placeholder host (Host=db.invalid) never actually connects, so every test that
            // never touches the Tenancy database (most of this project) still builds; a query
            // attempted against it would throw, so a 403 returned by a test using this
            // placeholder is itself proof no query ran. A caller's extraConfiguration can
            // override this key (Category=Integration tests that need a real database); see the
            // remarks above for why that override must go through UseSetting, not
            // ConfigureAppConfiguration, to actually reach Program.cs's eager read.
            var tenancyConnectionString = PlaceholderTenancyConnectionString;
            var entitlementsConnectionString = PlaceholderEntitlementsConnectionString;
            var ledgerConnectionString = PlaceholderLedgerConnectionString;
            var remainingConfiguration = new List<KeyValuePair<string, string?>>();
            if (extraConfiguration is not null)
            {
                foreach (var pair in extraConfiguration)
                {
                    if (string.Equals(pair.Key, PlaceholderTenancyConnectionStringKey, StringComparison.Ordinal))
                    {
                        tenancyConnectionString = pair.Value ?? PlaceholderTenancyConnectionString;
                    }
                    else if (string.Equals(pair.Key, PlaceholderEntitlementsConnectionStringKey, StringComparison.Ordinal))
                    {
                        // #25: the admin end-to-end tests run the real Entitlements handlers against a real database.
                        entitlementsConnectionString = pair.Value ?? PlaceholderEntitlementsConnectionString;
                    }
                    else if (string.Equals(pair.Key, PlaceholderLedgerConnectionStringKey, StringComparison.Ordinal))
                    {
                        // #341: a test that runs the real Ledger handlers against a real database.
                        ledgerConnectionString = pair.Value ?? PlaceholderLedgerConnectionString;
                    }
                    else
                    {
                        remainingConfiguration.Add(pair);
                    }
                }
            }

            builder.UseSetting(PlaceholderTenancyConnectionStringKey, tenancyConnectionString);
            builder.UseSetting(PlaceholderEntitlementsConnectionStringKey, entitlementsConnectionString);
            builder.UseSetting(PlaceholderLedgerConnectionStringKey, ledgerConnectionString);
            builder.UseSetting(PlaceholderIdentityOpsConnectionStringKey, PlaceholderIdentityOpsConnectionString);

            if (configureLogging is not null)
            {
                builder.ConfigureLogging(configureLogging);
            }
            builder.ConfigureAppConfiguration((_, config) =>
            {
                // A Dictionary, not a List: MemoryConfigurationProvider throws
                // ArgumentException ("An item with the same key has already been added") on a
                // duplicate key within one AddInMemoryCollection call — it does not take the
                // last value the way appsettings*.json layering does. A caller's
                // extraConfiguration overriding a default key (Api:Jwt:Authority,
                // Api:Jwt:RequireHttpsMetadata) must replace it here, not append a duplicate.
                // ConnectionStrings:tenancy is deliberately excluded here (handled above via
                // UseSetting instead): everything else Program.cs and its entry points read is
                // consumed lazily (through IOptions/IConfigurationSection bound after Build()),
                // so ConfigureAppConfiguration's later-applied override reaches it correctly.
                var values = new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    [DecisyaObservabilityOptions.UserIdHashKeyPath] = Canaries.HashKey(),
                    ["Api:Jwt:Authority"] = DecisyaTestTokens.Issuer,
                    // #120: outside Development AddServiceDefaults refuses to start without a
                    // named AllowedHosts; the test server sends Host: localhost.
                    ["AllowedHosts"] = "localhost",
                };

                foreach (var pair in remainingConfiguration)
                {
                    values[pair.Key] = pair.Value;
                }

                config.AddInMemoryCollection(values);
            });

            builder.ConfigureTestServices(services =>
            {
                UseInMemoryPersonResolver(services);

                if (frameworkKeySource is not null)
                {
                    // #374 (G3 M-2): the one seam that keeps Ostium's key-source wrapper in the path. Ostium.Authentication.Jwt
                    // 0.6.x README ("The Bearer scheme is locked"): a ConfigurationManager<OpenIdConnectConfiguration> set in
                    // Configure (not PostConfigure) is wrapped by the block so a key-source failure is named
                    // key_source_unavailable. Only for a manager of exactly that type, such as the one the outage rows use.
                    services.Configure<JwtBearerOptions>(
                        JwtBearerDefaults.AuthenticationScheme,
                        options => options.ConfigurationManager = frameworkKeySource);
                }
                else
                {
                    // Static keys are set by PostConfigure and are not wrapped (Jwt README, "What the block fixes", Limits: a
                    // replaced or static manager "has no wrapper"). The wrapper only names key-fetch failures and changes no
                    // validation, and a static manager never fetches, so this host's validation is the production composition's.
                    // The wrapper itself is proven by the outage rows (the frameworkKeySource branch above).
                    // M-2 accepted on this basis by Marco, 2026-12-03 (#374).
                    var manager = configurationManager ?? BuildDefaultConfigurationManager(issuer);

                    services.PostConfigure<JwtBearerOptions>(
                        JwtBearerDefaults.AuthenticationScheme,
                        options => options.ConfigurationManager = manager);
                }

                if (testEndpointsCanary is not null)
                {
                    services.AddSingleton<IStartupFilter>(new TestOnlyEndpointsStartupFilter(testEndpointsCanary));
                }

                configureServices?.Invoke(services);
            });
        });
    }

    private static Ostium.Authentication.Jwt.Testing.StaticConfigurationManager<OpenIdConnectConfiguration> BuildDefaultConfigurationManager(TestTokenIssuer issuer)
    {
        var configuration = new OpenIdConnectConfiguration { Issuer = DecisyaTestTokens.Issuer };
        configuration.SigningKeys.Add(issuer.RsaSigningKey);
        configuration.SigningKeys.Add(issuer.EcSigningKey);
        return new Ostium.Authentication.Jwt.Testing.StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
    }
}
