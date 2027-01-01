-- Rollback note: the migration's Down drops the generated column payees.search_key and adds back payees.name_key; both are derived from payees.name, so nothing is lost.
-- Dump schema ledger first (pg_dump -n ledger). Roll forward. Never delete or rewrite transactions to make a rollback pass. The migrator never runs Down.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20270101124008_FoldPayeeSearchKey') THEN
    ALTER TABLE ledger.payees DROP COLUMN name_key;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20270101124008_FoldPayeeSearchKey') THEN
    ALTER TABLE ledger.payees ADD search_key text GENERATED ALWAYS AS (normalize(replace(replace(replace(translate(lower(regexp_replace(normalize(name, NFD), '[\u0300-\u036F]', '', 'g') COLLATE "pg_c_utf8"), U&'\00F8\0142\0111', 'old'), U&'\00DF', 'ss'), U&'\00E6', 'ae'), U&'\0153', 'oe'), NFC)) STORED NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20270101124008_FoldPayeeSearchKey') THEN
    INSERT INTO ledger."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20270101124008_FoldPayeeSearchKey', '10.0.16');
    END IF;
END $EF$;
COMMIT;

