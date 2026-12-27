using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Ledger.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddCategories : Migration
{
    private static readonly string[] DeletedAtIncludeColumns = ["deleted_at"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "category_id",
            schema: "ledger",
            table: "transactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "subcategory_id",
            schema: "ledger",
            table: "transactions",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "categories",
            schema: "ledger",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                name_key = table.Column<string>(type: "text", nullable: false, computedColumnSql: "lower(normalize(name, NFC) COLLATE \"pg_c_utf8\")", stored: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_categories", x => x.id);
                table.UniqueConstraint("ak_categories_tenant_id", x => new { x.tenant_id, x.id });
                table.CheckConstraint("ck_categories_name", "char_length(name) BETWEEN 1 AND 80");
            });

        migrationBuilder.CreateTable(
            name: "category_books",
            schema: "ledger",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                lock_version = table.Column<long>(type: "bigint", nullable: false),
                starter_offer = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_category_books", x => x.id);
                table.CheckConstraint("ck_category_books_starter_offer", "starter_offer IN ('pending', 'accepted', 'declined', 'withdrawn')");
            });

        migrationBuilder.CreateTable(
            name: "subcategories",
            schema: "ledger",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                category_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                name_key = table.Column<string>(type: "text", nullable: false, computedColumnSql: "lower(normalize(name, NFC) COLLATE \"pg_c_utf8\")", stored: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_subcategories", x => x.id);
                table.UniqueConstraint("ak_subcategories_tenant_id", x => new { x.tenant_id, x.id });
                table.CheckConstraint("ck_subcategories_name", "char_length(name) BETWEEN 1 AND 80");
                table.ForeignKey(
                    name: "fk_subcategories_category",
                    columns: x => new { x.tenant_id, x.category_id },
                    principalSchema: "ledger",
                    principalTable: "categories",
                    principalColumns: ["tenant_id", "id"]);
            });

        migrationBuilder.CreateIndex(
            name: "ix_transactions_tenant_category",
            schema: "ledger",
            table: "transactions",
            columns: ["tenant_id", "category_id"])
            .Annotation("Npgsql:IndexInclude", DeletedAtIncludeColumns);

        migrationBuilder.CreateIndex(
            name: "ix_transactions_tenant_subcategory",
            schema: "ledger",
            table: "transactions",
            columns: ["tenant_id", "subcategory_id"])
            .Annotation("Npgsql:IndexInclude", DeletedAtIncludeColumns);

        migrationBuilder.AddCheckConstraint(
            name: "ck_transactions_adjustment_category",
            schema: "ledger",
            table: "transactions",
            sql: "kind = 'ordinary' OR (category_id IS NULL AND subcategory_id IS NULL)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_transactions_category_choice",
            schema: "ledger",
            table: "transactions",
            sql: "category_id IS NULL OR subcategory_id IS NULL");

        migrationBuilder.CreateIndex(
            name: "ux_categories_tenant_name_key",
            schema: "ledger",
            table: "categories",
            columns: ["tenant_id", "name_key"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_category_books_tenant",
            schema: "ledger",
            table: "category_books",
            column: "tenant_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ux_subcategories_tenant_category_name_key",
            schema: "ledger",
            table: "subcategories",
            columns: ["tenant_id", "category_id", "name_key"],
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "fk_transactions_category",
            schema: "ledger",
            table: "transactions",
            columns: ["tenant_id", "category_id"],
            principalSchema: "ledger",
            principalTable: "categories",
            principalColumns: ["tenant_id", "id"]);

        migrationBuilder.AddForeignKey(
            name: "fk_transactions_subcategory",
            schema: "ledger",
            table: "transactions",
            columns: ["tenant_id", "subcategory_id"],
            principalSchema: "ledger",
            principalTable: "subcategories",
            principalColumns: ["tenant_id", "id"]);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_transactions_category",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropForeignKey(
            name: "fk_transactions_subcategory",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropTable(
            name: "category_books",
            schema: "ledger");

        migrationBuilder.DropTable(
            name: "subcategories",
            schema: "ledger");

        migrationBuilder.DropTable(
            name: "categories",
            schema: "ledger");

        migrationBuilder.DropIndex(
            name: "ix_transactions_tenant_category",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropIndex(
            name: "ix_transactions_tenant_subcategory",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_transactions_adjustment_category",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_transactions_category_choice",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropColumn(
            name: "category_id",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropColumn(
            name: "subcategory_id",
            schema: "ledger",
            table: "transactions");
    }
}
