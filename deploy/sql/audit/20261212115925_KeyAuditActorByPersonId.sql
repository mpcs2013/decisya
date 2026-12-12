START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115925_KeyAuditActorByPersonId') THEN
    DO $guard$
    BEGIN
        LOCK TABLE audit.audit_records IN ACCESS EXCLUSIVE MODE;
        IF EXISTS (SELECT 1 FROM audit.audit_records) THEN
            RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Migration KeyAuditActorByPersonId refused: audit.audit_records is not empty. Audit records are append-only and are never rewritten or deleted (ADR-0013, ADR-0028). If every row is synthetic, recreate the development database empty (docs/runbooks/development-database.md, Recreate the development database empty) and run the Migrator again. If any row belongs to a real person, stop: a migration plan needs its own ADR first (ADR-0028 decision 13).';
        END IF;
    END
    $guard$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115925_KeyAuditActorByPersonId') THEN
    ALTER TABLE audit.audit_records DROP CONSTRAINT ck_audit_records_actor;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115925_KeyAuditActorByPersonId') THEN
    ALTER TABLE audit.audit_records DROP COLUMN actor_user_id;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115925_KeyAuditActorByPersonId') THEN
    ALTER TABLE audit.audit_records ADD actor_person_id uuid NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115925_KeyAuditActorByPersonId') THEN
    ALTER TABLE audit.audit_records ADD CONSTRAINT ck_audit_records_actor CHECK (actor_person_id <> '00000000-0000-0000-0000-000000000000'::uuid);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM audit."__EFMigrationsHistory" WHERE "MigrationId" = '20261212115925_KeyAuditActorByPersonId') THEN
    INSERT INTO audit."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261212115925_KeyAuditActorByPersonId', '10.0.16');
    END IF;
END $EF$;
COMMIT;

