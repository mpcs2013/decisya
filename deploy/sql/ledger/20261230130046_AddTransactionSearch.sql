-- Rollback note: the migration's Down drops the index ix_transactions_tenant_live_order and the generated column payees.name_key; both are derived from stored data, so nothing is lost.
-- Dump schema ledger first (pg_dump -n ledger). Roll forward. Never delete or rewrite transactions to make a rollback pass. The migrator never runs Down.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261230130046_AddTransactionSearch') THEN
    ALTER TABLE ledger.payees ADD name_key text GENERATED ALWAYS AS (lower(normalize(name, NFC) COLLATE "pg_c_utf8")) STORED NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261230130046_AddTransactionSearch') THEN
    CREATE INDEX ix_transactions_tenant_live_order ON ledger.transactions (tenant_id, occurred_on, created_at, id) WHERE deleted_at IS NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261230130046_AddTransactionSearch') THEN
    INSERT INTO ledger."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261230130046_AddTransactionSearch', '10.0.16');
    END IF;
END $EF$;
COMMIT;

