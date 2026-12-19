using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Audit.Infrastructure.Migrations;

/// <summary>
/// Issue #394. Replaces <c>ck_audit_records_action</c> with the fourteen action codes (adds
/// <c>ledger.transaction.balance_adjustment_create</c>) and <c>ck_audit_records_subject</c> with the eleven ledger
/// actions that carry a subject id. Each check is dropped and re-added in the migration's one transaction. Existing rows
/// satisfy both new checks.
/// Rollback note: <see cref="Down"/> restores the 13-code and 10-code checks and is not supported once any record of
/// the new action exists. Roll forward. Never delete or update audit records to make a rollback pass (ADR-0013). The
/// migrator never runs <c>Down</c>.
/// </summary>
public partial class AddLedgerBalanceAdjustmentAction : Migration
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
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend', 'ledger.transaction.balance_adjustment_create')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend', 'ledger.transaction.balance_adjustment_create')) = (subject_id IS NOT NULL)");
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
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend')) = (subject_id IS NOT NULL)");
    }
}
