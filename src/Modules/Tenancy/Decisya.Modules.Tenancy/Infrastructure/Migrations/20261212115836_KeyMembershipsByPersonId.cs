using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Tenancy.Infrastructure.Migrations;

/// <summary>
/// Keys <c>tenancy.memberships</c> by the person id (ADR-0028): drops <c>user_id</c> and its unique
/// index, adds <c>person_id uuid not null</c> (no default), the check <c>ck_memberships_person_id</c>
/// and the unique index <c>ux_memberships_tenant_person</c>.
/// <para>
/// Guard: the first operation of <c>Up</c> and of <c>Down</c> locks the table (ACCESS EXCLUSIVE) and
/// raises SQLSTATE P0001 with <see cref="RefusalMessage"/> if the table holds any row. A membership
/// row cannot be re-keyed from an identity id to a person id without a mapping that only a reviewed
/// plan may create (ADR-0028 decision 13). EF runs the migration in one transaction, so the refusal
/// rolls back everything and the lock closes the window between the check and the ALTER.
/// </para>
/// <para>
/// Rollback note: <c>Down</c> is supported only on an empty table and the Migrator never runs it.
/// Never delete or rewrite membership rows to make either direction pass (ADR-0028 decision 13).
/// </para>
/// </summary>
public partial class KeyMembershipsByPersonId : Migration
{
    /// <summary>
    /// The fixed refusal text (no single quote, no row value). The guard SQL is built from this
    /// constant, so the text and the SQL cannot drift.
    /// </summary>
    public const string RefusalMessage =
        "Migration KeyMembershipsByPersonId refused: tenancy.memberships is not empty. " +
        "Decisya never rewrites or deletes membership rows to change their key (ADR-0028). " +
        "If every row is synthetic, recreate the development database empty " +
        "(docs/runbooks/development-database.md, Recreate the development database empty) " +
        "and run the Migrator again. " +
        "If any row belongs to a real person, stop: a migration plan needs its own ADR first " +
        "(ADR-0028 decision 13).";

    // Built from RefusalMessage with each single quote doubled (a no-op today: the text has none).
    private static readonly string GuardSql =
        "DO $guard$\n" +
        "BEGIN\n" +
        "    LOCK TABLE tenancy.memberships IN ACCESS EXCLUSIVE MODE;\n" +
        "    IF EXISTS (SELECT 1 FROM tenancy.memberships) THEN\n" +
        "        RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = '" +
        RefusalMessage.Replace("'", "''") + "';\n" +
        "    END IF;\n" +
        "END\n" +
        "$guard$;";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GuardSql);

        migrationBuilder.DropIndex(
            name: "ux_memberships_tenant_user",
            schema: "tenancy",
            table: "memberships");

        migrationBuilder.DropColumn(
            name: "user_id",
            schema: "tenancy",
            table: "memberships");

        migrationBuilder.AddColumn<Guid>(
            name: "person_id",
            schema: "tenancy",
            table: "memberships",
            type: "uuid",
            nullable: false);

        migrationBuilder.AddCheckConstraint(
            name: "ck_memberships_person_id",
            schema: "tenancy",
            table: "memberships",
            sql: "person_id <> '00000000-0000-0000-0000-000000000000'::uuid");

        migrationBuilder.CreateIndex(
            name: "ux_memberships_tenant_person",
            schema: "tenancy",
            table: "memberships",
            columns: ["tenant_id", "person_id"],
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GuardSql);

        migrationBuilder.DropIndex(
            name: "ux_memberships_tenant_person",
            schema: "tenancy",
            table: "memberships");

        migrationBuilder.DropCheckConstraint(
            name: "ck_memberships_person_id",
            schema: "tenancy",
            table: "memberships");

        migrationBuilder.DropColumn(
            name: "person_id",
            schema: "tenancy",
            table: "memberships");

        migrationBuilder.AddColumn<string>(
            name: "user_id",
            schema: "tenancy",
            table: "memberships",
            type: "character varying(255)",
            maxLength: 255,
            nullable: false);

        migrationBuilder.CreateIndex(
            name: "ux_memberships_tenant_user",
            schema: "tenancy",
            table: "memberships",
            columns: ["tenant_id", "user_id"],
            unique: true);
    }
}
