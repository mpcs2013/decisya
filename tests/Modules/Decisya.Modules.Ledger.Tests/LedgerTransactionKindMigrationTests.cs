using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using static Decisya.Modules.Ledger.Tests.TestSupport.TransactionHarness;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G2 D1, G1 Story 5 "The kind is stored, returned and fixed" and G3 M394-03 (c) and (e), against a real Postgres 18 database
/// migrated by the real runner: rows that existed before <c>AddTransactionKind</c> read <c>ordinary</c> afterwards with 0 rows without a kind and
/// no column default left; the two checks exist, are validated and read from <c>pg_constraint</c> (not only from the EF model); the database
/// refuses an adjustment with a payee, an adjustment with a note, an ordinary row without a payee and an unknown kind; the migration's
/// <c>Down</c> fails once an adjustment exists and leaves it as it was (roll forward only); a second run converges.
/// </summary>
[Trait("Category", "Integration")]
public sealed class LedgerTransactionKindMigrationTests(PostgresFixture pg)
{
    private const string Previous = "20261212194235_AddTransactionsAndPayees";

    private static readonly Guid TenantGuid = Space.Value;
    private static readonly Guid AccountGuid = Guid.Parse("0197c8a0-0000-7000-8000-0000000000a1");
    private static readonly Guid PayeeGuid = Guid.Parse("0197c8a0-0000-7000-8000-0000000000b1");

    private static async Task MigrateAsync(LedgerHarness h, string? target, CancellationToken ct)
    {
        await using var db = new LedgerDbContext(h.NewOptions(), new TestCurrentTenant());
        await db.GetService<IMigrator>().MigrateAsync(target, ct);
    }

    private static Task<int> SeedAccountAndPayeeAsync(LedgerHarness h, CancellationToken ct) =>
        h.ExecuteAsOwnerAsync(
            "INSERT INTO ledger.accounts (id, tenant_id, name, currency, opening_balance_minor, opening_date, created_at) " +
            $"VALUES ('{AccountGuid}', '{TenantGuid}', 'Everyday', 'EUR', 100000, DATE '2026-12-01', now()); " +
            $"INSERT INTO ledger.payees (id, tenant_id, name, created_at) VALUES ('{PayeeGuid}', '{TenantGuid}', 'ACME', now())",
            ct);

    private static string InsertWithKind(string kind, string payee, string note) =>
        "INSERT INTO ledger.transactions (id, tenant_id, account_id, kind, payee_id, occurred_on, amount_minor, currency, note, " +
        "created_by, last_edited_by, created_at, version, deleted_at, undo_until, undo_extensions) " +
        $"VALUES (gen_random_uuid(), '{TenantGuid}', '{AccountGuid}', '{kind}', {payee}, DATE '2026-12-10', 100, 'EUR', {note}, " +
        $"'{PersonA.Value}', '{PersonA.Value}', now(), 1, NULL, NULL, 0)";

    private static string InsertWithoutKind(string note, string pending) =>
        "INSERT INTO ledger.transactions (id, tenant_id, account_id, payee_id, occurred_on, amount_minor, currency, note, " +
        "created_by, last_edited_by, created_at, version, deleted_at, undo_until, undo_extensions) " +
        $"VALUES (gen_random_uuid(), '{TenantGuid}', '{AccountGuid}', '{PayeeGuid}', DATE '2026-12-10', -100, 'EUR', {note}, " +
        $"'{PersonA.Value}', '{PersonA.Value}', now(), 1, {pending})";

    [Fact]
    public async Task Every_existing_row_reads_ordinary_after_the_migration_and_no_default_is_left()
    {
        // G2 D1, M394-03 (e): the column is added with a constant default, then the default is dropped; every pre-existing row is "ordinary", 0 without a kind.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        await MigrateAsync(h, Previous, ct);
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'ledger' AND table_name = 'transactions' AND column_name = 'kind'", ct))
            .Should().Be(0, "the database stands at the previous migration");
        await SeedAccountAndPayeeAsync(h, ct);
        await h.ExecuteAsOwnerAsync(InsertWithoutKind("NULL", "NULL, NULL, 0"), ct);
        await h.ExecuteAsOwnerAsync(InsertWithoutKind("'a note'", "NULL, NULL, 0"), ct);
        await h.ExecuteAsOwnerAsync(InsertWithoutKind("NULL", "now(), now() + interval '60 seconds', 0"), ct);
        var historyBefore = await h.CountAsOwnerAsync("SELECT count(*) FROM ledger.\"__EFMigrationsHistory\"", ct);

        await MigrateAsync(h, null, ct);

        // AddTransactionKind, since #460 AddCategories, since #463 AddCategoryFavourites, since #477 AddTransactionSearch and
        // since #478 FoldPayeeSearchKey apply after the previous migration.
        const int LaterMigrations = 5;
        (await h.QueryAsOwnerAsync("SELECT kind FROM ledger.transactions ORDER BY id", ct))
            .Should().HaveCount(3).And.OnlyContain(kind => kind == "ordinary");
        (await h.CountAsOwnerAsync("SELECT count(*) FROM ledger.transactions WHERE kind IS NULL", ct)).Should().Be(0);
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'ledger' AND table_name = 'transactions' " +
            "AND column_name = 'kind' AND column_default IS NULL AND is_nullable = 'NO' AND character_maximum_length = 32", ct))
            .Should().Be(1, "kind is varchar(32) not null with no default, so an insert that forgets the kind fails loudly");
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'ledger' AND table_name = 'transactions' " +
            "AND column_name = 'payee_id' AND is_nullable = 'YES'", ct))
            .Should().Be(1, "the payee is optional for the adjustment kind");
        (await h.CountAsOwnerAsync("SELECT count(*) FROM ledger.\"__EFMigrationsHistory\"", ct)).Should().Be(historyBefore + LaterMigrations);

        // Going back to the previous migration dropped the category tables (#460), and the raw MigrateAsync above created them
        // again without grants. The real migrator applies the role grants, as a deployment does, before the application reads.
        await h.RunMigratorAsync(ct);

        // The application reads a migrated row: kind ordinary, its payee text, no 5xx on the nullable payee projection.
        var stored = await h.StoredTransactionsAsync(ct);
        stored.Should().HaveCount(3).And.OnlyContain(t => t.Kind == "ordinary" && t.PayeeId == PayeeGuid);
        var read = await h.GetTransactionAsync(Space, stored.First(t => !t.Deleted).Id, ct);
        read.Should().NotBeNull();
        read!.Kind.Should().Be(TransactionKinds.Ordinary);
        read.Payee.Should().Be("ACME");

        // A second run converges: nothing is pending and nothing changes.
        await MigrateAsync(h, null, ct);
        (await h.CountAsOwnerAsync("SELECT count(*) FROM ledger.\"__EFMigrationsHistory\"", ct)).Should().Be(historyBefore + LaterMigrations);
        (await h.QueryAsOwnerAsync("SELECT kind FROM ledger.transactions", ct)).Should().OnlyContain(kind => kind == "ordinary");
    }

    [Theory]
    [InlineData("ck_transactions_kind", "'ordinary'")]
    [InlineData("ck_transactions_kind", "'balance_adjustment'")]
    [InlineData("ck_transactions_kind_fields", "payee_id IS NULL")]
    [InlineData("ck_transactions_kind_fields", "payee_id IS NOT NULL")]
    public async Task Both_checks_exist_validated_in_the_catalogue_with_the_text_of_the_design(string constraint, string fragment)
    {
        // M394-03 (c): read from pg_constraint, never NOT VALID; the definition names the stored codes.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);

        (await h.CountAsOwnerAsync(
            $"SELECT count(*) FROM pg_constraint WHERE conname = '{constraint}' AND conrelid = 'ledger.transactions'::regclass AND contype = 'c' AND convalidated", ct))
            .Should().Be(1, constraint);
        (await h.QueryAsOwnerAsync(
            $"SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = '{constraint}' AND conrelid = 'ledger.transactions'::regclass", ct))
            .Should().ContainSingle().Which.Should().Contain(fragment);
    }

    [Fact]
    public async Task The_database_refuses_an_adjustment_with_a_payee_or_a_note_an_ordinary_row_without_a_payee_and_an_unknown_kind()
    {
        // Story 5 "the database refuses a row of the kind adjustment that holds a payee, and a row of the kind ordinary without a payee"; M394-03 (c).
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        await SeedAccountAndPayeeAsync(h, ct);
        var payee = $"'{PayeeGuid}'";

        (await h.ExecuteAsOwnerAsync(InsertWithKind("balance_adjustment", "NULL", "NULL"), ct)).Should().Be(1, "a valid adjustment: no payee, no note");
        (await h.ExecuteAsOwnerAsync(InsertWithKind("ordinary", payee, "NULL"), ct)).Should().Be(1, "a valid ordinary row: a payee");
        (await h.ExecuteAsOwnerAsync(InsertWithKind("ordinary", payee, "'a note'"), ct)).Should().Be(1, "an ordinary row may hold a note");
        var rowsBefore = await h.StoredTransactionsAsync(ct);

        var cases = new (string Constraint, string Sql)[]
        {
            ("ck_transactions_kind_fields", InsertWithKind("balance_adjustment", payee, "NULL")),
            ("ck_transactions_kind_fields", InsertWithKind("balance_adjustment", "NULL", "'a note'")),
            ("ck_transactions_kind_fields", InsertWithKind("balance_adjustment", payee, "'a note'")),
            ("ck_transactions_kind_fields", InsertWithKind("ordinary", "NULL", "NULL")),
            ("ck_transactions_kind", InsertWithKind("other", payee, "NULL")),
            ("ck_transactions_kind", InsertWithKind("balanceAdjustment", "NULL", "NULL")),
            ("ck_transactions_kind", InsertWithKind("Ordinary", payee, "NULL")),
        };

        foreach (var (constraint, sql) in cases)
        {
            var act = () => h.ExecuteAsOwnerAsync(sql, ct);

            var failure = await act.Should().ThrowAsync<PostgresException>(constraint);
            failure.Which.SqlState.Should().Be(PostgresErrorCodes.CheckViolation, sql);
            failure.Which.ConstraintName.Should().Be(constraint, sql);
        }

        (await h.StoredTransactionsAsync(ct)).Should().BeEquivalentTo(rowsBefore, "no refused row was stored");
    }

    [Fact]
    public async Task An_insert_that_forgets_the_kind_is_refused_because_the_column_has_no_default()
    {
        // D1: the final schema has no default, so a code path that forgot the kind fails instead of silently becoming "ordinary".
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        await SeedAccountAndPayeeAsync(h, ct);

        var act = () => h.ExecuteAsOwnerAsync(InsertWithoutKind("NULL", "NULL, NULL, 0"), ct);

        var failure = await act.Should().ThrowAsync<PostgresException>();
        failure.Which.SqlState.Should().Be(PostgresErrorCodes.NotNullViolation);
        (await h.StoredTransactionsAsync(ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task The_migrations_down_fails_once_an_adjustment_exists_and_leaves_everything_as_it_was()
    {
        // The rollback note of the migration and its script: "It fails once any balance adjustment exists, because its payee_id is null.
        // Roll forward." The failed step is one migration transaction, so the adjustment and the kind column are still there.
        var ct = TestContext.Current.CancellationToken;
        await using var h = await StartAsync(pg, ct);
        await SeedAccountAndPayeeAsync(h, ct);
        await h.ExecuteAsOwnerAsync(InsertWithKind("balance_adjustment", "NULL", "NULL"), ct);

        var act = () => MigrateAsync(h, Previous, ct);

        var failure = await act.Should().ThrowAsync<Exception>();
        var innermost = failure.Which;
        while (innermost.InnerException is { } inner)
        {
            innermost = inner;
        }

        innermost.Should().BeOfType<PostgresException>().Which.SqlState.Should().BeOneOf(
            PostgresErrorCodes.NotNullViolation, PostgresErrorCodes.ForeignKeyViolation);
        (await h.CountAsOwnerAsync("SELECT count(*) FROM ledger.transactions WHERE kind = 'balance_adjustment' AND payee_id IS NULL", ct)).Should().Be(1);
        (await h.CountAsOwnerAsync(
            "SELECT count(*) FROM pg_constraint WHERE conname IN ('ck_transactions_kind', 'ck_transactions_kind_fields') AND conrelid = 'ledger.transactions'::regclass", ct))
            .Should().Be(2);
    }
}
