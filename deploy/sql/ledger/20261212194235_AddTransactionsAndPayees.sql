START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    ALTER TABLE ledger.accounts ADD lock_version bigint NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    ALTER TABLE ledger.accounts ADD CONSTRAINT ak_accounts_tenant_id UNIQUE (tenant_id, id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    CREATE TABLE ledger.payees (
        id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        name character varying(80) NOT NULL,
        created_at timestamp with time zone NOT NULL,
        CONSTRAINT "PK_payees" PRIMARY KEY (id),
        CONSTRAINT ak_payees_tenant_id UNIQUE (tenant_id, id),
        CONSTRAINT ck_payees_name CHECK (char_length(name) BETWEEN 1 AND 80)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    CREATE TABLE ledger.transactions (
        id uuid NOT NULL,
        tenant_id uuid NOT NULL,
        account_id uuid NOT NULL,
        payee_id uuid NOT NULL,
        occurred_on date NOT NULL,
        amount_minor bigint NOT NULL,
        currency char(3) NOT NULL,
        note character varying(500),
        created_by uuid NOT NULL,
        last_edited_by uuid NOT NULL,
        created_at timestamp with time zone NOT NULL,
        version bigint NOT NULL,
        deleted_at timestamp with time zone,
        undo_until timestamp with time zone,
        undo_extensions integer NOT NULL,
        CONSTRAINT "PK_transactions" PRIMARY KEY (id),
        CONSTRAINT ck_transactions_actors CHECK (created_by <> '00000000-0000-0000-0000-000000000000'::uuid AND last_edited_by <> '00000000-0000-0000-0000-000000000000'::uuid),
        CONSTRAINT ck_transactions_amount CHECK (amount_minor <> 0 AND amount_minor BETWEEN -9007199254740991 AND 9007199254740991),
        CONSTRAINT ck_transactions_currency CHECK (currency ~ '^[A-Z]{3}$'),
        CONSTRAINT ck_transactions_date CHECK (occurred_on >= DATE '1990-01-01'),
        CONSTRAINT ck_transactions_note CHECK (note IS NULL OR char_length(note) BETWEEN 1 AND 500),
        CONSTRAINT ck_transactions_pending CHECK ((deleted_at IS NULL) = (undo_until IS NULL) AND (undo_until IS NULL OR undo_until > deleted_at)),
        CONSTRAINT ck_transactions_undo_extensions CHECK (undo_extensions BETWEEN 0 AND 20 AND (deleted_at IS NOT NULL OR undo_extensions = 0)),
        CONSTRAINT ck_transactions_version CHECK (version >= 1),
        CONSTRAINT fk_transactions_account FOREIGN KEY (tenant_id, account_id) REFERENCES ledger.accounts (tenant_id, id),
        CONSTRAINT fk_transactions_payee FOREIGN KEY (tenant_id, payee_id) REFERENCES ledger.payees (tenant_id, id)
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    CREATE UNIQUE INDEX ux_payees_tenant_name ON ledger.payees (tenant_id, name);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    CREATE INDEX ix_transactions_tenant_account_order ON ledger.transactions (tenant_id, account_id, occurred_on, created_at, id) INCLUDE (amount_minor, deleted_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    CREATE INDEX ix_transactions_tenant_payee ON ledger.transactions (tenant_id, payee_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    CREATE INDEX ix_transactions_tenant_pending ON ledger.transactions (tenant_id, account_id, undo_until) WHERE deleted_at IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM ledger."__EFMigrationsHistory" WHERE "MigrationId" = '20261212194235_AddTransactionsAndPayees') THEN
    INSERT INTO ledger."__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261212194235_AddTransactionsAndPayees', '10.0.16');
    END IF;
END $EF$;
COMMIT;

