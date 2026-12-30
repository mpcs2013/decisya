using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Ledger.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddCategoryFavourites : Migration
{
    private static readonly string[] PrincipalKeyColumns = ["tenant_id", "id"];
    private static readonly string[] TenantCategoryColumns = ["tenant_id", "category_id"];
    private static readonly string[] TenantSubcategoryColumns = ["tenant_id", "subcategory_id"];
    private static readonly string[] PersonCategoryColumns = ["tenant_id", "person_id", "category_id"];
    private static readonly string[] PersonSubcategoryColumns = ["tenant_id", "person_id", "subcategory_id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "category_favourites",
            schema: "ledger",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                person_id = table.Column<Guid>(type: "uuid", nullable: false),
                category_id = table.Column<Guid>(type: "uuid", nullable: true),
                subcategory_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_category_favourites", x => x.id);
                table.CheckConstraint("ck_category_favourites_person", "person_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("ck_category_favourites_target", "num_nonnulls(category_id, subcategory_id) = 1");
                table.ForeignKey(
                    name: "fk_category_favourites_category",
                    columns: x => new { x.tenant_id, x.category_id },
                    principalSchema: "ledger",
                    principalTable: "categories",
                    principalColumns: PrincipalKeyColumns);
                table.ForeignKey(
                    name: "fk_category_favourites_subcategory",
                    columns: x => new { x.tenant_id, x.subcategory_id },
                    principalSchema: "ledger",
                    principalTable: "subcategories",
                    principalColumns: PrincipalKeyColumns);
            });

        migrationBuilder.CreateIndex(
            name: "ix_category_favourites_tenant_category",
            schema: "ledger",
            table: "category_favourites",
            columns: TenantCategoryColumns);

        migrationBuilder.CreateIndex(
            name: "ix_category_favourites_tenant_subcategory",
            schema: "ledger",
            table: "category_favourites",
            columns: TenantSubcategoryColumns);

        migrationBuilder.CreateIndex(
            name: "ux_category_favourites_category",
            schema: "ledger",
            table: "category_favourites",
            columns: PersonCategoryColumns,
            unique: true,
            filter: "category_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_category_favourites_subcategory",
            schema: "ledger",
            table: "category_favourites",
            columns: PersonSubcategoryColumns,
            unique: true,
            filter: "subcategory_id IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "category_favourites",
            schema: "ledger");
    }
}
