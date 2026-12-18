START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM tenancy."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115836_KeyMembershipsByPersonId') THEN
    DO $guard$
    BEGIN
        LOCK TABLE tenancy.memberships IN ACCESS EXCLUSIVE MODE;
        IF EXISTS (SELECT 1 FROM tenancy.memberships) THEN
            RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Migration KeyMembershipsByPersonId refused: tenancy.memberships is not empty. Decisya never rewrites or deletes membership rows to change their key (ADR-0028). If every row is synthetic, recreate the development database empty (docs/runbooks/development-database.md, Recreate the development database empty) and run the Migrator again. If any row belongs to a real person, stop: a migration plan needs its own ADR first (ADR-0028 decision 13).';
        END IF;
    END
    $guard$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM tenancy."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115836_KeyMembershipsByPersonId') THEN
    DROP INDEX tenancy.ux_memberships_tenant_user;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM tenancy."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115836_KeyMembershipsByPersonId') THEN
    ALTER TABLE tenancy.memberships DROP COLUMN user_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM tenancy."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115836_KeyMembershipsByPersonId') THEN
    ALTER TABLE tenancy.memberships ADD person_id uuid NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM tenancy."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115836_KeyMembershipsByPersonId') THEN
    ALTER TABLE tenancy.memberships ADD CONSTRAINT ck_memberships_person_id CHECK (person_id <> '00000000-0000-0000-0000-000000000000'::uuid);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM tenancy."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115836_KeyMembershipsByPersonId') THEN
    CREATE UNIQUE INDEX ux_memberships_tenant_person ON tenancy.memberships (tenant_id, person_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM tenancy."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115836_KeyMembershipsByPersonId') THEN
    INSERT INTO tenancy."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261212115836_KeyMembershipsByPersonId', '10.0.16');
    END IF;
END $EF$;
COMMIT;

