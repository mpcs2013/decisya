using Npgsql;

namespace Decisya.TestInfrastructure;

/// <summary>
/// Closes the idle Npgsql pools a test host leaves behind (issue #413, pass B2b). Npgsql keys a pool by the exact connection string,
/// and two modules rewrite the string they are given (the ledger forces <c>Include Error Detail=false</c>, identity_ops applies its pool
/// and timeout limits), so a host that clears only the raw string leaves the module's pool open and the shared test server
/// runs out of connections (PostgreSQL 53300). This clears every form one raw string can take. The rewrites below mirror
/// <c>LedgerDbContextOptions.WithoutErrorDetail</c> and <c>IdentityOpsConnection.Limit</c> exactly (same keys, same order), so the
/// rewritten text, and with it the pool key, is identical to the module's.
/// </summary>
public static class NpgsqlPools
{
    /// <summary>
    /// For each non-empty string: clears the pool of the raw string, of the ledger form (error detail off) and of the
    /// identity_ops form (limits applied). A null, blank or unparsable (placeholder) string is skipped.
    /// </summary>
    public static void ClearAllForms(params string?[] connectionStrings)
    {
        ArgumentNullException.ThrowIfNull(connectionStrings);

        foreach (var raw in connectionStrings)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string[] forms;
            try
            {
                forms = [raw, LedgerForm(raw), IdentityOpsForm(raw)];
            }
            catch (ArgumentException)
            {
                continue;
            }

            foreach (var form in forms.Distinct(StringComparer.Ordinal))
            {
                using var connection = new NpgsqlConnection(form);
                NpgsqlConnection.ClearPool(connection);
            }
        }
    }

    // Mirror of LedgerDbContextOptions.WithoutErrorDetail.
    private static string LedgerForm(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString)
        {
            IncludeErrorDetail = false,
        }.ConnectionString;

    // Mirror of IdentityOpsConnection.Limit (MaximumPoolSize 20, MinimumPoolSize 0, CommandTimeout 5, Timeout 5).
    private static string IdentityOpsForm(string connectionString) =>
        new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = true,
            MaxPoolSize = 20,
            MinPoolSize = 0,
            CommandTimeout = 5,
            Timeout = 5,
            IncludeErrorDetail = false,
        }.ConnectionString;
}
