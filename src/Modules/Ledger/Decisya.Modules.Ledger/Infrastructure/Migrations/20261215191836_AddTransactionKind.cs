using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Ledger.Infrastructure.Migrations;

/// <summary>
/// Issue #394. Adds <c>ledger.transactions.kind</c> (<c>ordinary</c> or <c>balance_adjustment</c>), makes
/// <c>payee_id</c> nullable, and adds the checks <c>ck_transactions_kind</c> and <c>ck_transactions_kind_fields</c>.
/// Rollback note: <see cref="Down"/> drops kind and both checks and makes payee_id required again. It fails once any
/// balance adjustment exists, because its payee_id is null. Dump schema ledger first (pg_dump -n ledger). Roll forward.
/// Never delete or rewrite transactions to make a rollback pass. The migrator never runs <c>Down</c>.
/// </summary>
public partial class AddTransactionKind : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Hand-checked for issue #394 (architecture note D1): every existing row reads 'ordinary' through a
        // constant default (no table rewrite), then the default is dropped so every insert must state its kind.
        migrationBuilder.AddColumn<string>(
            name: "kind",
            schema: "ledger",
            table: "transactions",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            defaultValue: "ordinary");

        migrationBuilder.AlterColumn<string>(
            name: "kind",
            schema: "ledger",
            table: "transactions",
            type: "character varying(32)",
            maxLength: 32,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character varying(32)",
            oldMaxLength: 32,
            oldDefaultValue: "ordinary");

        migrationBuilder.AlterColumn<Guid>(
            name: "payee_id",
            schema: "ledger",
            table: "transactions",
            type: "uuid",
            nullable: true,
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: false);

        migrationBuilder.AddCheckConstraint(
            name: "ck_transactions_kind",
            schema: "ledger",
            table: "transactions",
            sql: "kind IN ('ordinary', 'balance_adjustment')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_transactions_kind_fields",
            schema: "ledger",
            table: "transactions",
            sql: "(kind = 'ordinary' AND payee_id IS NOT NULL) OR (kind = 'balance_adjustment' AND payee_id IS NULL AND note IS NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_transactions_kind",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropCheckConstraint(
            name: "ck_transactions_kind_fields",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.DropColumn(
            name: "kind",
            schema: "ledger",
            table: "transactions");

        migrationBuilder.AlterColumn<Guid>(
            name: "payee_id",
            schema: "ledger",
            table: "transactions",
            type: "uuid",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
            oldClrType: typeof(Guid),
            oldType: "uuid",
            oldNullable: true);
    }
}
