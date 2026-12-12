using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// #374 (G3 M-6, M-7): Ostium.Authentication.Jwt 0.6.x adds its level-None rules per provider name only for the
/// providers present when its PostConfigure runs, so the Wolverine log floor (which names <c>Console</c> and
/// <c>OpenTelemetry</c>) must be registered before it, and the floor must still hold afterwards. These tests use the
/// Production composition (<c>Program.cs</c>). No Docker.
/// </summary>
[Trait("Category", "Unit")]
public sealed class JwtLogFloorOrderTests : IDisposable
{
    private const string FloorTypeName = "Decisya.Api.Messaging.DecisyaMessagingExtensions+WolverineLogFloor";

    private const string BlockTypeName = "Ostium.Authentication.Jwt.JwtLogCategoryFilter";

    private static readonly string[] FilteredPrefixes =
        ["Microsoft.AspNetCore.Authentication.JwtBearer", "Microsoft.IdentityModel"];

    private static readonly string?[] Providers = [null, "Console", "OpenTelemetry"];

    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose()
    {
        _issuer.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task The_log_floor_is_registered_before_the_Ostium_block_and_the_block_has_None_rules_for_every_provider()
    {
        await using var factory = ApiTestFactory.Create(_issuer, environmentName: "Production");
        using var client = factory.CreateClient();

        var entries = factory.Services
            .GetRequiredService<IEnumerable<IPostConfigureOptions<LoggerFilterOptions>>>()
            .Select(entry => entry.GetType().FullName ?? entry.GetType().Name)
            .ToList();
        var listing = "Ordered IPostConfigureOptions<LoggerFilterOptions> implementations: [" + string.Join("; ", entries) + "]";
        TestContext.Current.TestOutputHelper?.WriteLine(
            string.Join(Environment.NewLine, entries.Select((name, index) => $"{index}: {name}")));

        entries.Should().Equal(
            [FloorTypeName, BlockTypeName],
            "#374 G3 M-6 pins the ordered list: the floor, then Ostium's block; any new, removed or reordered entry fails. " + listing);

        var floorIndex = entries.IndexOf(FloorTypeName);
        var blockIndex = entries.IndexOf(BlockTypeName);
        floorIndex.Should().BeLessThan(blockIndex, "the floor is registered before Ostium's block (#374 M-6). " + listing);

        var rules = factory.Services.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>().CurrentValue.Rules;
        var ruleListing = string.Join("; ", rules.Select(rule => $"{rule.ProviderName ?? "*"}|{rule.CategoryName ?? "*"}|{rule.LogLevel?.ToString() ?? "*"}"));
        foreach (var prefix in FilteredPrefixes)
        {
            foreach (var provider in Providers)
            {
                rules.Should().Contain(
                    rule => rule.ProviderName == provider
                        && string.Equals(rule.CategoryName, prefix, StringComparison.Ordinal)
                        && rule.LogLevel == LogLevel.None,
                    $"a level-None rule for {prefix} and provider {provider ?? "(none)"} must exist. Rules: [{ruleListing}]. {listing}");
            }
        }
    }

    [Fact]
    public async Task The_Warning_floor_holds_on_the_production_composition_whatever_the_configuration_says()
    {
        await using var factory = ApiTestFactory.Create(
            _issuer,
            environmentName: "Production",
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Logging:LogLevel:Default"] = "Trace",
                ["Logging:LogLevel:Wolverine"] = "Debug",
                ["Logging:LogLevel:Wolverine.Runtime"] = "Trace",
                ["Logging:LogLevel:JasperFx"] = "Debug",
                ["Logging:Console:LogLevel:Default"] = "Trace",
                ["Logging:Console:LogLevel:Wolverine"] = "Trace",
                ["Logging:LogLevel:Decisya.Control"] = "Debug",
            });
        using var client = factory.CreateClient();
        var loggers = factory.Services.GetRequiredService<ILoggerFactory>();

        foreach (var category in new[]
        {
            "Wolverine", "Wolverine.Runtime.WolverineRuntime", "Wolverine.Configuration.HandlerDiscovery", "JasperFx", "JasperFx.CodeGeneration.GenerationRules",
        })
        {
            var logger = loggers.CreateLogger(category);
            logger.IsEnabled(LogLevel.Information).Should().BeFalse(category + " must not log Information");
            logger.IsEnabled(LogLevel.Debug).Should().BeFalse(category + " must not log Debug");
            logger.IsEnabled(LogLevel.Warning).Should().BeTrue(category + " must still log Warning");
        }

        // Control: the same configuration does lower a category the floor does not cover.
        loggers.CreateLogger("Decisya.Control").IsEnabled(LogLevel.Debug).Should().BeTrue();
    }
}
