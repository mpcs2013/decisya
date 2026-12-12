using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Tenancy.Infrastructure.Migrations;

/// <inheritdoc />
public partial class KeyMembershipsByPersonId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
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
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateIndex(
            name: "ux_memberships_tenant_person",
            schema: "tenancy",
            table: "memberships",
            columns: ["tenant_id", "person_id"],
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_memberships_person_id",
            schema: "tenancy",
            table: "memberships",
            sql: "person_id <> '00000000-0000-0000-0000-000000000000'::uuid");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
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
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateIndex(
            name: "ux_memberships_tenant_user",
            schema: "tenancy",
            table: "memberships",
            columns: ["tenant_id", "user_id"],
            unique: true);
    }
}
