using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

namespace Decisya.Modules.IdentityOps;

/// <summary>Registers the IdentityOps module (schema <c>identity_ops</c>).</summary>
public static class IdentityOpsModule
{
    /// <summary>Name of the module's <see cref="ActivitySource"/> and <see cref="Meter"/>.</summary>
    public const string TelemetryName = "Decisya.IdentityOps";

    internal static readonly ActivitySource ActivitySource = new(TelemetryName);

    internal static readonly Meter Meter = new(TelemetryName);

    /// <summary>Adds the IdentityOps module's services.</summary>
    public static IServiceCollection AddIdentityOpsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
