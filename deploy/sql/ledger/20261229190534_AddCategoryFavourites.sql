-- Rollback note: the migration's Down drops the category_favourites table, so every person's favourite marks are lost.
-- Dump schema ledger first (pg_dump -n ledger). Roll forward. Never delete or rewrite transactions to make a rollback pass. The migrator never runs Down.
START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261229190534_AddCategoryFavourites') THEN
    CREATE TABLE ledger.category_favourites (
        id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        person_id uuid NOT NULL,
        category_id uuid,
        subcategory_id uuid,
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_category_favourites" PRIMARY KEY (id),
        CONSTRAINT ck_category_favourites_person CHECK (person_id <> '00000000-0000-0000-0000-000000000000'::uuid),
        CONSTRAINT ck_category_favourites_target CHECK (num_nonnulls(category_id, subcategory_id) = 1),
        CONSTRAINT fk_category_favourites_category FOREIGN KEY (tenant_id, category_id) REFERENCES ledger.categories (tenant_id, id),
        CONSTRAINT fk_category_favourites_subcategory FOREIGN KEY (tenant_id, subcategory_id) REFERENCES ledger.subcategories (tenant_id, id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261229190534_AddCategoryFavourites') THEN
    CREATE INDEX ix_category_favourites_tenant_category ON ledger.category_favourites (tenant_id, category_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261229190534_AddCategoryFavourites') THEN
    CREATE INDEX ix_category_favourites_tenant_subcategory ON ledger.category_favourites (tenant_id, subcategory_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261229190534_AddCategoryFavourites') THEN
    CREATE UNIQUE INDEX ux_category_favourites_category ON ledger.category_favourites (tenant_id, person_id, category_id) WHERE category_id IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261229190534_AddCategoryFavourites') THEN
    CREATE UNIQUE INDEX ux_category_favourites_subcategory ON ledger.category_favourites (tenant_id, person_id, subcategory_id) WHERE subcategory_id IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261229190534_AddCategoryFavourites') THEN
    INSERT INTO ledger."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261229190534_AddCategoryFavourites', '10.0.16');
    END IF;
END $EF$;
COMMIT;

