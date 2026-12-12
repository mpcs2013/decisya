using Microsoft.EntityFrameworkCore;

namespace Decisya.Modules.IdentityOps.Infrastructure;

/// <summary>
/// The one place <see cref="IdentityOpsDbContext"/>'s <c>UseNpgsql</c> options are built: the module's
/// registration, the migrator and <see cref="IdentityOpsDesignTimeDbContextFactory"/> all call this, so the
/// migrations history table name and schema can never drift. No retrying execution strategy.
/// </summary>
public static class IdentityOpsDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder builder, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        builder.UseNpgsql(connectionString, npgsql =>
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityOpsDbContext.Schema));
    }
}
