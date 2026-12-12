DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'identity_ops') THEN
        CREATE SCHEMA identity_ops;
    END IF;
END $EF$;
CREATE TABLE IF NOT EXISTS identity_ops."__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM identity_ops."__EFMigrationsHistory" WHERE "MigrationId" = '20261209200153_AddIdentityLinks') THEN
        IF NOT EXISTS(SELECT 1 FROM pg_namespace WHERE nspname = 'identity_ops') THEN
            CREATE SCHEMA identity_ops;
        END IF;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM identity_ops."__EFMigrationsHistory" WHERE "MigrationId" = '20261209200153_AddIdentityLinks') THEN
    CREATE TABLE identity_ops.identity_links (
        person_id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        identity_id text NOT NULL,
        created_at timestamp with time zone NOT NULL,
        linked_at timestamp with time zone NOT NULL,
        CONSTRAINT pk_identity_links PRIMARY KEY (person_id),
        CONSTRAINT ck_identity_links_identity_id CHECK (char_length(identity_id) BETWEEN 1 AND 255)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM identity_ops."__EFMigrationsHistory" WHERE "MigrationId" = '20261209200153_AddIdentityLinks') THEN
    CREATE INDEX ix_identity_links_tenant_person ON identity_ops.identity_links (tenant_id, person_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM identity_ops."__EFMigrationsHistory" WHERE "MigrationId" = '20261209200153_AddIdentityLinks') THEN
    CREATE UNIQUE INDEX ux_identity_links_identity ON identity_ops.identity_links (identity_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM identity_ops."__EFMigrationsHistory" WHERE "MigrationId" = '20261209200153_AddIdentityLinks') THEN
    INSERT INTO identity_ops."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261209200153_AddIdentityLinks', '10.0.15');
    END IF;
END $EF$;
COMMIT;

