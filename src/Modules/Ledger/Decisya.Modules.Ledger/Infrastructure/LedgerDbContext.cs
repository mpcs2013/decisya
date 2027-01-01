using Decisya.Infrastructure.Persistence;
using Decisya.Infrastructure.Persistence.Conversions;
using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Ledger.Infrastructure;

/// <summary>
/// The Ledger module's <see cref="TenantDbContext"/> (issue #341, module-scaffold step 6; G2). Schema
/// <c>ledger</c>: tables <c>accounts</c>, <c>account_books</c>, <c>payees</c>, <c>transactions</c>, <c>categories</c>,
/// <c>subcategories</c>, <c>category_books</c> and <c>category_favourites</c>. Public only because the migrator builds it;
/// the <c>DbSet</c>s and the entities are internal.
/// </summary>
public sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options, ICurrentTenant currentTenant)
    : TenantDbContext(options, currentTenant)
{
    /// <summary>The module's schema name (also <c>LedgerModule.Schema</c>).</summary>
    internal const string Schema = LedgerModule.Schema;

    internal DbSet<Account> Accounts => Set<Account>();

    internal DbSet<AccountBook> AccountBooks => Set<AccountBook>();

    internal DbSet<Payee> Payees => Set<Payee>();

    internal DbSet<LedgerTransaction> Transactions => Set<LedgerTransaction>();

    internal DbSet<Category> Categories => Set<Category>();

    internal DbSet<Subcategory> Subcategories => Set<Subcategory>();

    internal DbSet<CategoryBook> CategoryBooks => Set<CategoryBook>();

    internal DbSet<CategoryFavourite> CategoryFavourites => Set<CategoryFavourite>();

    /// <summary>The database's uniqueness key: the same function as <c>CategoryName.Key</c> (issue #460, G2 Q3).</summary>
    private const string NameKeySql = "lower(normalize(name, NFC) COLLATE \"pg_c_utf8\")";

    /// <summary>
    /// The payee search key (issue #478, G1 Q1 B): NFD, marks U+0300..U+036F dropped, pg_c_utf8 lower,
    /// U+00F8 U+0142 U+0111 to o l d, U+00DF U+00E6 U+0153 to ss ae oe, NFC. The same function as
    /// <c>PayeeSearchFold.Fold</c>. Built-in immutable functions only, as a generated column requires.
    /// </summary>
    private const string PayeeSearchKeySql =
        "normalize(replace(replace(replace(translate(" +
        "lower(regexp_replace(normalize(name, NFD), '[\\u0300-\\u036F]', '', 'g') COLLATE \"pg_c_utf8\"), " +
        "U&'\\00F8\\0142\\0111', 'old'), U&'\\00DF', 'ss'), U&'\\00E6', 'ae'), U&'\\0153', 'oe'), NFC)";

    protected override void OnTenantModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Account>(account =>
        {
            account.ToTable(LedgerModule.AccountsTable, table =>
            {
                table.HasCheckConstraint("ck_accounts_currency", "currency ~ '^[A-Z]{3}$'");
                table.HasCheckConstraint("ck_accounts_name", $"char_length(name) BETWEEN 1 AND {AccountName.MaxLength}");
                table.HasCheckConstraint("ck_accounts_opening", "opening_date IS NOT NULL OR opening_balance_minor = 0");
            });

            account.HasKey(a => a.Id);
            account.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
            account.Property(a => a.TenantId).HasColumnName("tenant_id");
            account.Property(a => a.Name).HasColumnName("name").HasMaxLength(AccountName.MaxLength).IsRequired();
            account.Property(a => a.Currency).HasColumnName("currency").HasColumnType("char(3)").IsRequired();
            account.Property(a => a.OpeningBalanceMinor).HasColumnName("opening_balance_minor").IsRequired();
            account.Property(a => a.OpeningDate).HasColumnName("opening_date");
            account.Property(a => a.CreatedAt).HasColumnName("created_at").IsRequired();
            account.Property(a => a.LockVersion).HasColumnName("lock_version").IsRequired().HasDefaultValue(0L);
            account.Ignore(a => a.OpeningBalance);

            account.HasIndex(a => new { a.TenantId, a.CreatedAt, a.Id }).HasDatabaseName("ix_accounts_tenant_created");

            // The principal key of fk_transactions_account (a transaction can never point at another space's account).
            account.HasAlternateKey(a => new { a.TenantId, a.Id }).HasName("ak_accounts_tenant_id");
        });

        modelBuilder.Entity<Payee>(payee =>
        {
            payee.ToTable(LedgerModule.PayeesTable, table =>
            {
                table.HasCheckConstraint("ck_payees_name", $"char_length(name) BETWEEN 1 AND {PayeeName.MaxLength}");
            });

            payee.HasKey(p => p.Id);
            payee.Property(p => p.Id).HasColumnName("id").ValueGeneratedNever();
            payee.Property(p => p.TenantId).HasColumnName("tenant_id");
            payee.Property(p => p.Name).HasColumnName("name").HasMaxLength(PayeeName.MaxLength).IsRequired();
            payee.Property(p => p.SearchKey).HasColumnName("search_key").IsRequired().HasComputedColumnSql(PayeeSearchKeySql, stored: true);
            payee.Property(p => p.CreatedAt).HasColumnName("created_at").IsRequired();

            // The exact, case-sensitive match of Q1 B: Postgres compares text with the database's deterministic collation.
            payee.HasIndex(p => new { p.TenantId, p.Name }).IsUnique().HasDatabaseName("ux_payees_tenant_name");
            payee.HasAlternateKey(p => new { p.TenantId, p.Id }).HasName("ak_payees_tenant_id");
        });

        modelBuilder.Entity<LedgerTransaction>(transaction =>
        {
            transaction.ToTable(LedgerModule.TransactionsTable, table =>
            {
                table.HasCheckConstraint(
                    "ck_transactions_amount",
                    $"amount_minor <> 0 AND amount_minor BETWEEN -{TransactionLimits.MaxAmountMinor} AND {TransactionLimits.MaxAmountMinor}");
                table.HasCheckConstraint("ck_transactions_currency", "currency ~ '^[A-Z]{3}$'");
                table.HasCheckConstraint("ck_transactions_date", "occurred_on >= DATE '1990-01-01'");
                table.HasCheckConstraint(
                    "ck_transactions_note",
                    $"note IS NULL OR char_length(note) BETWEEN 1 AND {TransactionNote.MaxLength}");
                table.HasCheckConstraint(
                    "ck_transactions_pending",
                    "(deleted_at IS NULL) = (undo_until IS NULL) AND (undo_until IS NULL OR undo_until > deleted_at)");
                table.HasCheckConstraint(
                    "ck_transactions_undo_extensions",
                    $"undo_extensions BETWEEN 0 AND {UndoExtensionLimit.MaxExtensionsBound} AND (deleted_at IS NOT NULL OR undo_extensions = 0)");
                table.HasCheckConstraint("ck_transactions_version", "version >= 1");
                table.HasCheckConstraint(
                    "ck_transactions_kind",
                    $"kind IN ('{TransactionKindConverter.Ordinary}', '{TransactionKindConverter.BalanceAdjustment}')");
                table.HasCheckConstraint(
                    "ck_transactions_kind_fields",
                    $"(kind = '{TransactionKindConverter.Ordinary}' AND payee_id IS NOT NULL) OR (kind = '{TransactionKindConverter.BalanceAdjustment}' AND payee_id IS NULL AND note IS NULL)");
                table.HasCheckConstraint(
                    "ck_transactions_actors",
                    "created_by <> '00000000-0000-0000-0000-000000000000'::uuid AND last_edited_by <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.HasCheckConstraint("ck_transactions_category_choice", "category_id IS NULL OR subcategory_id IS NULL");
                table.HasCheckConstraint(
                    "ck_transactions_adjustment_category",
                    $"kind = '{TransactionKindConverter.Ordinary}' OR (category_id IS NULL AND subcategory_id IS NULL)");
            });

            transaction.HasKey(t => t.Id);
            transaction.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
            transaction.Property(t => t.TenantId).HasColumnName("tenant_id");
            transaction.Property(t => t.AccountId).HasColumnName("account_id").IsRequired();
            transaction.Property(t => t.Kind)
                .HasColumnName("kind")
                .HasMaxLength(32)
                .HasConversion<TransactionKindConverter>()
                .IsRequired();
            transaction.Property(t => t.PayeeId).HasColumnName("payee_id");
            transaction.Property(t => t.CategoryId).HasColumnName("category_id");
            transaction.Property(t => t.SubcategoryId).HasColumnName("subcategory_id");
            transaction.Property(t => t.OccurredOn).HasColumnName("occurred_on").IsRequired();
            transaction.Property(t => t.AmountMinor).HasColumnName("amount_minor").IsRequired();
            transaction.Property(t => t.Currency).HasColumnName("currency").HasColumnType("char(3)").IsRequired();
            transaction.Property(t => t.Note).HasColumnName("note").HasMaxLength(TransactionNote.MaxLength);
            transaction.Property(t => t.CreatedBy).HasColumnName("created_by").IsRequired();
            transaction.Property(t => t.LastEditedBy).HasColumnName("last_edited_by").IsRequired();
            transaction.Property(t => t.CreatedAt).HasColumnName("created_at").IsRequired();
            transaction.Property(t => t.Version).HasColumnName("version").IsRequired().IsConcurrencyToken();
            transaction.Property(t => t.DeletedAt).HasColumnName("deleted_at");
            transaction.Property(t => t.UndoUntil).HasColumnName("undo_until");
            transaction.Property(t => t.UndoExtensions).HasColumnName("undo_extensions").IsRequired();

            // Composite, space-scoped and never cascading (#393 carried items 1 and 2).
            transaction.HasOne<Account>()
                .WithMany()
                .HasForeignKey(t => new { t.TenantId, t.AccountId })
                .HasPrincipalKey(a => new { a.TenantId, a.Id })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_transactions_account");
            transaction.HasOne<Payee>()
                .WithMany()
                .HasForeignKey(t => new { t.TenantId, t.PayeeId })
                .HasPrincipalKey(p => new { p.TenantId, p.Id })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_transactions_payee");
            transaction.HasOne<Category>()
                .WithMany()
                .HasForeignKey(t => new { t.TenantId, t.CategoryId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_transactions_category");
            transaction.HasOne<Subcategory>()
                .WithMany()
                .HasForeignKey(t => new { t.TenantId, t.SubcategoryId })
                .HasPrincipalKey(s => new { s.TenantId, s.Id })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_transactions_subcategory");

            transaction.HasIndex(t => new { t.TenantId, t.CategoryId })
                .IncludeProperties(t => new { t.DeletedAt })
                .HasDatabaseName("ix_transactions_tenant_category");
            transaction.HasIndex(t => new { t.TenantId, t.SubcategoryId })
                .IncludeProperties(t => new { t.DeletedAt })
                .HasDatabaseName("ix_transactions_tenant_subcategory");

            transaction.HasIndex(t => new { t.TenantId, t.AccountId, t.OccurredOn, t.CreatedAt, t.Id })
                .IncludeProperties(t => new { t.AmountMinor, t.DeletedAt })
                .HasDatabaseName("ix_transactions_tenant_account_order");

            // Issue #477: the order of the space's list, over live rows only.
            transaction.HasIndex(t => new { t.TenantId, t.OccurredOn, t.CreatedAt, t.Id })
                .HasFilter("deleted_at IS NULL")
                .HasDatabaseName("ix_transactions_tenant_live_order");
            transaction.HasIndex(t => new { t.TenantId, t.AccountId, t.UndoUntil })
                .HasFilter("deleted_at IS NOT NULL")
                .HasDatabaseName("ix_transactions_tenant_pending");
            transaction.HasIndex(t => new { t.TenantId, t.PayeeId }).HasDatabaseName("ix_transactions_tenant_payee");
        });

        modelBuilder.Entity<AccountBook>(book =>
        {
            book.ToTable("account_books");
            book.HasKey(b => b.Id);
            book.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();
            book.Property(b => b.TenantId).HasColumnName("tenant_id");
            book.Property(b => b.LockVersion).HasColumnName("lock_version").IsRequired();
            book.Property(b => b.CreatedAt).HasColumnName("created_at").IsRequired();

            book.HasIndex(b => b.TenantId).IsUnique().HasDatabaseName("ux_account_books_tenant");
        });

        modelBuilder.Entity<Category>(category =>
        {
            category.ToTable(LedgerModule.CategoriesTable, table =>
            {
                table.HasCheckConstraint("ck_categories_name", $"char_length(name) BETWEEN 1 AND {CategoryName.MaxLength}");
            });

            category.HasKey(c => c.Id);
            category.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
            category.Property(c => c.TenantId).HasColumnName("tenant_id");
            category.Property(c => c.Name).HasColumnName("name").HasMaxLength(CategoryName.MaxLength).IsRequired();
            category.Property(c => c.NameKey).HasColumnName("name_key").IsRequired().HasComputedColumnSql(NameKeySql, stored: true);
            category.Property(c => c.CreatedAt).HasColumnName("created_at").IsRequired();

            category.HasIndex(c => new { c.TenantId, c.NameKey }).IsUnique().HasDatabaseName("ux_categories_tenant_name_key");
            category.HasAlternateKey(c => new { c.TenantId, c.Id }).HasName("ak_categories_tenant_id");
        });

        modelBuilder.Entity<Subcategory>(subcategory =>
        {
            subcategory.ToTable(LedgerModule.SubcategoriesTable, table =>
            {
                table.HasCheckConstraint("ck_subcategories_name", $"char_length(name) BETWEEN 1 AND {CategoryName.MaxLength}");
            });

            subcategory.HasKey(s => s.Id);
            subcategory.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
            subcategory.Property(s => s.TenantId).HasColumnName("tenant_id");
            subcategory.Property(s => s.CategoryId).HasColumnName("category_id").IsRequired();
            subcategory.Property(s => s.Name).HasColumnName("name").HasMaxLength(CategoryName.MaxLength).IsRequired();
            subcategory.Property(s => s.NameKey).HasColumnName("name_key").IsRequired().HasComputedColumnSql(NameKeySql, stored: true);
            subcategory.Property(s => s.CreatedAt).HasColumnName("created_at").IsRequired();

            subcategory.HasOne<Category>()
                .WithMany()
                .HasForeignKey(s => new { s.TenantId, s.CategoryId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_subcategories_category");

            subcategory.HasIndex(s => new { s.TenantId, s.CategoryId, s.NameKey })
                .IsUnique()
                .HasDatabaseName("ux_subcategories_tenant_category_name_key");
            subcategory.HasAlternateKey(s => new { s.TenantId, s.Id }).HasName("ak_subcategories_tenant_id");
        });

        modelBuilder.Entity<CategoryBook>(book =>
        {
            book.ToTable(LedgerModule.CategoryBooksTable, table =>
            {
                table.HasCheckConstraint(
                    "ck_category_books_starter_offer",
                    $"starter_offer IN ('{StarterOfferConverter.Pending}', '{StarterOfferConverter.Accepted}', '{StarterOfferConverter.Declined}', '{StarterOfferConverter.Withdrawn}')");
            });

            book.HasKey(b => b.Id);
            book.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();
            book.Property(b => b.TenantId).HasColumnName("tenant_id");
            book.Property(b => b.LockVersion).HasColumnName("lock_version").IsRequired();
            book.Property(b => b.StarterOffer)
                .HasColumnName("starter_offer")
                .HasMaxLength(16)
                .HasConversion<StarterOfferConverter>()
                .IsRequired();
            book.Property(b => b.CreatedAt).HasColumnName("created_at").IsRequired();

            book.HasIndex(b => b.TenantId).IsUnique().HasDatabaseName("ux_category_books_tenant");
        });

        modelBuilder.Entity<CategoryFavourite>(favourite =>
        {
            favourite.ToTable(LedgerModule.CategoryFavouritesTable, table =>
            {
                table.HasCheckConstraint("ck_category_favourites_target", "num_nonnulls(category_id, subcategory_id) = 1");
                table.HasCheckConstraint(
                    "ck_category_favourites_person",
                    "person_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            });

            favourite.HasKey(f => f.Id);
            favourite.Property(f => f.Id).HasColumnName("id").ValueGeneratedNever();
            favourite.Property(f => f.TenantId).HasColumnName("tenant_id");
            favourite.Property(f => f.PersonId).HasColumnName("person_id").IsRequired();
            favourite.Property(f => f.CategoryId).HasColumnName("category_id");
            favourite.Property(f => f.SubcategoryId).HasColumnName("subcategory_id");
            favourite.Property(f => f.CreatedAt).HasColumnName("created_at").IsRequired();

            // Composite on the space and never cascading: the delete handlers remove the marks first (#463 D2).
            favourite.HasOne<Category>()
                .WithMany()
                .HasForeignKey(f => new { f.TenantId, f.CategoryId })
                .HasPrincipalKey(c => new { c.TenantId, c.Id })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_category_favourites_category");
            favourite.HasOne<Subcategory>()
                .WithMany()
                .HasForeignKey(f => new { f.TenantId, f.SubcategoryId })
                .HasPrincipalKey(s => new { s.TenantId, s.Id })
                .OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("fk_category_favourites_subcategory");

            // At most one mark per person and entry, whatever the interleaving (NFR-105).
            favourite.HasIndex(f => new { f.TenantId, f.PersonId, f.CategoryId })
                .IsUnique()
                .HasFilter("category_id IS NOT NULL")
                .HasDatabaseName("ux_category_favourites_category");
            favourite.HasIndex(f => new { f.TenantId, f.PersonId, f.SubcategoryId })
                .IsUnique()
                .HasFilter("subcategory_id IS NOT NULL")
                .HasDatabaseName("ux_category_favourites_subcategory");

            favourite.HasIndex(f => new { f.TenantId, f.CategoryId })
                .HasDatabaseName("ix_category_favourites_tenant_category");
            favourite.HasIndex(f => new { f.TenantId, f.SubcategoryId })
                .HasDatabaseName("ix_category_favourites_tenant_subcategory");
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<Instant>().HaveConversion<InstantConverter>();
        configurationBuilder.Properties<LocalDate>().HaveConversion<LocalDateConverter>();
        configurationBuilder.Properties<Currency>().HaveConversion<CurrencyConverter>();
        configurationBuilder.Properties<PersonId>().HaveConversion<PersonIdValueConverter>();
    }
}
