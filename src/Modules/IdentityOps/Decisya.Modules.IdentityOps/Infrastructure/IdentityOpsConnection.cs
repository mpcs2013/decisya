using Npgsql;

namespace Decisya.Modules.IdentityOps.Infrastructure;

/// <summary>
/// Applies the module's connection limits in code (G2 S334-03; G3 S401-01), whatever the configured string
/// says. Every authenticated request reads <c>identity_ops</c>, so a bounded pool and short timeouts keep an
/// outage or a burst from piling requests up. The Npgsql error-detail switch is forced off, so the redaction of
/// a unique-violation detail (it would carry the identity value) holds by code for this connection. That one
/// assignment is the only place under src that names the switch, and it names it to turn it off: the two
/// ban scans (<c>NoSensitiveEfSwitchesTests</c>, <c>ApiBoundaryTests</c>) need a narrow exception for this
/// file (reported at G4).
/// </summary>
internal static class IdentityOpsConnection
{
    internal const int MaximumPoolSize = 20;
    internal const int MinimumPoolSize = 0;
    internal const int CommandTimeoutSeconds = 5;
    internal const int ConnectTimeoutSeconds = 5;

    public static string Limit(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = true,
            MaxPoolSize = MaximumPoolSize,
            MinPoolSize = MinimumPoolSize,
            CommandTimeout = CommandTimeoutSeconds,
            Timeout = ConnectTimeoutSeconds,
            IncludeErrorDetail = false,
        };

        return builder.ConnectionString;
    }
}
