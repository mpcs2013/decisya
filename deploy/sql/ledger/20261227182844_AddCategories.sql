-- Rollback note: the migration's Down drops the categories, subcategories and category_books tables and both transaction columns, so every category, sub-category and choice is lost.
-- Dump schema ledger first (pg_dump -n ledger). Roll forward. Never delete or rewrite transactions to make a rollback pass. The migrator never runs Down.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    ALTER TABLE ledger.transactions ADD category_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    ALTER TABLE ledger.transactions ADD subcategory_id uuid;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE TABLE ledger.categories (
        id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        name character varying(80) NOT NULL,
        name_key text GENERATED ALWAYS AS (lower(normalize(name, NFC) COLLATE "pg_c_utf8")) STORED NOT NULL,
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_categories" PRIMARY KEY (id),
        CONSTRAINT ak_categories_tenant_id UNIQUE (tenant_id, id),
        CONSTRAINT ck_categories_name CHECK (char_length(name) BETWEEN 1 AND 80)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE TABLE ledger.category_books (
        id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        lock_version bigint NOT NULL,
        starter_offer character varying(16) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_category_books" PRIMARY KEY (id),
        CONSTRAINT ck_category_books_starter_offer CHECK (starter_offer IN ('pending', 'accepted', 'declined', 'withdrawn'))
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE TABLE ledger.subcategories (
        id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        category_id uuid NOT NULL,
        name character varying(80) NOT NULL,
        name_key text GENERATED ALWAYS AS (lower(normalize(name, NFC) COLLATE "pg_c_utf8")) STORED NOT NULL,
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_subcategories" PRIMARY KEY (id),
        CONSTRAINT ak_subcategories_tenant_id UNIQUE (tenant_id, id),
        CONSTRAINT ck_subcategories_name CHECK (char_length(name) BETWEEN 1 AND 80),
        CONSTRAINT fk_subcategories_category FOREIGN KEY (tenant_id, category_id) REFERENCES ledger.categories (tenant_id, id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE INDEX ix_transactions_tenant_category ON ledger.transactions (tenant_id, category_id) INCLUDE (deleted_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE INDEX ix_transactions_tenant_subcategory ON ledger.transactions (tenant_id, subcategory_id) INCLUDE (deleted_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    ALTER TABLE ledger.transactions ADD CONSTRAINT ck_transactions_adjustment_category CHECK (kind = 'ordinary' OR (category_id IS NULL AND subcategory_id IS NULL));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    ALTER TABLE ledger.transactions ADD CONSTRAINT ck_transactions_category_choice CHECK (category_id IS NULL OR subcategory_id IS NULL);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE UNIQUE INDEX ux_categories_tenant_name_key ON ledger.categories (tenant_id, name_key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE UNIQUE INDEX ux_category_books_tenant ON ledger.category_books (tenant_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    CREATE UNIQUE INDEX ux_subcategories_tenant_category_name_key ON ledger.subcategories (tenant_id, category_id, name_key);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    ALTER TABLE ledger.transactions ADD CONSTRAINT fk_transactions_category FOREIGN KEY (tenant_id, category_id) REFERENCES ledger.categories (tenant_id, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    ALTER TABLE ledger.transactions ADD CONSTRAINT fk_transactions_subcategory FOREIGN KEY (tenant_id, subcategory_id) REFERENCES ledger.subcategories (tenant_id, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261227182844_AddCategories') THEN
    INSERT INTO ledger."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261227182844_AddCategories', '10.0.16');
    END IF;
END $EF$;
COMMIT;

