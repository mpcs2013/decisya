using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Ostium.Authentication.Jwt.Testing;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #402, G2 rule R-P15 (G3 F402-03), NFR-95 telemetry half: a <c>MeterListener</c> that enables every instrument of every
/// meter and an <c>ActivityListener</c> that listens to every source (so <c>Decisya.*</c>, <c>Ostium.*</c>, ASP.NET Core and
/// HttpClient are all in) capture, during canary requests on the real Api host with the real resolver and real Postgres, every tag
/// value, display name and baggage item. None contains the canary identity id or the person id (any spelling).
/// The message path (an envelope scope) is covered by <c>EnvelopeRefusalLogScanTests</c> for logs; no handler exports a tag from a
/// person id (a metric tag or span attribute built from a <c>PersonId</c> would need <c>ToCanonicalString</c>, which rule R-P24 pins).
/// </summary>
[Trait("Category", "Integration")]
[Collection(RealIdentityOpsTestGroup.Name)]
public sealed class PersonIdTelemetryTests(TenancyDatabaseFixture database) : IDisposable
{
    private readonly TestTokenIssuer _issuer = DecisyaTestTokens.Create();

    public void Dispose() => _issuer.Dispose();

    [Fact]
    public async Task No_metric_tag_span_tag_or_baggage_value_of_any_source_holds_the_identity_id_or_the_person_id()
    {
        var ct = TestContext.Current.CancellationToken;
        var seen = new ConcurrentQueue<string>();

        void Record(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (var tag in tags)
            {
                seen.Enqueue(Convert.ToString(tag.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
            }
        }

        using var meters = new MeterListener
        {
            InstrumentPublished = (instrument, listener) => listener.EnableMeasurementEvents(instrument),
        };
        meters.SetMeasurementEventCallback<long>((_, _, tags, _) => Record(tags));
        meters.SetMeasurementEventCallback<int>((_, _, tags, _) => Record(tags));
        meters.SetMeasurementEventCallback<double>((_, _, tags, _) => Record(tags));
        meters.SetMeasurementEventCallback<float>((_, _, tags, _) => Record(tags));
        meters.SetMeasurementEventCallback<short>((_, _, tags, _) => Record(tags));
        meters.SetMeasurementEventCallback<byte>((_, _, tags, _) => Record(tags));
        meters.SetMeasurementEventCallback<decimal>((_, _, tags, _) => Record(tags));
        meters.Start();

        using var activities = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                seen.Enqueue(activity.DisplayName);
                seen.Enqueue(activity.OperationName);
                foreach (var tag in activity.TagObjects)
                {
                    seen.Enqueue(Convert.ToString(tag.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
                }

                foreach (var item in activity.Baggage)
                {
                    seen.Enqueue(item.Value ?? string.Empty);
                }
            },
        };
        ActivitySource.AddActivityListener(activities);

        await using var host = await RealIdentityOpsHost.StartAsync(database, _issuer, ct, allModules: true);
        var sub = "sub-" + Guid.NewGuid().ToString("N");
        var tenant = Guid.NewGuid().ToString();
        var token = host.TokenFor(sub, tenant);

        foreach (var path in new[] { RealIdentityOpsHost.PersonPath, "/api/tenancy/me", "/api/whoami", "/api/capabilities", "/api/tenancy/members" })
        {
            using var response = await host.GetAsync(path, token, ct);
            ((int)response.StatusCode).Should().BeLessThan(500, path);
        }

        var people = host.Sink.PeopleOf(sub);
        people.Should().NotBeEmpty();
        var canonical = people[0]!.Value.ToCanonicalString();
        string[] canaries = [sub, canonical, canonical.Replace("-", string.Empty, StringComparison.Ordinal), canonical.ToUpperInvariant()];

        seen.Should().NotBeEmpty("the listeners saw the requests");
        foreach (var canary in canaries)
        {
            seen.Should().NotContain(value => value.Contains(canary, StringComparison.OrdinalIgnoreCase), "no telemetry tag, display name or baggage carries the canary");
        }
    }
}
