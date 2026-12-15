-- Rollback note: the migration's Down restores the eight-code and five-code checks and is not supported once any record of the five new actions exists.
-- Roll forward. Never delete or update audit records to make a rollback pass (ADR-0013). The migrator never runs Down.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194342_AddLedgerTransactionActions') THEN
    ALTER TABLE audit.audit_records DROP CONSTRAINT ck_audit_records_action;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194342_AddLedgerTransactionActions') THEN
    ALTER TABLE audit.audit_records DROP CONSTRAINT ck_audit_records_subject;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194342_AddLedgerTransactionActions') THEN
    ALTER TABLE audit.audit_records ADD CONSTRAINT ck_audit_records_action CHECK (action IN ('entitlements.trial.start', 'entitlements.override.grant', 'entitlements.override.revoke', 'ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194342_AddLedgerTransactionActions') THEN
    ALTER TABLE audit.audit_records ADD CONSTRAINT ck_audit_records_subject CHECK ((action IN ('ledger.account.create', 'ledger.account.rename', 'ledger.account.currency_change', 'ledger.account.opening_balance_correct', 'ledger.account.delete', 'ledger.transaction.create', 'ledger.transaction.update', 'ledger.transaction.delete', 'ledger.transaction.undo', 'ledger.transaction.undo_extend')) = (subject_id IS NOT NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194342_AddLedgerTransactionActions') THEN
    INSERT INTO audit."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261212194342_AddLedgerTransactionActions', '10.0.16');
    END IF;
END $EF$;
COMMIT;

