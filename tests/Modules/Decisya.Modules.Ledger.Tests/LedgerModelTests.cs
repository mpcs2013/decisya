using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G2 R-413-4 (the model half of R-L11 extended): the Ledger model holds exactly the listed entities, all
/// tenant-scoped in schema <c>ledger</c>; every index and alternate key starts with <c>tenant_id</c>; the money
/// columns are exactly the two <c>bigint</c> minor-unit columns, each next to a <c>char(3)</c> currency; dates are
/// <c>date</c> and instants <c>timestamptz</c>; the named keys, indexes and checks exist; both foreign keys are
/// composite on <c>tenant_id</c> and never cascade; and the migration snapshot matches the model. The model is read
/// from the design-time factory: no connection is ever opened.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerModelTests
{
    private const string NameKeySql = "lower(normalize(name, NFC) COLLATE \"pg_c_utf8\")";

    // G2 D1 (#478), word for word.
    private const string PayeeSearchKeySql =
        "normalize(replace(replace(replace(translate(" +
        "lower(regexp_replace(normalize(name, NFD), '[\\u0300-\\u036F]', '', 'g') COLLATE \"pg_c_utf8\"), " +
        "U&'\\00F8\\0142\\0111', 'old'), U&'\\00DF', 'ss'), U&'\\00E6', 'ae'), U&'\\0153', 'oe'), NFC)";

    private static LedgerDbContext NewContext() => new LedgerDesignTimeDbContextFactory().CreateDbContext([]);

    private static IEntityType Entity(IModel model, string clrName) =>
        model.GetEntityTypes().Single(e => e.ClrType.Name == clrName);

    [Fact]
    public void The_model_holds_exactly_the_account_transaction_and_category_entities_all_tenant_scoped_in_schema_ledger()
    {
        using var db = NewContext();
        var entities = db.Model.GetEntityTypes().ToList();

        entities.Select(e => e.ClrType.Name).Should().BeEquivalentTo(
            "Account", "AccountBook", "Payee", "LedgerTransaction", "Category", "Subcategory", "CategoryBook", "CategoryFavourite");
        entities.Should().OnlyContain(e => typeof(ITenantScoped).IsAssignableFrom(e.ClrType));
        entities.Select(e => e.GetSchema()).Should().OnlyContain(s => s == "ledger");
        entities.Select(e => e.GetTableName()).Should().BeEquivalentTo(
            "accounts", "account_books", "payees", "transactions", "categories", "subcategories", "category_books", "category_favourites");
    }

    [Fact]
    public void Every_index_and_every_alternate_key_starts_with_tenant_id()
    {
        using var db = NewContext();

        foreach (var entity in db.Model.GetEntityTypes())
        {
            entity.GetProperty("TenantId").GetColumnName().Should().Be("tenant_id", entity.ClrType.Name);

            foreach (var index in entity.GetIndexes())
            {
                index.Properties[0].GetColumnName().Should().Be("tenant_id", $"{entity.ClrType.Name}.{index.GetDatabaseName()}");
            }

            foreach (var key in entity.GetKeys().Where(k => !k.IsPrimaryKey()))
            {
                key.Properties[0].GetColumnName().Should().Be("tenant_id", $"{entity.ClrType.Name}.{key.GetName()}");
            }
        }
    }

    [Fact]
    public void The_money_columns_are_exactly_two_bigint_minor_unit_columns_each_next_to_a_char_3_currency()
    {
        using var db = NewContext();
        var properties = db.Model.GetEntityTypes()
            .SelectMany(e => e.GetProperties().Select(p => (Table: e.GetTableName()!, Column: p.GetColumnName(), Type: p.GetColumnType())))
            .ToList();

        properties.Where(p => p.Column.EndsWith("_minor", StringComparison.Ordinal))
            .Select(p => $"{p.Table}.{p.Column}/{p.Type}")
            .Should().BeEquivalentTo("accounts.opening_balance_minor/bigint", "transactions.amount_minor/bigint");

        properties.Where(p => p.Column == "currency")
            .Select(p => $"{p.Table}/{p.Type}")
            .Should().BeEquivalentTo("accounts/char(3)", "transactions/char(3)");

        properties.Select(p => p.Type).Should().NotContain(["double precision", "real", "numeric", "money"]);
    }

    [Fact]
    public void Dates_are_date_columns_and_every_instant_is_timestamptz()
    {
        using var db = NewContext();
        var properties = db.Model.GetEntityTypes().SelectMany(e => e.GetProperties()).ToList();

        properties.Where(p => p.GetColumnName() is "occurred_on" or "opening_date")
            .Select(p => p.GetColumnType()).Should().OnlyContain(t => t == "date").And.HaveCount(2);

        var instants = properties.Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(Instant)).ToList();
        instants.Select(p => p.GetColumnName()).Should().BeEquivalentTo(
            "created_at", "created_at", "created_at", "created_at", "created_at", "created_at", "created_at", "created_at",
            "deleted_at", "undo_until");
        instants.Select(p => p.GetColumnType()).Should().OnlyContain(t => t == "timestamp with time zone");
    }

    [Fact]
    public void The_named_keys_indexes_and_checks_exist()
    {
        using var db = NewContext();

        Entity(db.GetService<IDesignTimeModel>().Model, "Account").GetCheckConstraints().Select(c => c.Name)
            .Should().BeEquivalentTo("ck_accounts_currency", "ck_accounts_name", "ck_accounts_opening");
        Entity(db.GetService<IDesignTimeModel>().Model, "Account").GetKeys().Where(k => !k.IsPrimaryKey()).Select(k => k.GetName()).Should().Equal("ak_accounts_tenant_id");

        var payee = Entity(db.GetService<IDesignTimeModel>().Model, "Payee");
        payee.GetCheckConstraints().Select(c => c.Name).Should().Equal("ck_payees_name");
        payee.GetKeys().Where(k => !k.IsPrimaryKey()).Select(k => k.GetName()).Should().Equal("ak_payees_tenant_id");
        payee.GetIndexes().Select(i => i.GetDatabaseName()).Should().Equal("ux_payees_tenant_name");
        payee.GetIndexes().Single().IsUnique.Should().BeTrue("one payee per exact name per space (G1 Q1)");

        var transaction = Entity(db.GetService<IDesignTimeModel>().Model, "LedgerTransaction");
        transaction.GetCheckConstraints().Select(c => c.Name).Should().BeEquivalentTo(
            "ck_transactions_actors", "ck_transactions_amount", "ck_transactions_currency", "ck_transactions_date",
            "ck_transactions_note", "ck_transactions_pending", "ck_transactions_undo_extensions", "ck_transactions_version",
            "ck_transactions_kind", "ck_transactions_kind_fields", "ck_transactions_category_choice", "ck_transactions_adjustment_category");
        transaction.GetIndexes().Select(i => i.GetDatabaseName()).Should().BeEquivalentTo(
            "ix_transactions_tenant_account_order", "ix_transactions_tenant_pending", "ix_transactions_tenant_payee",
            "ix_transactions_tenant_category", "ix_transactions_tenant_subcategory", "ix_transactions_tenant_live_order");

        // #477 (R-477-8): the order index of the space's list, over live rows only, and the payee filter's generated key.
        var liveOrder = transaction.GetIndexes().Single(i => i.GetDatabaseName() == "ix_transactions_tenant_live_order");
        liveOrder.Properties.Select(p => p.GetColumnName()).Should().Equal("tenant_id", "occurred_on", "created_at", "id");
        liveOrder.GetFilter().Should().Be("deleted_at IS NULL");
        // #478 (R-478-3): the payee key is its own stored generated column; name_key is the category levels' only.
        payee.GetProperties().Select(p => p.GetColumnName()).Should().NotContain("name_key");
        var payeeKey = payee.GetProperty("SearchKey");
        payeeKey.GetColumnName().Should().Be("search_key");
        payeeKey.IsNullable.Should().BeFalse();
        payeeKey.GetComputedColumnSql().Should().Be(PayeeSearchKeySql);
        payeeKey.GetIsStored().Should().BeTrue();
        payeeKey.ValueGenerated.Should().Be(ValueGenerated.OnAddOrUpdate);

        // #460: the two category levels, their unique name keys (the stored generated column) and the space's book.
        var category = Entity(db.GetService<IDesignTimeModel>().Model, "Category");
        category.GetCheckConstraints().Select(c => c.Name).Should().Equal("ck_categories_name");
        category.GetKeys().Where(k => !k.IsPrimaryKey()).Select(k => k.GetName()).Should().Equal("ak_categories_tenant_id");
        category.GetIndexes().Should().ContainSingle(i => i.IsUnique).Which.GetDatabaseName().Should().Be("ux_categories_tenant_name_key");
        category.GetProperty("NameKey").GetColumnName().Should().Be("name_key");
        category.GetProperty("NameKey").GetComputedColumnSql().Should().Be(NameKeySql);
        category.GetProperty("NameKey").GetIsStored().Should().BeTrue();

        var subcategory = Entity(db.GetService<IDesignTimeModel>().Model, "Subcategory");
        subcategory.GetCheckConstraints().Select(c => c.Name).Should().Equal("ck_subcategories_name");
        subcategory.GetKeys().Where(k => !k.IsPrimaryKey()).Select(k => k.GetName()).Should().Equal("ak_subcategories_tenant_id");
        subcategory.GetIndexes().Should().ContainSingle(i => i.IsUnique).Which.GetDatabaseName()
            .Should().Be("ux_subcategories_tenant_category_name_key");
        subcategory.GetProperty("NameKey").GetColumnName().Should().Be("name_key");
        subcategory.GetProperty("NameKey").GetComputedColumnSql().Should().Be(NameKeySql);
        subcategory.GetProperty("NameKey").GetIsStored().Should().BeTrue();

        var categoryBook = Entity(db.GetService<IDesignTimeModel>().Model, "CategoryBook");
        categoryBook.GetCheckConstraints().Select(c => c.Name).Should().Equal("ck_category_books_starter_offer");
        categoryBook.GetIndexes().Should().ContainSingle(i => i.IsUnique).Which.GetDatabaseName().Should().Be("ux_category_books_tenant");
        transaction.GetIndexes().Single(i => i.GetDatabaseName() == "ix_transactions_tenant_pending").GetFilter()
            .Should().Be("deleted_at IS NOT NULL");
        transaction.GetIndexes().Single(i => i.GetDatabaseName() == "ix_transactions_tenant_account_order").GetFilter()
            .Should().BeNull("the register's order index is not partial: the account key check uses it");
    }

    [Fact]
    public void The_undo_extensions_check_builds_its_upper_bound_from_the_hard_bound()
    {
        using var db = NewContext();

        var check = Entity(db.GetService<IDesignTimeModel>().Model, "LedgerTransaction").GetCheckConstraints().Single(c => c.Name == "ck_transactions_undo_extensions");

        check.Sql.Should().Contain($"BETWEEN 0 AND {LedgerModule.UndoMaxExtensionsMax}");
    }

    [Fact]
    public void Every_transaction_and_subcategory_foreign_key_is_composite_on_tenant_id_and_never_cascades()
    {
        using var db = NewContext();
        var keys = Entity(db.Model, "LedgerTransaction").GetForeignKeys().ToList();

        keys.Select(k => k.GetConstraintName()).Should().BeEquivalentTo(
            "fk_transactions_account", "fk_transactions_payee", "fk_transactions_category", "fk_transactions_subcategory");
        keys.Should().OnlyContain(k => k.Properties.Count == 2 && k.Properties[0].GetColumnName() == "tenant_id");
        keys.Select(k => k.PrincipalEntityType.ClrType.Name).Should().BeEquivalentTo("Account", "Payee", "Category", "Subcategory");
        keys.Single(k => k.GetConstraintName() == "fk_transactions_category").IsRequired.Should().BeFalse();
        keys.Single(k => k.GetConstraintName() == "fk_transactions_subcategory").IsRequired.Should().BeFalse();

        var parent = Entity(db.Model, "Subcategory").GetForeignKeys().Should().ContainSingle().Which;
        parent.GetConstraintName().Should().Be("fk_subcategories_category");
        parent.Properties.Should().HaveCount(2);
        parent.Properties[0].GetColumnName().Should().Be("tenant_id");
        parent.DeleteBehavior.Should().Be(DeleteBehavior.NoAction);
        keys.Should().OnlyContain(k => k.DeleteBehavior == DeleteBehavior.NoAction || k.DeleteBehavior == DeleteBehavior.Restrict);
        keys.Single(k => k.GetConstraintName() == "fk_transactions_account").IsRequired.Should().BeTrue();
        keys.Single(k => k.GetConstraintName() == "fk_transactions_payee").IsRequired
            .Should().BeFalse("a balance adjustment has no payee (#394, A16), so the payee key is optional");
    }

    [Fact]
    public void The_transaction_version_is_the_concurrency_token_and_the_actors_are_person_ids_stored_as_uuid()
    {
        using var db = NewContext();
        var transaction = Entity(db.Model, "LedgerTransaction");

        transaction.GetProperty("Version").IsConcurrencyToken.Should().BeTrue();
        transaction.GetProperty("CreatedBy").GetColumnType().Should().Be("uuid");
        transaction.GetProperty("LastEditedBy").GetColumnType().Should().Be("uuid");
        transaction.GetProperty("Note").IsNullable.Should().BeTrue();
        transaction.GetProperty("PayeeId").IsNullable.Should().BeTrue("a balance adjustment has no payee (#394, A16)");
        transaction.GetProperty("Kind").IsNullable.Should().BeFalse();
        transaction.GetProperty("DeletedAt").IsNullable.Should().BeTrue();
        transaction.GetProperty("UndoUntil").IsNullable.Should().BeTrue();
    }

    /// <summary>Issue #394, G2 R-394-4 and D1: the stored kind is a text code through the explicit converter, with no default in the model.</summary>
    [Fact]
    public void The_kind_is_a_varchar_32_not_null_text_code_through_the_explicit_converter_with_no_default_and_no_generated_value()
    {
        using var db = NewContext();
        var kind = Entity(db.GetService<IDesignTimeModel>().Model, "LedgerTransaction").GetProperty("Kind");

        kind.GetColumnName().Should().Be("kind");
        kind.GetColumnType().Should().Be("character varying(32)");
        kind.GetMaxLength().Should().Be(32);
        kind.IsNullable.Should().BeFalse();
        kind.GetValueConverter().Should().BeOfType<TransactionKindConverter>("the stored code never follows the enum's name or number");
        kind.FindAnnotation("Relational:DefaultValue").Should().BeNull("every insert must state its kind: a code path that forgot it fails loudly (D1)");
        kind.GetDefaultValueSql().Should().BeNull();
        kind.ValueGenerated.Should().Be(ValueGenerated.Never);
    }

    /// <summary>Issue #394, G2 R-394-4 and D1: both checks carry the D1 text, built from the converter's constants.</summary>
    [Fact]
    public void The_two_kind_checks_carry_the_text_of_the_design_built_from_the_converters_constants()
    {
        using var db = NewContext();
        var checks = Entity(db.GetService<IDesignTimeModel>().Model, "LedgerTransaction").GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql);

        checks["ck_transactions_kind"].Should().Be(
            $"kind IN ('{TransactionKindConverter.Ordinary}', '{TransactionKindConverter.BalanceAdjustment}')");
        checks["ck_transactions_kind_fields"].Should().Be(
            $"(kind = '{TransactionKindConverter.Ordinary}' AND payee_id IS NOT NULL) OR (kind = '{TransactionKindConverter.BalanceAdjustment}' AND payee_id IS NULL AND note IS NULL)");
        TransactionKindConverter.Ordinary.Should().Be("ordinary");
        TransactionKindConverter.BalanceAdjustment.Should().Be("balance_adjustment");
    }

    /// <summary>Issue #478, R-478-3: the payee search key is the last Ledger migration.</summary>
    [Fact]
    public void The_last_Ledger_migration_is_FoldPayeeSearchKey()
    {
        using var db = NewContext();

        db.Database.GetMigrations().Last().Should().EndWith("_FoldPayeeSearchKey");
    }

    /// <summary>Issue #478, G3 M478-04: one drop and one add of a stored column, and no SQL of its own (no backfill).</summary>
    [Fact]
    public void The_payee_search_key_migration_is_one_drop_and_one_stored_add()
    {
        var operations = new Decisya.Modules.Ledger.Infrastructure.Migrations.FoldPayeeSearchKey().UpOperations;

        operations.Should().HaveCount(2);
        operations[0].Should().BeOfType<DropColumnOperation>().Which.Name.Should().Be("name_key");
        var add = operations[1].Should().BeOfType<AddColumnOperation>().Which;
        add.Name.Should().Be("search_key");
        add.Table.Should().Be("payees");
        add.IsStored.Should().BeTrue();
        add.IsNullable.Should().BeFalse();
        add.ComputedColumnSql.Should().Be(PayeeSearchKeySql);
    }

    /// <summary>
    /// Issue #463, G2 Q1 and R-463-4: exactly one of the two references (check), a real person (check), one mark per
    /// person and entry (two partial unique keys), child-lookup indexes, and composite keys that never cascade.
    /// </summary>
    [Fact]
    public void The_favourite_has_its_checks_partial_unique_keys_indexes_and_composite_no_action_keys()
    {
        using var db = NewContext();
        var favourite = Entity(db.GetService<IDesignTimeModel>().Model, "CategoryFavourite");

        favourite.GetCheckConstraints().Select(c => c.Name).Should().BeEquivalentTo(
            "ck_category_favourites_target", "ck_category_favourites_person");
        favourite.GetIndexes().Select(i => i.GetDatabaseName()).Should().BeEquivalentTo(
            "ux_category_favourites_category", "ux_category_favourites_subcategory",
            "ix_category_favourites_tenant_category", "ix_category_favourites_tenant_subcategory");

        foreach (var (name, filter, last) in new[]
        {
            ("ux_category_favourites_category", "category_id IS NOT NULL", "category_id"),
            ("ux_category_favourites_subcategory", "subcategory_id IS NOT NULL", "subcategory_id"),
        })
        {
            var index = favourite.GetIndexes().Single(i => i.GetDatabaseName() == name);
            index.IsUnique.Should().BeTrue(name);
            index.GetFilter().Should().Be(filter, name);
            index.Properties.Select(p => p.GetColumnName()).Should().Equal("tenant_id", "person_id", last);
        }

        var keys = favourite.GetForeignKeys().ToList();
        keys.Select(k => k.GetConstraintName()).Should().BeEquivalentTo(
            "fk_category_favourites_category", "fk_category_favourites_subcategory");
        keys.Should().OnlyContain(k => k.Properties.Count == 2 && k.Properties[0].GetColumnName() == "tenant_id");
        keys.Should().OnlyContain(k => k.DeleteBehavior == DeleteBehavior.NoAction);
        keys.Should().OnlyContain(k => !k.IsRequired);

        favourite.GetProperty("PersonId").GetColumnName().Should().Be("person_id");
        favourite.GetProperty("PersonId").GetColumnType().Should().Be("uuid");
        favourite.GetProperty("PersonId").IsNullable.Should().BeFalse();
    }

    [Fact]
    public void The_migration_snapshot_matches_the_model_with_no_pending_changes()
    {
        using var db = NewContext();

        db.Database.HasPendingModelChanges().Should().BeFalse("a model change needs a new migration (ef-migration skill)");
    }
}
