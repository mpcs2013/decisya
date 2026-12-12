using System.Diagnostics.Metrics;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401: sums the three tagless <c>Decisya.IdentityOps</c> counters for as long as it lives, and remembers the largest tag count
/// it saw (0 means no counter carried a tag). The meter is process-wide, so the tests that read it run in
/// <see cref="RealIdentityOpsTestGroup"/>, alone.
/// </summary>
internal sealed class IdentityOpsCounterProbe : IDisposable
{
    internal const string Provisioned = "decisya.identity_ops.persons.provisioned";
    internal const string Refused = "decisya.identity_ops.persons.refused";
    internal const string Failed = "decisya.identity_ops.resolutions.failed";

    private readonly MeterListener _listener = new();
    private readonly Dictionary<string, long> _totals = [];
    private readonly object _gate = new();
    private int _maximumTags;

    public IdentityOpsCounterProbe()
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (string.Equals(instrument.Meter.Name, "Decisya.IdentityOps", StringComparison.Ordinal))
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            lock (_gate)
            {
                _totals[instrument.Name] = _totals.GetValueOrDefault(instrument.Name) + value;
                _maximumTags = Math.Max(_maximumTags, tags.Length);
            }
        });
        _listener.Start();
    }

    public long Total(string instrument)
    {
        lock (_gate)
        {
            return _totals.GetValueOrDefault(instrument);
        }
    }

    public int MaximumTags
    {
        get
        {
            lock (_gate)
            {
                return _maximumTags;
            }
        }
    }

    public void Dispose() => _listener.Dispose();
}

/// <summary>Tests that read the process-wide IdentityOps counters, or alter a cluster-wide role, run alone (never beside another Api test).</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealIdentityOpsTestGroup
{
    public const string Name = "Api tests on the real identity_ops resolver";
}
