using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.IdentityOps.Infrastructure.Migrations;

/// <summary>
/// Issue #401 (ADR-0028). Creates schema <c>identity_ops</c> and table <c>identity_links</c>. Rollback note:
/// <see cref="Down"/> drops the table, losing every link; each person then gets a new person id at the next
/// request. In #401 nothing reads it, but after #402 that would orphan memberships and audit actors, so never
/// run <see cref="Down"/> on a database with real rows. Dump schema <c>identity_ops</c> first
/// (<c>pg_dump -n identity_ops</c>). The migrator never runs <see cref="Down"/>.
/// </summary>
public partial class AddIdentityLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "identity_ops");

        migrationBuilder.CreateTable(
            name: "identity_links",
            schema: "identity_ops",
            columns: table => new
            {
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                identity_id = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_identity_links", x => x.person_id);
                table.CheckConstraint("ck_identity_links_identity_id", "char_length(identity_id) BETWEEN 1 AND 255");
            });

        migrationBuilder.CreateIndex(
            name: "ix_identity_links_tenant_person",
            schema: "identity_ops",
            table: "identity_links",
            columns: ["tenant_id", "person_id"]);

        migrationBuilder.CreateIndex(
            name: "ux_identity_links_identity",
            schema: "identity_ops",
            table: "identity_links",
            column: "identity_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "identity_links",
            schema: "identity_ops");
    }
}
