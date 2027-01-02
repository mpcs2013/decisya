using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #477, G2 R-477-8 and G3 M477-04 (d), against a real Postgres 18 database migrated by the real runner:
/// <c>AddTransactionSearch</c> gives the payees that existed before it their generated <c>name_key</c>, adds the partial order
/// index, and changes no grant of the <c>decisya_ledger</c> role, neither alone nor after the migrator's role step.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerTransactionSearchMigrationTests(PostgresFixture pg)
{
    private const string Previous = "AddCategoryFavourites";

    // Since #478 a later migration replaces name_key, so this test stops at its own.
    private const string Own = "AddTransactionSearch";

    private static async Task MigrateAsync(LedgerHarness h, string target, CancellationToken ct)
    {
        await using var db = new LedgerDbContext(h.NewOptions(), new TestCurrentTenant());
        await db.GetService<IMigrator>().MigrateAsync(target, ct);
    }

    private static async Task<List<string>> GrantsAsync(LedgerHarness h, CancellationToken ct) =>
    [
        .. await h.QueryAsOwnerAsync(
            "SELECT table_schema || '.' || table_name || '|' || privilege_type || '|' || is_grantable " +
            "FROM information_schema.role_table_grants WHERE grantee = 'decisya_ledger' ORDER BY 1", ct),
        "column grants|" + await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_attribute a JOIN pg_class c ON c.oid = a.attrelid JOIN pg_namespace n ON n.oid = c.relnamespace " +
            "WHERE n.nspname IN ('ledger', 'audit') AND a.attacl IS NOT NULL", ct),
    ];

    private static Task<long> SearchObjectsAsync(LedgerHarness h, CancellationToken ct) =>
        h.CountAsOwnerAsync(
            "SELECT (SELECT count(*) FROM information_schema.columns WHERE table_schema = 'ledger' AND table_name = 'payees' " +
            "AND column_name = 'name_key' AND is_generated = 'ALWAYS' AND is_nullable = 'NO') + " +
            "(SELECT count(*) FROM pg_indexes WHERE schemaname = 'ledger' AND indexname = 'ix_transactions_tenant_live_order' " +
            "AND indexdef LIKE '%(tenant_id, occurred_on, created_at, id) WHERE (deleted_at IS NULL)')", ct);

    [Fact]
    public async Task The_migration_keys_existing_payees_and_leaves_every_grant_of_the_ledger_role_as_it_was()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var expected = await GrantsAsync(h, ct);
        expected.Should().Contain("ledger.payees|SELECT|NO").And.Contain("column grants|0");

        await MigrateAsync(h, Previous, ct);
        (await SearchObjectsAsync(h, ct)).Should().Be(0, "the database stands at the previous migration");
        (await GrantsAsync(h, ct)).Should().Equal(expected, "before the migration");
        await h.ExecuteAsOwnerAsync(
            "INSERT INTO ledger.payees (id, tenant_id, name, created_at) VALUES (gen_random_uuid(), gen_random_uuid(), 'ALBERT Heijn', now())",
            ct);

        await MigrateAsync(h, Own, ct);

        (await SearchObjectsAsync(h, ct)).Should().Be(2, "the generated column and the partial index");
        (await h.QueryAsOwnerAsync("SELECT name_key FROM ledger.payees", ct)).Should().Equal("albert heijn");
        (await GrantsAsync(h, ct)).Should().Equal(expected, "the migration itself grants nothing");

        await h.RunMigratorAsync(ct);
        (await GrantsAsync(h, ct)).Should().Equal(expected, "and the role step after it changes nothing");
    }
}
