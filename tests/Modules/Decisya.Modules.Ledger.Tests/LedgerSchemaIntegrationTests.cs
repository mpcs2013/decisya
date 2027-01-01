using Decisya.TestInfrastructure;
using static Decisya.Modules.Ledger.Tests.TestSupport.LedgerHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// G1 Story 8 (NFR-82, NFR-84), "The schema follows the rules" and "No IBAN or card field exists", against the
/// database the real migrator produced: every ledger table is in the <c>ledger</c> schema, has
/// <c>tenant_id uuid not null</c> and an index whose first column is <c>tenant_id</c>; the money columns are
/// exactly <c>opening_balance_minor bigint</c> and <c>currency char(3)</c>; the named checks and indexes exist;
/// and no column is an IBAN, card or account number.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerSchemaIntegrationTests(PostgresFixture pg)
{
    [Fact]
    public async Task The_migration_creates_exactly_the_eight_ledger_tables_and_the_history_table_in_the_ledger_schema()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);

        (await h.QueryAsOwnerAsync(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'ledger' ORDER BY table_name", ct))
            .Should().Equal(
                "__EFMigrationsHistory", "account_books", "accounts", "categories", "category_books", "category_favourites", "payees",
                "subcategories", "transactions");

        // No ledger table outside the schema.
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM information_schema.tables WHERE table_name IN ('accounts', 'account_books', 'payees', 'transactions', " +
            "'categories', 'subcategories', 'category_books', 'category_favourites') AND table_schema <> 'ledger'", ct))
            .Should().Be(0);
    }

    [Theory]
    [InlineData("accounts")]
    [InlineData("account_books")]
    [InlineData("payees")]
    [InlineData("transactions")]
    [InlineData("categories")]
    [InlineData("subcategories")]
    [InlineData("category_books")]
    [InlineData("category_favourites")]
    public async Task Every_ledger_table_has_tenant_id_uuid_not_null_and_an_index_that_starts_with_it(string table)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);

        (await h.QueryAsOwnerAsync(
            "SELECT data_type || '/' || is_nullable FROM information_schema.columns " +
            $"WHERE table_schema = 'ledger' AND table_name = '{table}' AND column_name = 'tenant_id'", ct))
            .Should().Equal("uuid/NO");

        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_index i " +
            "JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace " +
            "JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = i.indkey[0] " +
            $"WHERE n.nspname = 'ledger' AND t.relname = '{table}' AND a.attname = 'tenant_id'", ct))
            .Should().BeGreaterThanOrEqualTo(1);

        // Every index of the table starts with tenant_id (the primary key aside, which is the row id).
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_index i " +
            "JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace " +
            "JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = i.indkey[0] " +
            $"WHERE n.nspname = 'ledger' AND t.relname = '{table}' AND NOT i.indisprimary AND a.attname <> 'tenant_id'", ct))
            .Should().Be(0, "no secondary index leads with another column");
    }

    [Fact]
    public async Task The_money_columns_are_exactly_a_bigint_amount_in_minor_units_and_a_char_3_currency()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);

        (await h.QueryAsOwnerAsync(
            "SELECT data_type FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'accounts' AND column_name = 'opening_balance_minor'", ct))
            .Should().Equal("bigint");

        (await h.QueryAsOwnerAsync(
            "SELECT data_type || '/' || character_maximum_length FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'accounts' AND column_name = 'currency'", ct))
            .Should().Equal("character/3");

        (await h.QueryAsOwnerAsync(
            "SELECT data_type FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'accounts' AND column_name = 'opening_date'", ct))
            .Should().Equal("date");

        // No floating-point, numeric or money column anywhere in the schema (NFR-82): amounts are bigint only.
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'ledger' " +
            "AND data_type IN ('double precision', 'real', 'numeric', 'money')", ct))
            .Should().Be(0);

        // #413: a transaction's amount is a signed bigint of minor units next to a char(3) currency.
        (await h.QueryAsOwnerAsync(
            "SELECT data_type FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'transactions' AND column_name = 'amount_minor'", ct))
            .Should().Equal("bigint");

        (await h.QueryAsOwnerAsync(
            "SELECT data_type || '/' || character_maximum_length FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'transactions' AND column_name = 'currency'", ct))
            .Should().Equal("character/3");

        (await h.QueryAsOwnerAsync(
            "SELECT data_type FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'transactions' AND column_name = 'occurred_on'", ct))
            .Should().Equal("date");

        // The only columns that can carry money are the opening amount, the transaction amount and the currency codes.
        (await h.QueryAsOwnerAsync(
            "SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_schema = 'ledger' " +
            "AND (column_name LIKE '%amount%' OR column_name LIKE '%balance%' OR column_name LIKE '%currency%') ORDER BY table_name, column_name", ct))
            .Should().Equal("accounts.currency", "accounts.opening_balance_minor", "transactions.amount_minor", "transactions.currency");
    }

    [Fact]
    public async Task The_named_checks_and_indexes_exist()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);

        foreach (var name in new[] { "ck_accounts_currency", "ck_accounts_name", "ck_accounts_opening" })
        {
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM pg_constraint WHERE conname = '{name}' AND conrelid = 'ledger.accounts'::regclass", ct))
                .Should().Be(1, name);
        }

        foreach (var name in new[] { "ix_accounts_tenant_created", "ux_account_books_tenant" })
        {
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM pg_indexes WHERE schemaname = 'ledger' AND indexname = '{name}'", ct))
                .Should().Be(1, name);
        }

        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid WHERE c.relname = 'ux_account_books_tenant' AND i.indisunique", ct))
            .Should().Be(1, "one book per space");
    }

    [Fact]
    public async Task The_named_transaction_and_payee_checks_keys_and_indexes_exist()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);

        foreach (var (table, name) in new[]
        {
            ("transactions", "ck_transactions_actors"), ("transactions", "ck_transactions_amount"),
            ("transactions", "ck_transactions_currency"), ("transactions", "ck_transactions_date"),
            ("transactions", "ck_transactions_note"), ("transactions", "ck_transactions_pending"),
            ("transactions", "ck_transactions_undo_extensions"), ("transactions", "ck_transactions_version"),
            ("transactions", "ck_transactions_kind"), ("transactions", "ck_transactions_kind_fields"),
            ("transactions", "fk_transactions_account"), ("transactions", "fk_transactions_payee"),
            ("payees", "ck_payees_name"), ("payees", "ak_payees_tenant_id"), ("accounts", "ak_accounts_tenant_id"),
            ("transactions", "ck_transactions_category_choice"), ("transactions", "ck_transactions_adjustment_category"),
            ("transactions", "fk_transactions_category"), ("transactions", "fk_transactions_subcategory"),
            ("categories", "ck_categories_name"), ("categories", "ak_categories_tenant_id"),
            ("subcategories", "ck_subcategories_name"), ("subcategories", "ak_subcategories_tenant_id"),
            ("subcategories", "fk_subcategories_category"), ("category_books", "ck_category_books_starter_offer"),
            ("category_favourites", "ck_category_favourites_target"), ("category_favourites", "ck_category_favourites_person"),
            ("category_favourites", "fk_category_favourites_category"), ("category_favourites", "fk_category_favourites_subcategory"),
        })
        {
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM pg_constraint WHERE conname = '{name}' AND conrelid = 'ledger.{table}'::regclass", ct))
                .Should().Be(1, name);
        }

        foreach (var name in new[]
        {
            "ux_payees_tenant_name", "ix_transactions_tenant_account_order", "ix_transactions_tenant_pending", "ix_transactions_tenant_payee",
            "ix_transactions_tenant_category", "ix_transactions_tenant_subcategory", "ux_categories_tenant_name_key",
            "ux_subcategories_tenant_category_name_key", "ux_category_books_tenant",
            "ux_category_favourites_category", "ux_category_favourites_subcategory",
            "ix_category_favourites_tenant_category", "ix_category_favourites_tenant_subcategory", "ix_transactions_tenant_live_order",
        })
        {
            (await h.CountAsOwnerAsync(
                $"SELECT count(*) FROM pg_indexes WHERE schemaname = 'ledger' AND indexname = '{name}'", ct))
                .Should().Be(1, name);
        }

        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid WHERE c.relname = 'ux_payees_tenant_name' AND i.indisunique", ct))
            .Should().Be(1, "one payee per exact name per space");

        // Every foreign key is composite and never cascades: tenant_id first, ON DELETE NO ACTION ('a').
        foreach (var name in new[]
        {
            "fk_transactions_account", "fk_transactions_payee", "fk_transactions_category", "fk_transactions_subcategory",
            "fk_subcategories_category", "fk_category_favourites_category", "fk_category_favourites_subcategory",
        })
        {
            (await h.QueryAsOwnerAsync(
                $"SELECT array_length(conkey, 1)::text || '/' || confdeltype::text || '/' || confupdtype::text FROM pg_constraint WHERE conname = '{name}'", ct))
                .Should().ContainSingle(name).Which.Should().Be("2/a/a", name);
        }

        // The pending-deletion index is partial; the register's order index is not (the account key check uses it).
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid WHERE c.relname = 'ix_transactions_tenant_pending' AND i.indpred IS NOT NULL", ct))
            .Should().Be(1);
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid WHERE c.relname = 'ix_transactions_tenant_account_order' AND i.indpred IS NULL", ct))
            .Should().Be(1);

        // The accounts table's lock column: bigint not null default 0, never on the wire.
        (await h.QueryAsOwnerAsync(
            "SELECT data_type || '/' || is_nullable || '/' || column_default FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'accounts' AND column_name = 'lock_version'", ct))
            .Should().Equal("bigint/NO/0");
    }

    [Fact]
    public async Task The_database_refuses_a_transaction_row_that_breaks_a_check_or_a_composite_foreign_key()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        var tenant = Guid.CreateVersion7();
        var otherTenant = Guid.CreateVersion7();
        var account = Guid.CreateVersion7();
        var payee = Guid.CreateVersion7();
        var otherPayee = Guid.CreateVersion7();
        var person = Guid.CreateVersion7();

        await h.ExecuteAsOwnerAsync(
            "INSERT INTO ledger.accounts (id, tenant_id, name, currency, opening_balance_minor, opening_date, created_at) " +
            $"VALUES ('{account}', '{tenant}', 'Everyday', 'EUR', 0, NULL, now())", ct);
        await h.ExecuteAsOwnerAsync(
            $"INSERT INTO ledger.payees (id, tenant_id, name, created_at) VALUES ('{payee}', '{tenant}', 'ACME', now())", ct);
        await h.ExecuteAsOwnerAsync(
            $"INSERT INTO ledger.payees (id, tenant_id, name, created_at) VALUES ('{otherPayee}', '{otherTenant}', 'ACME', now())", ct);

        string Insert(string tenantId, string payeeId, string date, string amount, string currency, string note, string actor, string version, string pending) =>
            "INSERT INTO ledger.transactions (id, tenant_id, account_id, kind, payee_id, occurred_on, amount_minor, currency, note, " +
            "created_by, last_edited_by, created_at, version, deleted_at, undo_until, undo_extensions) " +
            $"VALUES (gen_random_uuid(), '{tenantId}', '{account}', 'ordinary', '{payeeId}', {date}, {amount}, {currency}, {note}, " +
            $"'{actor}', '{actor}', now(), {version}, {pending})";

        const string Ok = "'2026-11-02'";
        const string NoPending = "NULL, NULL, 0";
        var good = Insert($"{tenant}", $"{payee}", Ok, "-1250", "'EUR'", "NULL", $"{person}", "1", NoPending);
        (await h.ExecuteAsOwnerAsync(good, ct)).Should().Be(1, "the control row is accepted");

        var cases = new (string Constraint, string Sql)[]
        {
            ("ck_transactions_amount", Insert($"{tenant}", $"{payee}", Ok, "0", "'EUR'", "NULL", $"{person}", "1", NoPending)),
            ("ck_transactions_amount", Insert($"{tenant}", $"{payee}", Ok, "9007199254740992", "'EUR'", "NULL", $"{person}", "1", NoPending)),
            ("ck_transactions_currency", Insert($"{tenant}", $"{payee}", Ok, "100", "'Eur'", "NULL", $"{person}", "1", NoPending)),
            ("ck_transactions_date", Insert($"{tenant}", $"{payee}", "'1989-12-31'", "100", "'EUR'", "NULL", $"{person}", "1", NoPending)),
            ("ck_transactions_note", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "''", $"{person}", "1", NoPending)),
            ("ck_transactions_actors", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "NULL", Guid.Empty.ToString("D"), "1", NoPending)),
            ("ck_transactions_version", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "NULL", $"{person}", "0", NoPending)),
            ("ck_transactions_pending", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "NULL", $"{person}", "1", "now(), NULL, 0")),
            ("ck_transactions_pending", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "NULL", $"{person}", "1", "NULL, now(), 0")),
            ("ck_transactions_pending", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "NULL", $"{person}", "1", "now(), now(), 0")),
            ("ck_transactions_undo_extensions", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "NULL", $"{person}", "1", "NULL, NULL, 1")),
            ("ck_transactions_undo_extensions", Insert($"{tenant}", $"{payee}", Ok, "100", "'EUR'", "NULL", $"{person}", "1", "now(), now() + interval '60 seconds', 21")),
            ("fk_transactions_payee", Insert($"{tenant}", $"{otherPayee}", Ok, "100", "'EUR'", "NULL", $"{person}", "1", NoPending)),
            ("fk_transactions_account", Insert($"{otherTenant}", $"{otherPayee}", Ok, "100", "'EUR'", "NULL", $"{person}", "1", NoPending)),
        };

        foreach (var (constraint, sql) in cases)
        {
            var act = () => h.ExecuteAsOwnerAsync(sql, ct);

            var failure = await act.Should().ThrowAsync<Npgsql.PostgresException>(constraint);
            failure.Which.ConstraintName.Should().Be(constraint, sql);
        }

        // A payee name is unique per space by its exact text: the same text in another space is fine, another case is a new payee.
        var duplicate = () => h.ExecuteAsOwnerAsync(
            $"INSERT INTO ledger.payees (id, tenant_id, name, created_at) VALUES (gen_random_uuid(), '{tenant}', 'ACME', now())", ct);
        (await duplicate.Should().ThrowAsync<Npgsql.PostgresException>()).Which.ConstraintName.Should().Be("ux_payees_tenant_name");
        (await h.ExecuteAsOwnerAsync(
            $"INSERT INTO ledger.payees (id, tenant_id, name, created_at) VALUES (gen_random_uuid(), '{tenant}', 'acme', now())", ct))
            .Should().Be(1, "ACME and acme are two payees until EP-05");

        // The composite key never cascades: an account that holds a transaction cannot be deleted.
        var deleteAccount = () => h.ExecuteAsOwnerAsync($"DELETE FROM ledger.accounts WHERE id = '{account}'", ct);
        (await deleteAccount.Should().ThrowAsync<Npgsql.PostgresException>()).Which.ConstraintName.Should().Be("fk_transactions_account");
    }

    [Fact]
    public async Task The_database_refuses_an_account_row_that_breaks_a_check()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);
        var tenant = Guid.CreateVersion7();

        // check name, currency literal, opening amount, opening date literal
        var cases = new (string Check, string Currency, string Minor, string Date)[]
        {
            ("ck_accounts_currency", "'Eur'", "0", "NULL"),
            ("ck_accounts_currency", "'EU1'", "0", "NULL"),
            ("ck_accounts_opening", "'EUR'", "500", "NULL"),
        };

        foreach (var (check, currency, minor, date) in cases)
        {
            var sql =
                "INSERT INTO ledger.accounts (id, tenant_id, name, currency, opening_balance_minor, opening_date, created_at) " +
                $"VALUES (gen_random_uuid(), '{tenant}', 'Name', {currency}, {minor}, {date}, now())";
            var act = () => h.ExecuteAsOwnerAsync(sql, ct);

            var failure = await act.Should().ThrowAsync<Npgsql.PostgresException>(sql);
            failure.Which.ConstraintName.Should().Be(check, sql);
        }

        foreach (var name in new[] { string.Empty, new string('x', 81) })
        {
            var sql =
                "INSERT INTO ledger.accounts (id, tenant_id, name, currency, opening_balance_minor, opening_date, created_at) " +
                $"VALUES (gen_random_uuid(), '{tenant}', '{name}', 'EUR', 0, NULL, now())";
            var act = () => h.ExecuteAsOwnerAsync(sql, ct);

            // An 81-character name is refused by varchar(80) before the check; an empty one by ck_accounts_name.
            var failure = await act.Should().ThrowAsync<Npgsql.PostgresException>();
            failure.Which.SqlState.Should().BeOneOf(
                Npgsql.PostgresErrorCodes.CheckViolation, Npgsql.PostgresErrorCodes.StringDataRightTruncation);
        }

        (await h.TotalLedgerRowsAsync(ct)).Should().Be(0);
    }

    [Fact]
    public async Task No_column_or_table_in_the_ledger_schema_is_an_IBAN_a_card_number_or_an_account_number()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);

        (await h.QueryAsOwnerAsync(
            "SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_schema = 'ledger' " +
            "AND (column_name ILIKE '%iban%' OR column_name ILIKE '%card%' OR column_name ILIKE '%account_number%' " +
            "OR column_name ILIKE '%acct%' OR column_name ILIKE '%sort_code%' OR column_name ILIKE '%routing%')", ct))
            .Should().BeEmpty();

        (await h.QueryAsOwnerAsync(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'ledger' AND table_name = 'accounts' ORDER BY column_name", ct))
            .Should().Equal("created_at", "currency", "id", "lock_version", "name", "opening_balance_minor", "opening_date", "tenant_id");

        (await h.QueryAsOwnerAsync(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'ledger' AND table_name = 'payees' ORDER BY column_name", ct))
            .Should().Equal("created_at", "id", "name", "search_key", "tenant_id");

        (await h.QueryAsOwnerAsync(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'ledger' AND table_name = 'transactions' ORDER BY column_name", ct))
            .Should().Equal(
                "account_id", "amount_minor", "category_id", "created_at", "created_by", "currency", "deleted_at", "id", "kind",
                "last_edited_by", "note", "occurred_on", "payee_id", "subcategory_id", "tenant_id", "undo_extensions", "undo_until",
                "version");
    }

    [Fact]
    public async Task No_ledger_column_holds_a_direction_a_balance_or_an_email_and_the_person_and_category_columns_are_plain_uuids()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await CreateAsync(pg, ct);

        // The balance is computed and the direction is the amount's sign (G2).
        (await h.QueryAsOwnerAsync(
            "SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_schema = 'ledger' " +
            "AND (column_name ILIKE '%direction%' OR column_name ILIKE '%email%' " +
            "OR (table_name = 'transactions' AND column_name ILIKE '%balance%'))", ct))
            .Should().BeEmpty();

        // #460: a category reference is an id only, never a name; the pair is never stored twice (the category is derived).
        (await h.QueryAsOwnerAsync(
            "SELECT table_name || '.' || column_name || '/' || data_type || '/' || is_nullable FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND column_name ILIKE '%categor%' ORDER BY table_name, column_name", ct))
            .Should().Equal(
                "category_favourites.category_id/uuid/YES", "category_favourites.subcategory_id/uuid/YES",
                "subcategories.category_id/uuid/NO", "transactions.category_id/uuid/YES", "transactions.subcategory_id/uuid/YES");

        // #463: whose mark it is, a person id only.
        (await h.QueryAsOwnerAsync(
            "SELECT column_name || '/' || data_type || '/' || is_nullable FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'category_favourites' ORDER BY column_name", ct))
            .Should().Equal(
                "category_id/uuid/YES", "created_at/timestamp with time zone/NO", "id/uuid/NO", "person_id/uuid/NO",
                "subcategory_id/uuid/YES", "tenant_id/uuid/NO");

        (await h.QueryAsOwnerAsync(
            "SELECT column_name || '/' || data_type || '/' || is_nullable FROM information_schema.columns " +
            "WHERE table_schema = 'ledger' AND table_name = 'transactions' AND column_name IN ('created_by', 'last_edited_by') ORDER BY column_name", ct))
            .Should().Equal("created_by/uuid/NO", "last_edited_by/uuid/NO");
    }
}
