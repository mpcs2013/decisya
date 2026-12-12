using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Decisya.Modules.IdentityOps.Application;

/// <summary>
/// The module's instruments (G2 "Telemetry"; Story 8). All three counters are tagless, and the span carries
/// one attribute, the result. There is no user id, person id, tenant id or identity value in any attribute:
/// the platform scope would otherwise appear as a tenant. One counter per outcome replaces a <c>result</c>
/// tag (G3).
/// </summary>
internal static class IdentityOpsTelemetry
{
    public const string SpanName = "IdentityOps.ResolvePerson";
    public const string ResultAttribute = "decisya.identity_ops.result";

    public const string ResultResolved = "resolved";
    public const string ResultProvisioned = "provisioned";
    public const string ResultRefused = "refused";
    public const string ResultError = "error";

    private static readonly Counter<long> Provisioned =
        IdentityOpsModule.Meter.CreateCounter<long>("decisya.identity_ops.persons.provisioned", unit: "{person}");

    private static readonly Counter<long> Refused =
        IdentityOpsModule.Meter.CreateCounter<long>("decisya.identity_ops.persons.refused", unit: "{resolution}");

    private static readonly Counter<long> Failed =
        IdentityOpsModule.Meter.CreateCounter<long>("decisya.identity_ops.resolutions.failed", unit: "{resolution}");

    public static Activity? StartSpan() => IdentityOpsModule.ActivitySource.StartActivity(SpanName);

    public static void RecordProvisioned() => Provisioned.Add(1);

    public static void RecordRefused() => Refused.Add(1);

    public static void RecordFailed() => Failed.Add(1);

    public static void SetResult(Activity? activity, string result) =>
        activity?.SetTag(ResultAttribute, result);
}
