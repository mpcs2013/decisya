using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Ledger.Infrastructure.Migrations;

/// <inheritdoc />
public partial class FoldPayeeSearchKey : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "name_key",
            schema: "ledger",
            table: "payees");

        migrationBuilder.AddColumn<string>(
            name: "search_key",
            schema: "ledger",
            table: "payees",
            type: "text",
            nullable: false,
            computedColumnSql: "normalize(replace(replace(replace(translate(lower(regexp_replace(normalize(name, NFD), '[\\u0300-\\u036F]', '', 'g') COLLATE \"pg_c_utf8\"), U&'\\00F8\\0142\\0111', 'old'), U&'\\00DF', 'ss'), U&'\\00E6', 'ae'), U&'\\0153', 'oe'), NFC)",
            stored: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "search_key",
            schema: "ledger",
            table: "payees");

        migrationBuilder.AddColumn<string>(
            name: "name_key",
            schema: "ledger",
            table: "payees",
            type: "text",
            nullable: false,
            computedColumnSql: "lower(normalize(name, NFC) COLLATE \"pg_c_utf8\")",
            stored: true);
    }
}
