using Decisya.Infrastructure.Persistence;
using Decisya.Infrastructure.Persistence.Conversions;
using Decisya.Modules.IdentityOps.Domain;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.IdentityOps.Infrastructure;

/// <summary>
/// The IdentityOps module's <see cref="TenantDbContext"/> (issue #401, module-scaffold step 6). Schema
/// <c>identity_ops</c>, one table: <c>identity_links</c>. Public only because the migrator builds it; the
/// <c>DbSet</c> and the entity are internal. It is <b>not registered in DI</b>: only
/// <c>PersonResolver</c> constructs it, over a scope the caller passed in, so no IdentityOps code can open
/// it under the ambient tenant.
/// </summary>
public sealed class IdentityOpsDbContext(DbContextOptions<IdentityOpsDbContext> options, ICurrentTenant currentTenant)
    : TenantDbContext(options, currentTenant)
{
    /// <summary>The module's schema name (also <c>IdentityOpsModule.Schema</c>).</summary>
    internal const string Schema = IdentityOpsModule.Schema;

    internal DbSet<IdentityLink> Links => Set<IdentityLink>();

    protected override void OnTenantModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<IdentityLink>(link =>
        {
            link.ToTable(IdentityOpsModule.LinksTable, table =>
            {
                table.HasCheckConstraint("ck_identity_links_identity_id", "char_length(identity_id) BETWEEN 1 AND 255");
            });

            link.HasKey(l => l.PersonId).HasName("pk_identity_links");
            link.Property(l => l.PersonId).HasColumnName("person_id").ValueGeneratedNever();
            link.Property(l => l.TenantId).HasColumnName("tenant_id");
            link.Property(l => l.IdentityId).HasColumnName("identity_id").HasColumnType("text").IsRequired();
            link.Property(l => l.CreatedAt).HasColumnName("created_at").IsRequired();
            link.Property(l => l.LinkedAt).HasColumnName("linked_at").IsRequired();

            link.HasIndex(l => l.IdentityId).IsUnique().HasDatabaseName("ux_identity_links_identity");
            link.HasIndex(l => new { l.TenantId, l.PersonId }).HasDatabaseName("ix_identity_links_tenant_person");
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<Instant>().HaveConversion<InstantConverter>();
        configurationBuilder.Properties<PersonId>().HaveConversion<PersonIdValueConverter>();
    }
}
