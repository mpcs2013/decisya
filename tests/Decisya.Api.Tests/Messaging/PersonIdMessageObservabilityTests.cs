using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Decisya.ServiceDefaults.Logging;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Wolverine;

namespace Decisya.Api.Tests.Messaging;

/// <summary>
/// Issue #402, the message halves of G1 Story 5 and G2 rules R-P14 and R-P15 (G3 M402-04): a real message with a canary person id,
/// sent through the stamping bus and handled by a real generated chain.
/// (1) The handler's <c>user_id</c> enrichment is the keyed hash of the person id under the label <c>decisya.person_id.v1</c>,
/// computed here independently from the configured key, so it equals the hash a request of the same person gets (the request half is
/// <c>PersonIdLoggingTests</c>), and it is neither the person text nor the old identity-label hash.
/// (2) A <c>MeterListener</c> over every instrument and an <c>ActivityListener</c> over every source, running while the message is
/// handled, see no tag value, display name or baggage item that holds the person id in any spelling.
/// </summary>
[Trait("Category", "Unit")]
[Collection(ChainHostDefinition.Name)]
public class PersonIdMessageObservabilityTests(ChainHostFixture fixture)
{
    private static readonly TenantId Tenant = TenantId.Parse("018f2c9e-6b7a-7c3e-8b1a-2f3c4d5e6f70");

    private MessagingHost Host => fixture.Host!;

    private static string Mac(byte[] key, string text) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));

    private static string[] Spellings(PersonId person)
    {
        var canonical = person.ToCanonicalString();
        return [canonical, canonical.Replace("-", string.Empty, StringComparison.Ordinal), canonical.ToUpperInvariant()];
    }

    [Fact]
    public async Task The_same_holds_for_a_message_user_id_is_the_person_hash_under_the_person_label()
    {
        var person = PersonId.New();
        var key = Convert.FromBase64String(Host.Services.GetRequiredService<IOptions<DecisyaObservabilityOptions>>().Value.UserIdHashKey!);
        var label = "message-hash-" + Guid.NewGuid().ToString("N");

        await using (var scope = Host.CallerScope(Tenant, person))
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new ProbeMessage(label), TestContext.Current.CancellationToken);
        }

        var observed = Host.Recorder.Observed.Where(o => o.Label == label).ToList().Should().ContainSingle().Which;
        var canonical = person.ToCanonicalString();
        observed.Person.Should().Be(person);
        observed.EnrichedUserHash.Should().Be(Mac(key, "decisya.person_id.v1\0" + canonical), "user_id is the person-id hash, as for a request");
        observed.EnrichedUserHash.Should().NotBe(Mac(key, "decisya.user_id.v1\0" + canonical), "the person label differs from the identity label");
        observed.EnrichedUserHash.Should().NotContain(canonical);
    }

    [Fact]
    public async Task No_metric_tag_span_tag_or_baggage_value_holds_the_person_id_while_a_canary_message_is_handled()
    {
        var person = PersonId.New();
        var label = "message-telemetry-" + Guid.NewGuid().ToString("N");
        var seen = new ConcurrentQueue<string>();

        void Record(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (var tag in tags)
            {
                seen.Enqueue(Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty);
            }
        }

        using var meters = new MeterListener { InstrumentPublished = (instrument, listener) => listener.EnableMeasurementEvents(instrument) };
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
                    seen.Enqueue(Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty);
                }

                foreach (var item in activity.Baggage)
                {
                    seen.Enqueue(item.Value ?? string.Empty);
                }
            },
        };
        ActivitySource.AddActivityListener(activities);

        await using (var scope = Host.CallerScope(Tenant, person))
        {
            await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeAsync(new ProbeMessage(label), TestContext.Current.CancellationToken);
        }

        Host.Recorder.Observed.Should().Contain(o => o.Label == label, "the canary message was handled");
        foreach (var canary in Spellings(person))
        {
            seen.Should().NotContain(value => value.Contains(canary, StringComparison.OrdinalIgnoreCase), "no telemetry tag, display name or baggage carries the person id");
        }
    }
}
