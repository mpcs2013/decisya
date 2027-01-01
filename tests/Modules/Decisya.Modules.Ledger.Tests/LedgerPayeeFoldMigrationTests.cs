using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #478, G2 R-478-4 and G3 M478-04, against a real Postgres 18 database migrated by the real runner:
/// <c>FoldPayeeSearchKey</c> keys the payees of both spaces that existed before it, changes no payee id, name or
/// transaction, adds no grant, extension or function, and its <c>Down</c> restores <c>name_key</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerPayeeFoldMigrationTests(PostgresFixture pg)
{
    private const string Previous = "AddTransactionSearch";

    private static readonly (string Name, string Typed, string Key)[] Payees =
    [
        ("Caf\u00E9 Noord", "cafe", "cafe noord"),
        ("Joa\u0303o", "joao", "joao"),
        ("S\u00F8ren Stra\u00DFe", "soren strasse", "soren strasse"),
    ];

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

    private static async Task<List<string>> ObjectsAsync(LedgerHarness h, CancellationToken ct) =>
    [
        .. await h.QueryAsOwnerAsync("SELECT 'extension ' || extname FROM pg_extension ORDER BY 1", ct),
        "ledger functions " + await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'ledger'", ct),
    ];

    /// <summary>The payees' key columns as "name|generated kind|nullable"; "s" is a stored generated column.</summary>
    private static Task<List<string>> KeyColumnsAsync(LedgerHarness h, CancellationToken ct) =>
        h.QueryAsOwnerAsync(
            "SELECT attname || '|' || attgenerated::text || '|' || (NOT attnotnull)::text FROM pg_attribute " +
            "WHERE attrelid = 'ledger.payees'::regclass AND attname IN ('name_key', 'search_key') AND NOT attisdropped ORDER BY 1", ct);

    private static async Task<List<string>> DataAsync(LedgerHarness h, CancellationToken ct) =>
    [
        .. await h.QueryAsOwnerAsync(
            "SELECT 'p|' || id::text || '|' || tenant_id::text || '|' || encode(convert_to(name, 'UTF8'), 'hex') FROM ledger.payees ORDER BY 1", ct),
        .. await h.QueryAsOwnerAsync("SELECT 't|' || t.xmin::text || '|' || t::text FROM ledger.transactions t ORDER BY 1", ct),
    ];

    private static async Task<Guid> SeedSpaceAsync(LedgerHarness h, TenantId tenant, string name, Guid account, CancellationToken ct)
    {
        var payee = Guid.CreateVersion7();
        var transaction = Guid.CreateVersion7();
        await h.ExecuteAsOwnerAsync(
            "INSERT INTO ledger.payees (id, tenant_id, name, created_at) " +
            $"VALUES ('{payee:D}', '{tenant.Value:D}', '{name}', now())", ct);
        await h.ExecuteAsOwnerAsync(
            "INSERT INTO ledger.transactions (id, tenant_id, account_id, kind, payee_id, occurred_on, amount_minor, currency, note, " +
            "created_by, last_edited_by, created_at, version, deleted_at, undo_until, undo_extensions) " +
            $"VALUES ('{transaction:D}', '{tenant.Value:D}', '{account:D}', 'ordinary', '{payee:D}', '2026-12-02', -1250, 'EUR', NULL, " +
            "gen_random_uuid(), gen_random_uuid(), now(), 1, NULL, NULL, 0)", ct);
        return transaction;
    }

    [Fact]
    public async Task Payees_of_two_spaces_stored_before_the_change_are_found_after_it_and_nothing_else_changes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        var grants = await GrantsAsync(h, ct);
        grants.Should().Contain("ledger.payees|SELECT|NO").And.Contain("column grants|0");
        var objects = await ObjectsAsync(h, ct);

        await MigrateAsync(h, Previous, ct);
        (await KeyColumnsAsync(h, ct)).Should().Equal("name_key|s|false");
        (await GrantsAsync(h, ct)).Should().Equal(grants, "Down grants nothing");

        var seeded = new Dictionary<(TenantId, string), Guid>();
        foreach (var tenant in new[] { Space, OtherSpace })
        {
            var account = Guid.CreateVersion7();
            await h.ExecuteAsOwnerAsync(
                "INSERT INTO ledger.accounts (id, tenant_id, name, currency, opening_balance_minor, opening_date, created_at) " +
                $"VALUES ('{account:D}', '{tenant.Value:D}', 'Everyday', 'EUR', 0, NULL, now())", ct);
            foreach (var (name, typed, _) in Payees)
            {
                seeded.Add((tenant, typed), await SeedSpaceAsync(h, tenant, name, account, ct));
            }
        }

        var data = await DataAsync(h, ct);
        const string oldKeys = "SELECT id::text || '|' || name_key FROM ledger.payees ORDER BY 1";
        var before = await h.QueryAsOwnerAsync(oldKeys, ct);
        before.Should().HaveCount(6);

        // The normal migration step: the pending migration, then the role grants.
        await h.RunMigratorAsync(ct);

        (await KeyColumnsAsync(h, ct)).Should().Equal("search_key|s|false");
        (await h.QueryAsOwnerAsync("SELECT search_key FROM ledger.payees ORDER BY search_key", ct))
            .Should().Equal("cafe noord", "cafe noord", "joao", "joao", "soren strasse", "soren strasse");
        (await DataAsync(h, ct)).Should().Equal(data, "no payee id or name and no transaction row changes");
        (await GrantsAsync(h, ct)).Should().Equal(grants);
        (await ObjectsAsync(h, ct)).Should().Equal(objects, "no extension and no function");
        await h.RunMigratorAsync(ct);
        (await GrantsAsync(h, ct)).Should().Equal(grants, "a re-run changes no grant");

        foreach (var ((tenant, typed), transaction) in seeded)
        {
            PayeeSearchText.TryCreate(typed, out var payee).Should().BeTrue();
            using var scope = h.Scope(tenant);
            var result = await scope.ServiceProvider.GetRequiredService<TransactionSearchQueries>()
                .SearchAsync(new TransactionSearch(null, payee, CategoryFilterKind.Any, null, null, null, null, 50, null), ct);

            result.Outcome.Should().Be(TransactionSearchOutcome.Succeeded, typed);
            result.Page!.Items.Select(i => i.Id).Should().Equal([transaction], typed);
            result.Page.Count.Should().Be(1, typed);
        }

        await using (var role = new NpgsqlConnection(h.ServiceConnectionString))
        {
            await role.OpenAsync(ct);
            await using var update = new NpgsqlCommand("UPDATE ledger.payees SET search_key = 'x'", role);
            var write = () => update.ExecuteNonQueryAsync(ct);
            (await write.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("428C9");
        }

        await MigrateAsync(h, Previous, ct);
        (await KeyColumnsAsync(h, ct)).Should().Equal("name_key|s|false");
        (await h.QueryAsOwnerAsync(oldKeys, ct)).Should().Equal(before, "Down restores name_key with its expression");
    }
}
