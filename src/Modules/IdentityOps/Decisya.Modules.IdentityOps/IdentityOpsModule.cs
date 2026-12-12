using System.Diagnostics;
using System.Diagnostics.Metrics;
using Decisya.Modules.IdentityOps.Application;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.IdentityOps;

/// <summary>Registers the IdentityOps module (schema <c>identity_ops</c>; issue #401, ADR-0028).</summary>
public static class IdentityOpsModule
{
    /// <summary>Name of the module's <see cref="ActivitySource"/> and <see cref="Meter"/>.</summary>
    public const string TelemetryName = "Decisya.IdentityOps";

    /// <summary>The module's Postgres schema.</summary>
    public const string Schema = "identity_ops";

    /// <summary>The least-privilege database role the API connects as: SELECT and INSERT on the schema, nothing else.</summary>
    public const string DatabaseRole = "decisya_identity_ops";

    /// <summary>The module's one table.</summary>
    public const string LinksTable = "identity_links";

    internal static readonly ActivitySource ActivitySource = new(TelemetryName);

    internal static readonly Meter Meter = new(TelemetryName);

    /// <summary>
    /// Adds <see cref="IPersonResolver"/> (scoped) and the singleton <c>DbContextOptions</c> it builds its own
    /// context from, with the pool and timeout limits of <c>IdentityOpsConnection.Limit</c> applied over the
    /// given string. <see cref="Infrastructure.IdentityOpsDbContext"/> itself is <b>not</b> registered: only the
    /// resolver constructs it, over a scope passed to it.
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="connectionString"/> is null or blank. The message never includes the connection string itself.</exception>
    public static IServiceCollection AddIdentityOpsModule(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Missing required configuration key: ConnectionStrings:identity_ops.");
        }

        var limited = IdentityOpsConnection.Limit(connectionString);

        services.AddSingleton(serviceProvider =>
        {
            var builder = new DbContextOptionsBuilder<IdentityOpsDbContext>();
            IdentityOpsDbContextOptions.Configure(builder, limited);
            builder.UseLoggerFactory(serviceProvider.GetRequiredService<ILoggerFactory>());
            return builder.Options;
        });

        services.AddScoped<IPersonResolver, PersonResolver>();

        return services;
    }
}
