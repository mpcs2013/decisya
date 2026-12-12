using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Ostium.Authentication.Jwt 0.6.0 (#152) checks the logging setup once at start-up and, outside Development, warns
/// under the category <c>Ostium.Authentication.Jwt</c> (<c>filtered_category_enabled</c>) when a logging rule lets a
/// JwtBearer or IdentityModel category through. The Trace capture hosts used by other tests open the categories on
/// purpose (a provider-specific <c>AddFilter&lt;TProvider&gt;(null, LogLevel.Trace)</c> beats the block's rule) and
/// therefore warn; the production composition must not (#374, G3 M-2). The capture provider is added with
/// <c>AddProvider</c> and no filter rule, so it adds nothing that could trip the check. No Docker.
/// </summary>
[Trait("Category", "Unit")]
public sealed class JwtLoggingSetupCheckCompositionTests : IDisposable
{
    private const string OstiumCategory = "Ostium.Authentication.Jwt";
    private const string CheckPrefix = "Ostium.Authentication.Jwt logging check";

    private static readonly string[] FilteredPrefixes =
        ["Microsoft.AspNetCore.Authentication.JwtBearer", "Microsoft.IdentityModel"];

    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose()
    {
        _issuer.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task The_production_composition_raises_no_logging_setup_check_warning()
    {
        var provider = new CapturingLoggerProvider();
        await using var factory = ApiTestFactory.Create(
            _issuer,
            environmentName: "Production",
            configureLogging: logging => logging.AddProvider(provider));

        using var client = factory.CreateClient();

        factory.Services.GetService<IServiceProvider>().Should().NotBeNull("the host started");
        var filter = factory.Services.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>().CurrentValue;
        var rules = filter.Rules
            .Select(rule => $"{rule.ProviderName ?? "*"}|{rule.CategoryName ?? "*"}|{(rule.LogLevel?.ToString() ?? "*")}")
            .ToList();
        var suspects = filter.Rules
            .Where(rule => rule.ProviderName is not null
                || FilteredPrefixes.Any(prefix => rule.CategoryName?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true))
            .Select(rule => $"{rule.ProviderName ?? "*"}|{rule.CategoryName ?? "*"}|{(rule.LogLevel?.ToString() ?? "*")}")
            .ToList();

        CheckRecords(provider).Should().BeEmpty(
            "Decisya's own logging rules must not let a JwtBearer or IdentityModel category through, and the logger factory must be the framework's (#374 M-2). "
            + $"MinLevel={filter.MinLevel}. All rules (provider|category|level), in order: [{string.Join("; ", rules)}]. "
            + $"Rules that can beat Ostium's block (named provider, or category under a filtered prefix): [{string.Join("; ", suspects)}]. "
            + $"Check codes seen: [{string.Join("; ", provider.Records.Where(r => r.Category == OstiumCategory).Select(r => r.StateText))}]");
    }

    [Fact]
    public async Task In_the_production_composition_no_provider_receives_JwtBearer_or_IdentityModel_records()
    {
        await using var factory = ApiTestFactory.Create(_issuer, environmentName: "Production");
        using var client = factory.CreateClient();
        var loggers = factory.Services.GetRequiredService<ILoggerFactory>();

        string[] categories =
        [
            "Microsoft.AspNetCore.Authentication.JwtBearer.JwtBearerHandler",
            "Microsoft.IdentityModel.Tokens",
            "Microsoft.IdentityModel.LoggingExtensions",
        ];
        var enabled = new List<string>();
        foreach (var category in categories)
        {
            var logger = loggers.CreateLogger(category);
            foreach (var level in Enum.GetValues<LogLevel>().Where(l => l != LogLevel.None))
            {
                if (logger.IsEnabled(level))
                {
                    enabled.Add($"{category}@{level}");
                }
            }
        }

        enabled.Should().BeEmpty(
            "#374 M-2: the check's warning is about the rule set's shape; this test is about what actually reaches a sink. Enabled: [" + string.Join("; ", enabled) + "]");

        // Control: the factory reflects the rule set (the Wolverine floor is Warning).
        var wolverine = loggers.CreateLogger("Wolverine.Runtime");
        wolverine.IsEnabled(LogLevel.Warning).Should().BeTrue("the factory must reflect the rules, or the assertions above prove nothing");
        wolverine.IsEnabled(LogLevel.Information).Should().BeFalse("the Wolverine floor is Warning");
    }

    [Fact]
    public async Task A_provider_specific_Trace_rule_added_after_the_block_is_reported_once_as_filtered_category_enabled()
    {
        var provider = new CapturingLoggerProvider();
        // A Configure-time rule is covered by the block (no warning); a rule added after the block is what the check exists for (#374, Marco 2026-12-03).
        // configureServices runs inside ConfigureTestServices, after Program's registrations, so this PostConfigure runs after the block's.
        await using var factory = ApiTestFactory.Create(
            _issuer,
            environmentName: "Production",
            configureServices: services => services.PostConfigure<LoggerFilterOptions>(options =>
                options.Rules.Add(new LoggerFilterRule(typeof(CapturingLoggerProvider).FullName, null, LogLevel.Trace, null))),
            configureLogging: logging => logging.AddProvider(provider));

        using var client = factory.CreateClient();

        var rules = factory.Services.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>().CurrentValue.Rules
            .Select(rule => $"{rule.ProviderName ?? "*"}|{rule.CategoryName ?? "*"}|{(rule.LogLevel?.ToString() ?? "*")}");
        var records = CheckRecords(provider);
        records.Should().ContainSingle(
            "a provider-specific Trace rule added after the block must be reported. Rules (provider|category|level): [" + string.Join("; ", rules) + "]");
        records[0].Level.Should().Be(LogLevel.Warning);
        records[0].StateText.Should().Contain("Check=filtered_category_enabled");
    }

    [Fact]
    public async Task D025_finding_1_a_provider_rule_for_an_unrelated_category_added_after_the_composition_raises_no_check_warning()
    {
        var provider = new CapturingLoggerProvider();
        // Same mechanism as the positive control above (a PostConfigure after the block), but the rule names a category
        // that cannot match a filtered prefix, so Ostium.Authentication.Jwt 0.7.0 must not warn (D-025 finding 1).
        await using var factory = ApiTestFactory.Create(
            _issuer,
            environmentName: "Production",
            configureServices: services => services.PostConfigure<LoggerFilterOptions>(options =>
                options.Rules.Add(new LoggerFilterRule("Console", "Decisya.Unrelated", LogLevel.Trace, null))),
            configureLogging: logging => logging.AddProvider(provider));

        using var client = factory.CreateClient();

        var rules = factory.Services.GetRequiredService<IOptionsMonitor<LoggerFilterOptions>>().CurrentValue.Rules
            .Select(rule => $"{rule.ProviderName ?? "*"}|{rule.CategoryName ?? "*"}|{(rule.LogLevel?.ToString() ?? "*")}")
            .ToList();
        rules.Should().Contain("Console|Decisya.Unrelated|Trace", "the control rule must be in the rule set, or the assertion below proves nothing");
        CheckRecords(provider).Should().BeEmpty(
            "an unrelated provider rule does not warn (D-025 finding 1). Rules (provider|category|level): [" + string.Join("; ", rules) + "]");
    }

    private static List<CapturedLogRecord> CheckRecords(CapturingLoggerProvider provider) =>
        [.. provider.Records.Where(record =>
            string.Equals(record.Category, OstiumCategory, StringComparison.Ordinal)
            && record.Message.StartsWith(CheckPrefix, StringComparison.Ordinal))];
}
