using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Decisya.Modules.Ledger.Infrastructure;

/// <summary>
/// The one place <see cref="LedgerDbContext"/>'s <c>UseNpgsql</c> options are built (issue #341, G2): the API
/// registration (<see cref="LedgerModule.AddLedgerModule"/>), the migrator and
/// <see cref="LedgerDesignTimeDbContextFactory"/> all call this, so the migrations history table name and
/// schema can never drift between them. No retrying execution strategy (ADR-0013 point 4: the unit of work is
/// one explicit transaction, and a whole-unit retry would double an audit record).
/// </summary>
public static class LedgerDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        builder.UseNpgsql(WithoutErrorDetail(connectionString), npgsql =>
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", LedgerDbContext.Schema));
    }

    /// <summary>
    /// Forces the Npgsql error-detail switch off whatever the configured string says (issue #413, G3 M413-04 (d)): a
    /// unique-violation detail would carry the payee or note text, which the module now stores. As in
    /// <c>IdentityOpsConnection</c>, this one assignment names the switch only to turn it off. Sensitive-data logging is never enabled.
    /// </summary>
    internal static string WithoutErrorDetail(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            IncludeErrorDetail = false,
        };

        return builder.ConnectionString;
    }
}
