using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Audit.Infrastructure.Migrations;

/// <summary>
/// Issue #393 (ADR-0013 amendment 1, point 2). Replaces <c>ck_audit_records_action</c> with the eight action codes
/// (adds <c>ledger.account.opening_balance_correct</c> and <c>ledger.account.delete</c>) and
/// <c>ck_audit_records_subject</c> with "a subject id is present exactly for the five ledger actions". Each check is
/// dropped and re-added in the migration's one transaction. Existing rows satisfy both new checks.
/// Rollback note: <see cref="Down"/> restores the six-code and three-code checks and is not supported once any record
/// of the two new actions exists. Roll forward. Never delete or update audit records to make a rollback pass
/// (ADR-0013). The migrator never runs <c>Down</c>.
/// </summary>
public partial class AddLedgerAccountCorrectDeleteActions : Migration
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
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete')) = (subject_id IS NOT NULL)");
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
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change')) = (subject_id IS NOT NULL)");
    }
}
