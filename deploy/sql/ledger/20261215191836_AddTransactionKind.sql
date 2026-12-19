-- Rollback note: the migration's Down drops kind and both checks and makes payee_id required again. It fails once any balance adjustment exists, because its payee_id is null.
-- Dump schema ledger first (pg_dump -n ledger). Roll forward. Never delete or rewrite transactions to make a rollback pass. The migrator never runs Down.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261215191836_AddTransactionKind') THEN
    ALTER TABLE ledger.transactions ADD kind character varying(32) NOT NULL DEFAULT 'ordinary';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261215191836_AddTransactionKind') THEN
    ALTER TABLE ledger.transactions ALTER COLUMN kind DROP DEFAULT;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261215191836_AddTransactionKind') THEN
    ALTER TABLE ledger.transactions ALTER COLUMN payee_id DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261215191836_AddTransactionKind') THEN
    ALTER TABLE ledger.transactions ADD CONSTRAINT ck_transactions_kind CHECK (kind IN ('ordinary', 'balance_adjustment'));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261215191836_AddTransactionKind') THEN
    ALTER TABLE ledger.transactions ADD CONSTRAINT ck_transactions_kind_fields CHECK ((kind = 'ordinary' AND payee_id IS NOT NULL) OR (kind = 'balance_adjustment' AND payee_id IS NULL AND note IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261215191836_AddTransactionKind') THEN
    INSERT INTO ledger."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261215191836_AddTransactionKind', '10.0.16');
    END IF;
END $EF$;
COMMIT;

