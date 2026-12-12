using System.Diagnostics.Metrics;
using System.Globalization;
using Decisya.Modules.IdentityOps.Application;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Domain;
using Decisya.Modules.IdentityOps.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Testing;
using Npgsql;

namespace Decisya.Modules.IdentityOps.Tests.TestSupport;

/// <summary>
/// Issue #401 test support: a database migrated by the module's own migration (as the owner, the same compiled
/// migration the Migrator runs), a <c>PersonResolver</c> built the way <c>AddIdentityOpsModule</c> builds its options
/// (the connection limits applied by <c>IdentityOpsConnection.Limit</c>), synthetic subjects and a counter listener.
/// </summary>
internal static class IdentityOpsHarness
{
    public static readonly Instant Now = Instant.FromUtc(2026, 12, 10, 9, 0);

    /// <summary>A fresh database with the <c>identity_ops</c> schema migrated. The returned owner connection string is never logged.</summary>
    public static async Task<string> MigratedDatabaseAsync(PostgresFixture pg, CancellationToken cancellationToken)
    {
        var owner = await pg.CreateEmptyDatabaseAsync(cancellationToken);
        var migrationConnection = new NpgsqlConnectionStringBuilder(owner) { Pooling = false }.ConnectionString;

        var options = new DbContextOptionsBuilder<IdentityOpsDbContext>();
        IdentityOpsDbContextOptions.Configure(options, migrationConnection);
        await using var db = new IdentityOpsDbContext(options.Options, new TestCurrentTenant());
        await db.Database.MigrateAsync(cancellationToken);
        return owner;
    }

    public static DbContextOptions<IdentityOpsDbContext> LimitedOptions(string connectionString)
    {
        var builder = new DbContextOptionsBuilder<IdentityOpsDbContext>();
        IdentityOpsDbContextOptions.Configure(builder, IdentityOpsConnection.Limit(connectionString));
        return builder.Options;
    }

    public static PersonResolver Resolver(string connectionString, ILogger<PersonResolver>? logger = null) =>
        new(LimitedOptions(connectionString), new FakeClock(Now), logger ?? NullLogger<PersonResolver>.Instance);

    public static TenantResolution NewTenant() => TenantResolution.For(TenantId.From(Guid.NewGuid()));

    /// <summary>A synthetic identity subject: a fresh random text per call, never a real sub.</summary>
    public static IdentitySubject NewSubject(string prefix = "subject")
    {
        IdentitySubject.TryCreate($"{prefix}-{Guid.NewGuid():N}", out var subject).Should().BeTrue();
        return subject;
    }

    /// <summary>The links of one scope as that scope sees them (through the tenant filter).</summary>
    public static async Task<List<IdentityLink>> LinksAsync(string connectionString, TenantResolution scope, CancellationToken cancellationToken)
    {
        await using var db = new IdentityOpsDbContext(LimitedOptions(connectionString), new TestCurrentTenant { Resolution = scope });
        return await db.Links.AsNoTracking().ToListAsync(cancellationToken);
    }

    /// <summary>Counts the rows for one identity with a plain SQL read as the owner (no tenant filter), to prove what the filter hides.</summary>
    public static async Task<long> RowsForIdentityAsync(string ownerConnectionString, IdentitySubject subject, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(ownerConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT count(*) FROM identity_ops.identity_links WHERE identity_id = @identity", connection);
        command.Parameters.AddWithValue("identity", subject.Value);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    /// <summary>Runs one statement as the owner.</summary>
    public static async Task ExecuteAsync(string ownerConnectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(ownerConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
#pragma warning disable CA2100 // every call site passes a fixed literal or a string built from generated hex.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Counts the IdentityOps counters, with their tags, for as long as it lives.</summary>
    public sealed class CounterListener : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly object _gate = new();

        public CounterListener()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (string.Equals(instrument.Meter.Name, IdentityOpsModule.TelemetryName, StringComparison.Ordinal))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            {
                lock (_gate)
                {
                    Totals[instrument.Name] = Totals.GetValueOrDefault(instrument.Name) + value;
                    TagCounts[instrument.Name] = Math.Max(TagCounts.GetValueOrDefault(instrument.Name), tags.Length);
                }
            });
            _listener.Start();
        }

        public Dictionary<string, long> Totals { get; } = [];

        public Dictionary<string, int> TagCounts { get; } = [];

        public long Total(string instrument)
        {
            lock (_gate)
            {
                return Totals.GetValueOrDefault(instrument);
            }
        }

        public void Dispose() => _listener.Dispose();
    }

    public const string Provisioned = "decisya.identity_ops.persons.provisioned";
    public const string Refused = "decisya.identity_ops.persons.refused";
    public const string Failed = "decisya.identity_ops.resolutions.failed";
}
