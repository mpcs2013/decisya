using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Decisya.Modules.Audit.Infrastructure;
using Decisya.Modules.Audit.Infrastructure.Migrations;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.Modules.Tenancy.Infrastructure.Migrations;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace Decisya.Infrastructure.Migrator.Tests;

/// <summary>
/// Issue #402, G2 rule R-P19 (G1 Story 7; G3 F402-02), real Postgres. On empty tables both migrations apply through
/// <c>MigrationRunner</c>: <c>person_id</c> and <c>actor_person_id</c> exist, <c>user_id</c> and <c>actor_user_id</c> do not, and the
/// new unique index exists. On a table holding one synthetic row (seeded after migrating to the previous migration) the runner throws,
/// the innermost <c>PostgresException</c> has SQLSTATE P0001 and exactly the class's <c>RefusalMessage</c> (which equals a pinned copy
/// here); columns, indexes, the row and the migration history are unchanged. A source scan shows neither migration nor either
/// generated script holds a delete, update, truncate, <c>DeleteData</c>, <c>UpdateData</c>, <c>suppressTransaction: true</c> or
/// <c>CONCURRENTLY</c>, with a red fixture for each. The messages hold no single quote and name their table; the runbook they name has
/// the heading.
/// </summary>
[Trait("Category", "Integration")]
[Collection(MigratorClusterCollectionDefinition.Name)]
public sealed class PersonIdMigrationGuardTests(PostgresFixture pg)
{
    private const string TenancyPrevious = "20260928183850_AddTenantsAndMemberships";
    private const string AuditPrevious = "20261207195202_AddLedgerAccountCorrectDeleteActions";
    private const string TenancyMigration = "20261212115836_KeyMembershipsByPersonId";
    private const string AuditMigration = "20261212115925_KeyAuditActorByPersonId";

    // Pinned copies (G2 N-4, verbatim): a change to the shipped text must change these on purpose.
    private const string PinnedMembershipsMessage =
        "Migration KeyMembershipsByPersonId refused: tenancy.memberships is not empty. Decisya never rewrites or deletes membership rows to change their key (ADR-0028). If every row is synthetic, recreate the development database empty (docs/runbooks/development-database.md, Recreate the development database empty) and run the Migrator again. If any row belongs to a real person, stop: a migration plan needs its own ADR first (ADR-0028 decision 13).";

    private const string PinnedAuditMessage =
        "Migration KeyAuditActorByPersonId refused: audit.audit_records is not empty. Audit records are append-only and are never rewritten or deleted (ADR-0013, ADR-0028). If every row is synthetic, recreate the development database empty (docs/runbooks/development-database.md, Recreate the development database empty) and run the Migrator again. If any row belongs to a real person, stop: a migration plan needs its own ADR first (ADR-0028 decision 13).";

    private static string NewPassword() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));

    private static Task RunAsync(string owner, CancellationToken ct) =>
        MigrationRunner.RunAsync(owner, NewPassword(), NewPassword(), NewPassword(), NewPassword(), ct);

    private static async Task MigrateTenancyAsync(string owner, string? target, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<TenancyDbContext>();
        TenancyDbContextOptions.Configure(options, owner);
        await using var db = new TenancyDbContext(options.Options, new TestCurrentTenant());
        await db.GetService<IMigrator>().MigrateAsync(target, ct);
    }

    private static async Task MigrateAuditAsync(string owner, string? target, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<AuditDbContext>();
        AuditDbContextOptions.Configure(options, owner);
        await using var db = new AuditDbContext(options.Options, new TestCurrentTenant());
        await db.GetService<IMigrator>().MigrateAsync(target, ct);
    }

    private static async Task<List<string>> RowsAsync(string owner, string sql, CancellationToken ct)
    {
        var values = new List<string>();
        await using var connection = new NpgsqlConnection(owner);
        await connection.OpenAsync(ct);
#pragma warning disable CA2100 // every call site passes a fixed literal.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            values.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);
        }

        return values;
    }

    private static async Task ExecuteAsync(string owner, string sql, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(owner);
        await connection.OpenAsync(ct);
#pragma warning disable CA2100 // every call site passes a fixed literal.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(ct);
    }

    private static string ColumnsSql(string schema, string table) =>
        $"SELECT column_name FROM information_schema.columns WHERE table_schema = '{schema}' AND table_name = '{table}' ORDER BY column_name";

    private static string IndexesSql(string schema, string table) =>
        $"SELECT indexname FROM pg_indexes WHERE schemaname = '{schema}' AND tablename = '{table}' ORDER BY indexname";

    private const string HistoryTenancy = "SELECT \"MigrationId\" FROM tenancy.\"__EFMigrationsHistory\" ORDER BY 1";
    private const string HistoryAudit = "SELECT \"MigrationId\" FROM audit.\"__EFMigrationsHistory\" ORDER BY 1";

    // ---- empty tables: both apply ----

    [Fact]
    public async Task On_empty_tables_both_migrations_apply_and_the_person_columns_replace_the_identity_columns()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await pg.CreateEmptyDatabaseAsync(ct);

        await RunAsync(owner, ct);

        var memberships = await RowsAsync(owner, ColumnsSql("tenancy", "memberships"), ct);
        memberships.Should().Contain("person_id").And.NotContain("user_id");
        (await RowsAsync(owner, IndexesSql("tenancy", "memberships"), ct)).Should().Contain("ux_memberships_tenant_person").And.NotContain("ux_memberships_tenant_user");
        var audit = await RowsAsync(owner, ColumnsSql("audit", "audit_records"), ct);
        audit.Should().Contain("actor_person_id").And.NotContain("actor_user_id");
        (await RowsAsync(owner, HistoryTenancy, ct)).Should().Contain(TenancyMigration);
        (await RowsAsync(owner, HistoryAudit, ct)).Should().Contain(AuditMigration);
        (await RowsAsync(owner, "SELECT data_type FROM information_schema.columns WHERE table_schema = 'tenancy' AND table_name = 'memberships' AND column_name = 'person_id'", ct))
            .Should().Equal("uuid");
        (await RowsAsync(owner, "SELECT data_type FROM information_schema.columns WHERE table_schema = 'audit' AND table_name = 'audit_records' AND column_name = 'actor_person_id'", ct))
            .Should().Equal("uuid");
    }

    [Fact]
    public async Task The_new_checks_refuse_the_nil_uuid_on_both_tables()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await pg.CreateEmptyDatabaseAsync(ct);
        await RunAsync(owner, ct);
        await ExecuteAsync(owner, "INSERT INTO tenancy.tenants (tenant_id, created_at) VALUES ('7c9e6679-7425-40de-944b-e07fc1f90ae7', now())", ct);

        var membership = () => ExecuteAsync(
            owner,
            "INSERT INTO tenancy.memberships (id, tenant_id, person_id, role, created_at) VALUES (gen_random_uuid(), '7c9e6679-7425-40de-944b-e07fc1f90ae7', '00000000-0000-0000-0000-000000000000', 'Owner', now())",
            ct);
        var record = () => ExecuteAsync(
            owner,
            "INSERT INTO audit.audit_records (id, tenant_id, occurred_at, actor_person_id, action, outcome) VALUES (gen_random_uuid(), gen_random_uuid(), now(), '00000000-0000-0000-0000-000000000000', 'entitlements.trial.start', 'succeeded')",
            ct);

        (await membership.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
        (await record.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation);
    }

    // ---- one synthetic row: refused, nothing changes ----

    [Fact]
    public async Task A_membership_row_makes_the_runner_throw_with_the_fixed_message_and_changes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await pg.CreateEmptyDatabaseAsync(ct);
        await MigrateTenancyAsync(owner, TenancyPrevious, ct);
        await ExecuteAsync(owner, "INSERT INTO tenancy.tenants (tenant_id, created_at) VALUES ('7c9e6679-7425-40de-944b-e07fc1f90ae7', now())", ct);
        await ExecuteAsync(
            owner,
            "INSERT INTO tenancy.memberships (id, tenant_id, user_id, role, created_at) VALUES (gen_random_uuid(), '7c9e6679-7425-40de-944b-e07fc1f90ae7', 'synthetic-sub', 'Owner', now())",
            ct);
        var columns = await RowsAsync(owner, ColumnsSql("tenancy", "memberships"), ct);
        var indexes = await RowsAsync(owner, IndexesSql("tenancy", "memberships"), ct);
        var rows = await RowsAsync(owner, "SELECT md5(t::text) FROM tenancy.memberships t", ct);
        var history = await RowsAsync(owner, HistoryTenancy, ct);

        var act = () => RunAsync(owner, ct);

        var thrown = await act.Should().ThrowAsync<Exception>();
        var postgres = Innermost(thrown.Which);
        postgres.SqlState.Should().Be("P0001");
        postgres.MessageText.Should().Be(KeyMembershipsByPersonId.RefusalMessage).And.Be(PinnedMembershipsMessage);
        (await RowsAsync(owner, ColumnsSql("tenancy", "memberships"), ct)).Should().Equal(columns);
        (await RowsAsync(owner, IndexesSql("tenancy", "memberships"), ct)).Should().Equal(indexes);
        (await RowsAsync(owner, "SELECT md5(t::text) FROM tenancy.memberships t", ct)).Should().Equal(rows, "the row is untouched");
        (await RowsAsync(owner, HistoryTenancy, ct)).Should().Equal(history).And.NotContain(TenancyMigration);
    }

    [Fact]
    public async Task An_audit_record_makes_the_runner_throw_with_the_fixed_message_and_changes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        var owner = await pg.CreateEmptyDatabaseAsync(ct);
        await MigrateTenancyAsync(owner, null, ct);
        await MigrateAuditAsync(owner, AuditPrevious, ct);
        await ExecuteAsync(
            owner,
            "INSERT INTO audit.audit_records (id, tenant_id, occurred_at, actor_user_id, action, outcome) VALUES (gen_random_uuid(), gen_random_uuid(), now(), 'synthetic-sub', 'entitlements.trial.start', 'succeeded')",
            ct);
        var columns = await RowsAsync(owner, ColumnsSql("audit", "audit_records"), ct);
        var indexes = await RowsAsync(owner, IndexesSql("audit", "audit_records"), ct);
        var rows = await RowsAsync(owner, "SELECT md5(t::text) FROM audit.audit_records t", ct);
        var history = await RowsAsync(owner, HistoryAudit, ct);

        var act = () => RunAsync(owner, ct);

        var thrown = await act.Should().ThrowAsync<Exception>();
        var postgres = Innermost(thrown.Which);
        postgres.SqlState.Should().Be("P0001");
        postgres.MessageText.Should().Be(KeyAuditActorByPersonId.RefusalMessage).And.Be(PinnedAuditMessage);
        (await RowsAsync(owner, ColumnsSql("audit", "audit_records"), ct)).Should().Equal(columns);
        (await RowsAsync(owner, IndexesSql("audit", "audit_records"), ct)).Should().Equal(indexes);
        (await RowsAsync(owner, "SELECT md5(t::text) FROM audit.audit_records t", ct)).Should().Equal(rows, "the record is untouched");
        (await RowsAsync(owner, HistoryAudit, ct)).Should().Equal(history).And.NotContain(AuditMigration);
    }

    private static PostgresException Innermost(Exception exception)
    {
        var found = new List<PostgresException>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                found.Add(postgres);
            }
        }

        found.Should().NotBeEmpty("the refusal reaches the caller as a PostgresException somewhere in the chain");
        return found[^1];
    }

    // ---- source scan (F402-02) ----

    private static readonly (string Name, Regex Pattern)[] Forbidden =
    [
        ("DELETE FROM", new Regex(@"\bDELETE\s+FROM\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))),
        ("UPDATE .. SET", new Regex(@"\bUPDATE\s+[\w.""]+\s+SET\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))),
        ("TRUNCATE", new Regex(@"\bTRUNCATE\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))),
        ("DeleteData", new Regex(@"\bDeleteData\b", RegexOptions.None, TimeSpan.FromSeconds(2))),
        ("UpdateData", new Regex(@"\bUpdateData\b", RegexOptions.None, TimeSpan.FromSeconds(2))),
        ("suppressTransaction: true", new Regex(@"suppressTransaction\s*:\s*true", RegexOptions.None, TimeSpan.FromSeconds(2))),
        ("CONCURRENTLY", new Regex(@"\bCONCURRENTLY\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))),
    ];

    private static List<string> ScanProblems(string file, string text) =>
        [.. Forbidden.Where(f => f.Pattern.IsMatch(text)).Select(f => $"{file} contains {f.Name}")];

    private static string[] ScannedFiles() =>
    [
        RepoPaths.Find(Path.Combine("src", "Modules", "Tenancy", "Decisya.Modules.Tenancy", "Infrastructure", "Migrations", TenancyMigration + ".cs")),
        RepoPaths.Find(Path.Combine("src", "Modules", "Audit", "Decisya.Modules.Audit", "Infrastructure", "Migrations", AuditMigration + ".cs")),
        RepoPaths.Find(Path.Combine("deploy", "sql", "tenancy", TenancyMigration + ".sql")),
        RepoPaths.Find(Path.Combine("deploy", "sql", "audit", AuditMigration + ".sql")),
    ];

    [Trait("Category", "Unit")]
    [Fact]
    public void Neither_migration_nor_either_generated_script_deletes_updates_truncates_or_runs_outside_the_transaction()
    {
        var problems = ScannedFiles().SelectMany(file => ScanProblems(Path.GetFileName(file), File.ReadAllText(file))).ToList();

        problems.Should().BeEmpty(string.Join("; ", problems));
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void Each_generated_script_shows_the_guard_block_inside_the_EF_wrapper()
    {
        foreach (var file in ScannedFiles().Where(f => f.EndsWith(".sql", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);

            text.Should().Contain("$guard$").And.Contain("P0001").And.Contain("LOCK TABLE");
            text.IndexOf("$guard$", StringComparison.Ordinal).Should().BeGreaterThan(text.IndexOf("$EF$", StringComparison.Ordinal), Path.GetFileName(file));
        }
    }

    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("DELETE FROM tenancy.memberships;", "DELETE FROM")]
    [InlineData("UPDATE tenancy.memberships SET role = 'x';", "UPDATE .. SET")]
    [InlineData("TRUNCATE tenancy.memberships;", "TRUNCATE")]
    [InlineData("migrationBuilder.DeleteData(", "DeleteData")]
    [InlineData("migrationBuilder.UpdateData(", "UpdateData")]
    [InlineData("migrationBuilder.CreateIndex(name: \"x\", suppressTransaction: true)", "suppressTransaction: true")]
    [InlineData("CREATE INDEX CONCURRENTLY ix ON t (c);", "CONCURRENTLY")]
    public void Red_each_forbidden_shape_is_reported(string text, string expected)
    {
        ScanProblems("fixture.sql", text).Should().ContainSingle().Which.Should().EndWith(expected);
    }

    // ---- the messages ----

    [Trait("Category", "Unit")]
    [Fact]
    public void Each_message_has_no_single_quote_names_its_table_and_points_at_a_runbook_with_the_heading()
    {
        KeyMembershipsByPersonId.RefusalMessage.Should().NotContain("'").And.Contain("tenancy.memberships");
        KeyAuditActorByPersonId.RefusalMessage.Should().NotContain("'").And.Contain("audit.audit_records");
        var runbook = File.ReadAllText(RepoPaths.Find(Path.Combine("docs", "runbooks", "development-database.md")));

        foreach (var message in new[] { KeyMembershipsByPersonId.RefusalMessage, KeyAuditActorByPersonId.RefusalMessage })
        {
            message.Should().Contain("docs/runbooks/development-database.md").And.Contain("Recreate the development database empty");
            message.Should().Contain("ADR-0028 decision 13", "the last sentence stops anyone with real records from deleting them");
        }

        runbook.Should().Contain("## Recreate the development database empty");
    }
}
