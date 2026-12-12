using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Audit.Infrastructure.Migrations;

/// <summary>
/// Keys the audit actor by the person id (ADR-0028): drops <c>actor_user_id</c> and the check
/// <c>ck_audit_records_actor</c>, adds <c>actor_person_id uuid not null</c> (no default) and
/// re-creates <c>ck_audit_records_actor</c> as <c>actor_person_id &lt;&gt; nil uuid</c>.
/// <para>
/// Guard: the first operation of <c>Up</c> and of <c>Down</c> locks the table (ACCESS EXCLUSIVE) and
/// raises SQLSTATE P0001 with <see cref="RefusalMessage"/> if the table holds any row. Audit records
/// are append-only: an actor cannot be re-keyed without rewriting them, and they are never rewritten
/// or deleted to make a migration pass (ADR-0013, ADR-0028). EF runs the migration in one
/// transaction, so the refusal rolls back everything and the lock closes the window between the
/// check and the ALTER.
/// </para>
/// <para>
/// Rollback note: <c>Down</c> is supported only on an empty table and the Migrator never runs it.
/// </para>
/// </summary>
public partial class KeyAuditActorByPersonId : Migration
{
    /// <summary>
    /// The fixed refusal text (no single quote, no row value). The guard SQL is built from this
    /// constant, so the text and the SQL cannot drift.
    /// </summary>
    public const string RefusalMessage =
        "Migration KeyAuditActorByPersonId refused: audit.audit_records is not empty. " +
        "Audit records are append-only and are never rewritten or deleted (ADR-0013, ADR-0028). " +
        "If every row is synthetic, recreate the development database empty " +
        "(docs/runbooks/development-database.md, Recreate the development database empty) " +
        "and run the Migrator again. " +
        "If any row belongs to a real person, stop: a migration plan needs its own ADR first " +
        "(ADR-0028 decision 13).";

    // Built from RefusalMessage with each single quote doubled (a no-op today: the text has none).
    private static readonly string GuardSql =
        "DO $guard$\n" +
        "BEGIN\n" +
        "    LOCK TABLE audit.audit_records IN ACCESS EXCLUSIVE MODE;\n" +
        "    IF EXISTS (SELECT 1 FROM audit.audit_records) THEN\n" +
        "        RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = '" +
        RefusalMessage.Replace("'", "''") + "';\n" +
        "    END IF;\n" +
        "END\n" +
        "$guard$;";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GuardSql);

        migrationBuilder.DropCheckConstraint(
            name: "ck_audit_records_actor",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.DropColumn(
            name: "actor_user_id",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.AddColumn<Guid>(
            name: "actor_person_id",
            schema: "audit",
            table: "audit_records",
            type: "uuid",
            nullable: false);

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_actor",
            schema: "audit",
            table: "audit_records",
            sql: "actor_person_id <> '00000000-0000-0000-0000-000000000000'::uuid");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(GuardSql);

        migrationBuilder.DropCheckConstraint(
            name: "ck_audit_records_actor",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.DropColumn(
            name: "actor_person_id",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.AddColumn<string>(
            name: "actor_user_id",
            schema: "audit",
            table: "audit_records",
            type: "character varying(255)",
            maxLength: 255,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_actor",
            schema: "audit",
            table: "audit_records",
            sql: "length(btrim(actor_user_id)) > 0");
    }
}
