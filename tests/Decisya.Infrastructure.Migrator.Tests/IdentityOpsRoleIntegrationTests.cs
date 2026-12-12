using System.Globalization;
using System.Security.Cryptography;
using Decisya.Modules.Entitlements;
using Decisya.Modules.IdentityOps;
using Decisya.Modules.Ledger;
using Decisya.Modules.Tenancy;
using Decisya.TestInfrastructure;
using Npgsql;

namespace Decisya.Infrastructure.Migrator.Tests;

/// <summary>
/// Issue #401, G1 Story 5 scenario 4, G2 rule R-P18 and G3 S401-04, against a real Postgres 18 database migrated by
/// <c>MigrationRunner.RunAsync</c>. <c>decisya_identity_ops</c> holds exactly USAGE on schema <c>identity_ops</c> and SELECT and
/// INSERT on <c>identity_links</c> (UPDATE, DELETE, TRUNCATE and every DDL fail with 42501), reads no other schema and not the
/// history table; no other application role holds anything in <c>identity_ops</c>, including after a run that finds another
/// module role granted <c>SELECT</c> there; all of it is the same after a second run; and the audit grants are unchanged.
/// </summary>
[Trait("Category", "Integration")]
[Collection(MigratorClusterCollectionDefinition.Name)]
public sealed class IdentityOpsRoleIntegrationTests(PostgresFixture pg)
{
    private const string Links = "identity_ops.identity_links";

    private static readonly string[] TablePrivileges =
        ["SELECT", "INSERT", "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER", "MAINTAIN"];

    private static string NewPassword() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));

    private sealed record Provisioned(string Owner, string TenancyPassword, string EntitlementsPassword, string LedgerPassword, string IdentityOpsPassword)
    {
        public string AsIdentityOps =>
            new NpgsqlConnectionStringBuilder(Owner) { Username = IdentityOpsModule.DatabaseRole, Password = IdentityOpsPassword }.ConnectionString;
    }

    private async Task<Provisioned> ProvisionAsync(CancellationToken cancellationToken)
    {
        var owner = await pg.CreateEmptyDatabaseAsync(cancellationToken);
        var provisioned = new Provisioned(owner, NewPassword(), NewPassword(), NewPassword(), NewPassword());
        await RunAsync(provisioned, cancellationToken);
        return provisioned;
    }

    private static Task RunAsync(Provisioned p, CancellationToken cancellationToken) =>
        MigrationRunner.RunAsync(p.Owner, p.TenancyPassword, p.EntitlementsPassword, p.LedgerPassword, p.IdentityOpsPassword, cancellationToken);

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

#pragma warning disable CA2100 // every call site passes a fixed literal or a string built from module constants.
    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<string>> RowsAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        var rows = new List<string>();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? "NULL");
        }

        return rows;
    }
#pragma warning restore CA2100

    private static async Task AssertInsufficientPrivilegeAsync(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        var act = () => ExecuteAsync(connection, sql, cancellationToken);
        var assertion = await act.Should().ThrowAsync<PostgresException>(sql);
        assertion.Which.SqlState.Should().Be(PostgresErrorCodes.InsufficientPrivilege, sql);
    }

    /// <summary>Every ACL entry that is not the owner's own, over the links table, its history table and the schema.</summary>
    private static async Task<List<string>> AclSnapshotAsync(NpgsqlConnection owner, CancellationToken cancellationToken)
    {
        var lines = await RowsAsync(
            owner,
            "SELECT c.oid::regclass::text || '|' || CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END " +
            "|| '|' || a.privilege_type || '|' || a.is_grantable::text " +
            "FROM pg_class c, aclexplode(c.relacl) a " +
            "WHERE c.oid IN ('identity_ops.identity_links'::regclass, 'identity_ops.\"__EFMigrationsHistory\"'::regclass) AND a.grantee <> c.relowner",
            cancellationToken);

        lines.AddRange(await RowsAsync(
            owner,
            "SELECT 'schema ' || n.nspname || '|' || CASE WHEN a.grantee = 0 THEN 'PUBLIC' ELSE pg_get_userbyid(a.grantee) END " +
            "|| '|' || a.privilege_type || '|' || a.is_grantable::text " +
            "FROM pg_namespace n, aclexplode(n.nspacl) a WHERE n.nspname = 'identity_ops' AND a.grantee <> n.nspowner",
            cancellationToken));

        lines.Add("column grants|" + Convert.ToInt64(
            await ScalarAsync(
                owner,
                "SELECT count(*) FROM pg_attribute WHERE attacl IS NOT NULL AND attrelid = 'identity_ops.identity_links'::regclass",
                cancellationToken),
            CultureInfo.InvariantCulture));

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static List<string> ExpectedAclSnapshot() =>
    [
        $"{Links}|{IdentityOpsModule.DatabaseRole}|INSERT|false",
        $"{Links}|{IdentityOpsModule.DatabaseRole}|SELECT|false",
        $"schema identity_ops|{IdentityOpsModule.DatabaseRole}|USAGE|false",
        "column grants|0",
    ];

    [Fact]
    public async Task Decisya_identity_ops_holds_exactly_USAGE_and_SELECT_INSERT_and_the_same_after_a_second_RunAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var provisioned = await ProvisionAsync(cancellationToken);

        foreach (var pass in new[] { 1, 2 })
        {
            if (pass == 2)
            {
                await RunAsync(provisioned, cancellationToken);
            }

            await using var owner = await OpenAsync(provisioned.Owner, cancellationToken);

            (await AclSnapshotAsync(owner, cancellationToken)).Should().BeEquivalentTo(
                ExpectedAclSnapshot(), $"pass {pass}: decisya_identity_ops's whole ACL, exactly (no history table, nothing for PUBLIC)");

            foreach (var privilege in TablePrivileges)
            {
                (await ScalarAsync(owner, $"SELECT has_table_privilege('{IdentityOpsModule.DatabaseRole}', '{Links}', '{privilege}')", cancellationToken))
                    .Should().Be(privilege is "SELECT" or "INSERT", $"pass {pass}: {privilege} on {Links}");
            }

            (await ScalarAsync(owner, $"SELECT has_schema_privilege('{IdentityOpsModule.DatabaseRole}', 'identity_ops', 'USAGE')", cancellationToken)).Should().Be(true);
            (await ScalarAsync(owner, $"SELECT has_schema_privilege('{IdentityOpsModule.DatabaseRole}', 'identity_ops', 'CREATE')", cancellationToken)).Should().Be(false);
            (await ScalarAsync(owner, $"SELECT has_table_privilege('{IdentityOpsModule.DatabaseRole}', 'identity_ops.\"__EFMigrationsHistory\"', 'SELECT')", cancellationToken))
                .Should().Be(false);
        }
    }

    [Fact]
    public async Task Decisya_identity_ops_can_select_and_insert_but_UPDATE_DELETE_TRUNCATE_DDL_and_other_schemas_fail_with_42501()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var provisioned = await ProvisionAsync(cancellationToken);

        await using var connection = await OpenAsync(provisioned.AsIdentityOps, cancellationToken);
        (await ScalarAsync(connection, "SELECT current_user", cancellationToken)).Should().Be(IdentityOpsModule.DatabaseRole);

        await using (var insert = new NpgsqlCommand(
            $"INSERT INTO {Links} (person_id, tenant_id, identity_id, created_at, linked_at) VALUES (@person, @tenant, @identity, now(), now())", connection))
        {
            insert.Parameters.AddWithValue("person", Guid.NewGuid());
            insert.Parameters.AddWithValue("tenant", Guid.NewGuid());
            insert.Parameters.AddWithValue("identity", "synthetic-" + Guid.NewGuid().ToString("N"));
            (await insert.ExecuteNonQueryAsync(cancellationToken)).Should().Be(1);
        }

        (await ScalarAsync(connection, $"SELECT count(*) FROM {Links}", cancellationToken)).Should().Be(1L);

        string[] forbidden =
        [
            $"UPDATE {Links} SET linked_at = now()",
            $"DELETE FROM {Links}",
            $"TRUNCATE {Links}",
            $"ALTER TABLE {Links} ADD COLUMN probe int",
            $"DROP TABLE {Links}",
            "CREATE TABLE identity_ops.probe_table (id int)",
            "CREATE TABLE public.probe_table (id int)",
            "CREATE SCHEMA probe_schema",
            "SELECT count(*) FROM identity_ops.\"__EFMigrationsHistory\"",
            "SELECT count(*) FROM tenancy.tenants",
            "SELECT count(*) FROM entitlements.trial_grants",
            "SELECT count(*) FROM ledger.accounts",
            "SELECT count(*) FROM audit.audit_records",
            "INSERT INTO audit.audit_records (id) VALUES (gen_random_uuid())",
            "SET ROLE postgres",
        ];

        foreach (var statement in forbidden)
        {
            await AssertInsufficientPrivilegeAsync(connection, statement, cancellationToken);
        }

        await using var owner = await OpenAsync(provisioned.Owner, cancellationToken);
        (await ScalarAsync(owner, $"SELECT count(*) FROM {Links}", cancellationToken)).Should().Be(1L, "the forbidden statements changed nothing");
    }

    [Fact]
    public async Task No_other_application_role_holds_anything_in_identity_ops_and_the_audit_grants_are_unchanged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var provisioned = await ProvisionAsync(cancellationToken);

        await using var owner = await OpenAsync(provisioned.Owner, cancellationToken);
        foreach (var role in new[] { TenancyModule.DatabaseRole, EntitlementsModule.DatabaseRole, LedgerModule.DatabaseRole })
        {
            (await ScalarAsync(owner, $"SELECT has_schema_privilege('{role}', 'identity_ops', 'USAGE')", cancellationToken)).Should().Be(false, role);
            (await ScalarAsync(owner, $"SELECT has_schema_privilege('{role}', 'identity_ops', 'CREATE')", cancellationToken)).Should().Be(false, role);
            foreach (var privilege in TablePrivileges)
            {
                (await ScalarAsync(owner, $"SELECT has_table_privilege('{role}', '{Links}', '{privilege}')", cancellationToken))
                    .Should().Be(false, $"{role} {privilege}");
            }
        }

        // The audit ACL: identity_ops is no writer; Entitlements and Ledger stay writers; Tenancy stays out.
        (await ScalarAsync(owner, $"SELECT has_table_privilege('{IdentityOpsModule.DatabaseRole}', 'audit.audit_records', 'INSERT')", cancellationToken)).Should().Be(false);
        (await ScalarAsync(owner, $"SELECT has_schema_privilege('{IdentityOpsModule.DatabaseRole}', 'audit', 'USAGE')", cancellationToken)).Should().Be(false);
        (await ScalarAsync(owner, $"SELECT has_table_privilege('{EntitlementsModule.DatabaseRole}', 'audit.audit_records', 'INSERT')", cancellationToken)).Should().Be(true);
        (await ScalarAsync(owner, $"SELECT has_table_privilege('{LedgerModule.DatabaseRole}', 'audit.audit_records', 'INSERT')", cancellationToken)).Should().Be(true);
        (await ScalarAsync(owner, $"SELECT has_schema_privilege('{TenancyModule.DatabaseRole}', 'audit', 'USAGE')", cancellationToken)).Should().Be(false);
        foreach (var privilege in TablePrivileges)
        {
            (await ScalarAsync(owner, $"SELECT has_table_privilege('{IdentityOpsModule.DatabaseRole}', 'audit.audit_records', '{privilege}')", cancellationToken))
                .Should().Be(false, $"identity_ops {privilege} on audit");
        }
    }

    /// <summary>G3 S401-04: a re-run converges for every module role, not only for the identity_ops role.</summary>
    [Fact]
    public async Task A_run_that_finds_the_ACL_widened_or_another_module_role_granted_SELECT_narrows_it_again()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var provisioned = await ProvisionAsync(cancellationToken);

        await using (var owner = await OpenAsync(provisioned.Owner, cancellationToken))
        {
            string[] widen =
            [
                $"GRANT USAGE ON SCHEMA identity_ops TO {LedgerModule.DatabaseRole}",
                $"GRANT SELECT ON {Links} TO {LedgerModule.DatabaseRole}",
                $"GRANT ALL ON {Links} TO {TenancyModule.DatabaseRole} WITH GRANT OPTION",
                $"GRANT SELECT ON {Links} TO {EntitlementsModule.DatabaseRole}",
                $"GRANT UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER ON {Links} TO {IdentityOpsModule.DatabaseRole} WITH GRANT OPTION",
                $"GRANT ALL ON identity_ops.\"__EFMigrationsHistory\" TO {IdentityOpsModule.DatabaseRole}",
                $"GRANT UPDATE (linked_at) ON {Links} TO {IdentityOpsModule.DatabaseRole}",
            ];

            foreach (var statement in widen)
            {
                await ExecuteAsync(owner, statement, cancellationToken);
            }

            (await ScalarAsync(owner, $"SELECT has_table_privilege('{LedgerModule.DatabaseRole}', '{Links}', 'SELECT')", cancellationToken)).Should().Be(true, "the pre-seed is really wider");
            (await AclSnapshotAsync(owner, cancellationToken)).Should().NotBeEquivalentTo(ExpectedAclSnapshot());
        }

        await RunAsync(provisioned, cancellationToken);

        await using var ownerAfter = await OpenAsync(provisioned.Owner, cancellationToken);
        (await AclSnapshotAsync(ownerAfter, cancellationToken)).Should().BeEquivalentTo(ExpectedAclSnapshot());
        foreach (var role in new[] { TenancyModule.DatabaseRole, EntitlementsModule.DatabaseRole, LedgerModule.DatabaseRole })
        {
            (await ScalarAsync(ownerAfter, $"SELECT has_table_privilege('{role}', '{Links}', 'SELECT')", cancellationToken)).Should().Be(false, role);
            (await ScalarAsync(ownerAfter, $"SELECT has_schema_privilege('{role}', 'identity_ops', 'USAGE')", cancellationToken)).Should().Be(false, role);
        }
    }

    [Fact]
    public async Task Decisya_identity_ops_carries_no_elevated_attribute_no_role_membership_and_owns_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var provisioned = await ProvisionAsync(cancellationToken);

        await using var owner = await OpenAsync(provisioned.Owner, cancellationToken);

        await using (var rolesCommand = new NpgsqlCommand(
            "SELECT rolsuper, rolcreatedb, rolcreaterole, rolreplication, rolbypassrls, rolinherit FROM pg_roles WHERE rolname = @role", owner))
        {
            rolesCommand.Parameters.AddWithValue("role", IdentityOpsModule.DatabaseRole);
            await using var reader = await rolesCommand.ExecuteReaderAsync(cancellationToken);
            (await reader.ReadAsync(cancellationToken)).Should().BeTrue();

            for (var i = 0; i < reader.FieldCount; i++)
            {
                reader.GetBoolean(i).Should().BeFalse($"pg_roles column {reader.GetName(i)} should be false for {IdentityOpsModule.DatabaseRole}");
            }
        }

        (await ScalarAsync(
            owner,
            $"SELECT count(*) FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.member WHERE r.rolname = '{IdentityOpsModule.DatabaseRole}'",
            cancellationToken)).Should().Be(0L);
        (await ScalarAsync(
            owner,
            $"SELECT count(*) FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE r.rolname = '{IdentityOpsModule.DatabaseRole}'",
            cancellationToken)).Should().Be(0L);

        var stored = (string)(await ScalarAsync(owner, $"SELECT passwd FROM pg_shadow WHERE usename = '{IdentityOpsModule.DatabaseRole}'", cancellationToken))!;
        stored.Should().StartWith("SCRAM-SHA-256$");
        stored.Should().NotContain(provisioned.IdentityOpsPassword);
    }
}
