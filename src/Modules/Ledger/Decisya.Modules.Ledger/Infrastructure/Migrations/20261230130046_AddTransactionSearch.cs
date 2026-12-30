using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Ledger.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddTransactionSearch : Migration
{
    private static readonly string[] LiveOrderColumns = ["tenant_id", "occurred_on", "created_at", "id"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "name_key",
            schema: "ledger",
            table: "payees",
            type: "text",
            nullable: false,
            computedColumnSql: "lower(normalize(name, NFC) COLLATE \"pg_c_utf8\")",
            stored: true);

        migrationBuilder.CreateIndex(
            name: "ix_transactions_tenant_live_order",
            schema: "ledger",
            table: "transactions",
            columns: LiveOrderColumns,
            filter: "deleted_at IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_transactions_tenant_live_order",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropColumn(
            name: "name_key",
            schema: "ledger",
            table: "payees");
    }
}
