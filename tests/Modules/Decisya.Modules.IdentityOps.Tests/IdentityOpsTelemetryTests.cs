using System.Diagnostics;
using Decisya.Modules.IdentityOps.Application;
using Decisya.Modules.IdentityOps.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.IdentityOps.Tests;

/// <summary>
/// Issue #401, G1 Story 8 (and Stories 1 and 5 for the counters), G2 "(Story 8)": the module registers an
/// <c>ActivitySource</c> and a <c>Meter</c> named <c>Decisya.IdentityOps</c>; the three counters carry no tag; and a provision, a
/// refusal and a failure leave no personal value (a canary identity id and a canary tenant id) in any captured log line, metric
/// tag or span. Serial collection: the meter listener sees every resolver in the process.
/// </summary>
[Trait("Category", "Integration")]
[Collection(SerialTestGroup.Name)]
public sealed class IdentityOpsTelemetryTests(PostgresFixture pg)
{
    private sealed class CapturingLogger : ILogger<PersonResolver>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var parts = new List<string> { formatter(state, exception) };
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                parts.AddRange(values.Select(pair => $"{pair.Key}={pair.Value}"));
            }

            if (exception is not null)
            {
                parts.Add(exception.ToString());
            }

            Lines.Add(string.Join(" | ", parts));
        }
    }

    private static ActivityListener ListenToModule(List<Activity> stopped)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => string.Equals(source.Name, IdentityOpsModule.TelemetryName, StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (stopped)
                {
                    stopped.Add(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    [Fact]
    public void The_module_registers_an_ActivitySource_and_a_Meter_named_Decisya_IdentityOps()
    {
        IdentityOpsModule.TelemetryName.Should().Be("Decisya.IdentityOps");
        IdentityOpsModule.ActivitySource.Name.Should().Be("Decisya.IdentityOps");
        IdentityOpsModule.Meter.Name.Should().Be("Decisya.IdentityOps");
    }

    [Fact]
    public async Task The_provisioned_refused_and_failed_counters_each_rise_by_one_and_carry_no_tag()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var resolver = IdentityOpsHarness.Resolver(owner);
        var subject = IdentityOpsHarness.NewSubject();
        using var counters = new IdentityOpsHarness.CounterListener();

        await resolver.ResolveOrProvisionAsync(IdentityOpsHarness.NewTenant(), subject, ct);
        await resolver.ResolveOrProvisionAsync(IdentityOpsHarness.NewTenant(), subject, ct);
        var unreachable = IdentityOpsHarness.Resolver("Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder");
        var failing = () => unreachable.ResolveOrProvisionAsync(IdentityOpsHarness.NewTenant(), IdentityOpsHarness.NewSubject(), ct);
        await failing.Should().ThrowAsync<Exception>();

        counters.Total(IdentityOpsHarness.Provisioned).Should().Be(1);
        counters.Total(IdentityOpsHarness.Refused).Should().Be(1);
        counters.Total(IdentityOpsHarness.Failed).Should().Be(1);
        counters.TagCounts.Should().NotBeEmpty().And.OnlyContain(pair => pair.Value == 0, "no counter carries a tag");
    }

    [Fact]
    public async Task No_log_line_metric_tag_or_span_of_a_provision_a_refusal_or_a_failure_holds_the_canary_identity_or_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await IdentityOpsHarness.MigratedDatabaseAsync(pg, ct);
        var canarySubject = IdentityOpsHarness.NewSubject("canary-sub");
        var canaryTenant = IdentityOpsHarness.NewTenant();
        var otherTenant = IdentityOpsHarness.NewTenant();
        var logger = new CapturingLogger();
        var stopped = new List<Activity>();
        using var listener = ListenToModule(stopped);
        var resolver = IdentityOpsHarness.Resolver(owner, logger);

        var provisioned = await resolver.ResolveOrProvisionAsync(canaryTenant, canarySubject, ct);
        await resolver.ResolveOrProvisionAsync(otherTenant, canarySubject, ct);
        var unreachable = IdentityOpsHarness.Resolver("Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder", logger);
        var failing = () => unreachable.ResolveOrProvisionAsync(canaryTenant, canarySubject, ct);
        await failing.Should().ThrowAsync<Exception>();

        var canaries = new[]
        {
            canarySubject.Value,
            canaryTenant.TenantId.Value.ToString("D"),
            otherTenant.TenantId.Value.ToString("D"),
            provisioned.Person.ToCanonicalString(),
        };
        List<string> spanText;
        lock (stopped)
        {
            spanText = [.. stopped.Select(activity => string.Join(
                " | ",
                new[] { activity.OperationName, activity.DisplayName, activity.Source.Name, activity.StatusDescription ?? string.Empty }
                    .Concat(activity.TagObjects.Select(tag => $"{tag.Key}={tag.Value}"))
                    .Concat(activity.Baggage.Select(item => $"{item.Key}={item.Value}"))
                    .Concat(activity.Events.Select(item => item.Name))))];
        }

        logger.Lines.Should().NotBeEmpty("the provision and the refusal each log one fixed line");
        foreach (var canary in canaries)
        {
            logger.Lines.Should().NotContain(line => line.Contains(canary, StringComparison.OrdinalIgnoreCase), "a log line holds a personal value");
            spanText.Should().NotContain(text => text.Contains(canary, StringComparison.OrdinalIgnoreCase), "a span holds a personal value");
        }

        spanText.Should().HaveCount(3);
        stopped.SelectMany(a => a.TagObjects).Select(tag => tag.Key).Distinct().Should().Equal("decisya.identity_ops.result");
        stopped.SelectMany(a => a.TagObjects).Select(tag => tag.Value?.ToString()).Should().BeEquivalentTo(["provisioned", "refused", "error"]);
    }
}
