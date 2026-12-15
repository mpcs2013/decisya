using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Ledger.Infrastructure.Migrations;
/// <inheritdoc />
public partial class AddTransactionsAndPayees : Migration
{
    private static readonly string[] OrderIndexIncludeColumns = ["amount_minor", "deleted_at"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "lock_version",
            schema: "ledger",
            table: "accounts",
            type: "bigint",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddUniqueConstraint(
            name: "ak_accounts_tenant_id",
            schema: "ledger",
            table: "accounts",
            columns: ["tenant_id", "id"]);

        migrationBuilder.CreateTable(
            name: "payees",
            schema: "ledger",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payees", x => x.id);
                table.UniqueConstraint("ak_payees_tenant_id", x => new { x.tenant_id, x.id });
                table.CheckConstraint("ck_payees_name", "char_length(name) BETWEEN 1 AND 80");
            });

        migrationBuilder.CreateTable(
            name: "transactions",
            schema: "ledger",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                payee_id = table.Column<Guid>(type: "uuid", nullable: false),
                occurred_on = table.Column<DateOnly>(type: "date", nullable: false),
                amount_minor = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "char(3)", nullable: false),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                last_edited_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false),
                deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                undo_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                undo_extensions = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_transactions", x => x.id);
                table.CheckConstraint("ck_transactions_actors", "created_by <> '00000000-0000-0000-0000-000000000000'::uuid AND last_edited_by <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("ck_transactions_amount", "amount_minor <> 0 AND amount_minor BETWEEN -9007199254740991 AND 9007199254740991");
                table.CheckConstraint("ck_transactions_currency", "currency ~ '^[A-Z]{3}$'");
                table.CheckConstraint("ck_transactions_date", "occurred_on >= DATE '1990-01-01'");
                table.CheckConstraint("ck_transactions_note", "note IS NULL OR char_length(note) BETWEEN 1 AND 500");
                table.CheckConstraint("ck_transactions_pending", "(deleted_at IS NULL) = (undo_until IS NULL) AND (undo_until IS NULL OR undo_until > deleted_at)");
                table.CheckConstraint("ck_transactions_undo_extensions", "undo_extensions BETWEEN 0 AND 20 AND (deleted_at IS NOT NULL OR undo_extensions = 0)");
                table.CheckConstraint("ck_transactions_version", "version >= 1");
                table.ForeignKey(
                    name: "fk_transactions_account",
                    columns: x => new { x.tenant_id, x.account_id },
                    principalSchema: "ledger",
                    principalTable: "accounts",
                    principalColumns: ["tenant_id", "id"]);
                table.ForeignKey(
                    name: "fk_transactions_payee",
                    columns: x => new { x.tenant_id, x.payee_id },
                    principalSchema: "ledger",
                    principalTable: "payees",
                    principalColumns: ["tenant_id", "id"]);
            });

        migrationBuilder.CreateIndex(
            name: "ux_payees_tenant_name",
            schema: "ledger",
            table: "payees",
            columns: ["tenant_id", "name"],
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_transactions_tenant_account_order",
            schema: "ledger",
            table: "transactions",
            columns: ["tenant_id", "account_id", "occurred_on", "created_at", "id"])
            .Annotation("Npgsql:IndexInclude", OrderIndexIncludeColumns);

        migrationBuilder.CreateIndex(
            name: "ix_transactions_tenant_payee",
            schema: "ledger",
            table: "transactions",
            columns: ["tenant_id", "payee_id"]);

        migrationBuilder.CreateIndex(
            name: "ix_transactions_tenant_pending",
            schema: "ledger",
            table: "transactions",
            columns: ["tenant_id", "account_id", "undo_until"],
            filter: "deleted_at IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "transactions",
            schema: "ledger");

        migrationBuilder.DropTable(
            name: "payees",
            schema: "ledger");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_accounts_tenant_id",
            schema: "ledger",
            table: "accounts");

        migrationBuilder.DropColumn(
            name: "lock_version",
            schema: "ledger",
            table: "accounts");
    }
}
