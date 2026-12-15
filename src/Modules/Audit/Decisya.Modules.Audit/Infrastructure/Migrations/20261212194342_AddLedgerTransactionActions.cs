using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Audit.Infrastructure.Migrations;

/// <summary>
/// Issue #413. Replaces <c>ck_audit_records_action</c> with the thirteen action codes (adds the five
/// <c>ledger.transaction.*</c> actions) and <c>ck_audit_records_subject</c> with "a subject id is present exactly for the
/// ten ledger actions". Each check is dropped and re-added in the migration's one transaction. Existing rows satisfy
/// both new checks.
/// Rollback note: <see cref="Down"/> restores the eight-code and five-code checks and is not supported once any record
/// of the five new actions exists. Roll forward. Never delete or update audit records to make a rollback pass
/// (ADR-0013). The migrator never runs <c>Down</c>.
/// </summary>
public partial class AddLedgerTransactionActions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_audit_records_action",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.DropCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_action",
            schema: "audit",
            table: "audit_records",
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend')) = (subject_id IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_audit_records_action",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.DropCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_action",
            schema: "audit",
            table: "audit_records",
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete')) = (subject_id IS NOT NULL)");
    }
}
