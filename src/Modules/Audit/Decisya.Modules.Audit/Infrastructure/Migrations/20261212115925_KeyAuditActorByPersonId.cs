using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Audit.Infrastructure.Migrations;

/// <inheritdoc />
public partial class KeyAuditActorByPersonId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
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
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_actor",
            schema: "audit",
            table: "audit_records",
            sql: "actor_person_id <> '00000000-0000-0000-0000-000000000000'::uuid");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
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
