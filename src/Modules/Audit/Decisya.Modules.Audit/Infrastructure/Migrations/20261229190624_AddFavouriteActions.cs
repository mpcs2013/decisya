using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Decisya.Modules.Audit.Infrastructure.Migrations;

/// <inheritdoc />
public partial class AddFavouriteActions : Migration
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
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend', 'ledger.transaction.balance_adjustment_create', 'ledger.category.create', 'ledger.category.rename', 'ledger.category.delete', 'ledger.subcategory.create', 'ledger.subcategory.rename', 'ledger.subcategory.move', 'ledger.subcategory.delete', 'ledger.starter_set.accept', 'ledger.starter_set.decline', 'ledger.favourite.mark', 'ledger.favourite.unmark')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend', 'ledger.transaction.balance_adjustment_create', 'ledger.category.create', 'ledger.category.rename', 'ledger.category.delete', 'ledger.subcategory.create', 'ledger.subcategory.rename', 'ledger.subcategory.move', 'ledger.subcategory.delete', 'ledger.starter_set.accept', 'ledger.starter_set.decline', 'ledger.favourite.mark', 'ledger.favourite.unmark')) = (subject_id IS NOT NULL)");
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
            sql: "action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend', 'ledger.transaction.balance_adjustment_create', 'ledger.category.create', 'ledger.category.rename', 'ledger.category.delete', 'ledger.subcategory.create', 'ledger.subcategory.rename', 'ledger.subcategory.move', 'ledger.subcategory.delete', 'ledger.starter_set.accept', 'ledger.starter_set.decline')");

        migrationBuilder.AddCheckConstraint(
            name: "ck_audit_records_subject",
            schema: "audit",
            table: "audit_records",
            sql: "(action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend', 'ledger.transaction.balance_adjustment_create', 'ledger.category.create', 'ledger.category.rename', 'ledger.category.delete', 'ledger.subcategory.create', 'ledger.subcategory.rename', 'ledger.subcategory.move', 'ledger.subcategory.delete', 'ledger.starter_set.accept', 'ledger.starter_set.decline')) = (subject_id IS NOT NULL)");
    }
}
