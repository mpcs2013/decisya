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
/// <c>ledger</c>: tables <c>accounts</c>, <c>account_books</c>, <c>payees</c> and <c>transactions</c>. Public only because the migrator builds it;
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

            transaction.HasIndex(t => new { t.TenantId, t.AccountId, t.OccurredOn, t.CreatedAt, t.Id })
                .IncludeProperties(t => new { t.AmountMinor, t.DeletedAt })
                .HasDatabaseName("ix_transactions_tenant_account_order");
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
