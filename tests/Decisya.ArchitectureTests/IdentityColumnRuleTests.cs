using System.Text.RegularExpressions;
using Decisya.Modules.Audit.Infrastructure;
using Decisya.Modules.Entitlements.Infrastructure;
using Decisya.Modules.IdentityOps.Contracts;
using Decisya.Modules.IdentityOps.Infrastructure;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #402, G2 rules R-P05 and R-P06 (ADR-0028 decision 4; G1 Stories 1 and 3): no module table stores the identity-service
/// id. R-P05 reads the EF model of every module <c>DbContext</c> (placeholder options, no connection): no mapped property is named
/// exactly <c>UserId</c>, <c>ActorUserId</c>, <c>Sub</c>, <c>Subject</c>, <c>IdentityId</c>, <c>Email</c>, <c>UserName</c>,
/// <c>Username</c> or <c>DisplayName</c>, or is of type <c>IdentitySubject</c>, except <c>IdentityLink.IdentityId</c>. Exact names
/// only: <c>SubjectId</c> (audit, an opaque object id) is allowed. R-P06 reads the column names of every model snapshot with the
/// same list (snake case) and the same exception. Historical migrations and designer files are not scanned. Red fixtures for both.
/// </summary>
[Trait("Category", "Architecture")]
public partial class IdentityColumnRuleTests
{
    private const string Placeholder = "Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder";

    private static readonly string[] ForbiddenNames =
        ["UserId", "ActorUserId", "Sub", "Subject", "IdentityId", "Email", "UserName", "Username", "DisplayName"];

    private static readonly string[] ForbiddenColumns =
        ["user_id", "actor_user_id", "sub", "subject", "identity_id", "email", "user_name", "username", "display_name"];

    private sealed class NoTenant : ICurrentTenant
    {
        public TenantResolution Resolution => TenantResolution.NoTenant;
    }

    private static TContext Create<TContext>(Action<DbContextOptionsBuilder<TContext>, string> configure, Func<DbContextOptions<TContext>, ICurrentTenant, TContext> make)
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>();
        configure(options, Placeholder);
        return make(options.Options, new NoTenant());
    }

    /// <summary>One (entity, property, CLR type) triple per mapped property of every module model.</summary>
    private static List<(string Entity, string Name, Type ClrType)> MappedProperties()
    {
        var contexts = new List<DbContext>
        {
            Create<TenancyDbContext>(TenancyDbContextOptions.Configure, (o, t) => new TenancyDbContext(o, t)),
            Create<EntitlementsDbContext>(EntitlementsDbContextOptions.Configure, (o, t) => new EntitlementsDbContext(o, t)),
            Create<LedgerDbContext>(LedgerDbContextOptions.Configure, (o, t) => new LedgerDbContext(o, t)),
            Create<AuditDbContext>(AuditDbContextOptions.Configure, (o, t) => new AuditDbContext(o, t)),
            Create<IdentityOpsDbContext>(IdentityOpsDbContextOptions.Configure, (o, t) => new IdentityOpsDbContext(o, t)),
        };
        try
        {
            return
            [
                .. contexts.SelectMany(c => c.Model.GetEntityTypes())
                    .SelectMany(e => e.GetProperties().Select(p => (e.ClrType.Name, p.Name, p.ClrType))),
            ];
        }
        finally
        {
            foreach (var context in contexts)
            {
                context.Dispose();
            }
        }
    }

    private static List<string> PropertyProblems(IEnumerable<(string Entity, string Name, Type ClrType)> properties) =>
    [
        .. properties
            .Where(p => !(p.Entity == "IdentityLink" && p.Name == "IdentityId"))
            .Where(p => ForbiddenNames.Contains(p.Name, StringComparer.Ordinal) || p.ClrType == typeof(IdentitySubject))
            .Select(p => $"{p.Entity}.{p.Name} ({p.ClrType.Name}) stores an identity-service id or personal contact value"),
    ];

    [Fact]
    public void No_module_model_maps_an_identity_id_column_except_IdentityLink_IdentityId()
    {
        var properties = MappedProperties();

        properties.Should().NotBeEmpty();
        properties.Should().Contain(p => p.Entity == "IdentityLink" && p.Name == "IdentityId", "the one allowed exception exists, so the rule is not vacuous");
        properties.Should().Contain(p => p.Name == "ActorPersonId").And.Contain(p => p.Name == "PersonId");
        properties.Should().Contain(p => p.Name == "SubjectId", "the audit object id is allowed: exact names only");
        PropertyProblems(properties).Should().BeEmpty(string.Join("; ", PropertyProblems(properties)));
    }

    [Fact]
    public void Red_a_model_with_a_UserId_property_is_reported_from_a_real_context()
    {
        var options = new DbContextOptionsBuilder<UserIdFixtureContext>().UseNpgsql(Placeholder).Options;
        using var context = new UserIdFixtureContext(options);

        var properties = context.Model.GetEntityTypes().SelectMany(e => e.GetProperties().Select(p => (e.ClrType.Name, p.Name, p.ClrType)));

        PropertyProblems(properties).Should().ContainSingle().Which.Should().Contain("UserIdRow.UserId");
    }

    [Fact]
    public void Red_a_property_of_type_IdentitySubject_and_a_SubjectId_that_is_allowed()
    {
        PropertyProblems([("Row", "Who", typeof(IdentitySubject))]).Should().ContainSingle().Which.Should().Contain("Row.Who");
        PropertyProblems([("Row", "SubjectId", typeof(Guid))]).Should().BeEmpty();
        PropertyProblems([("IdentityLink", "IdentityId", typeof(string))]).Should().BeEmpty();
        PropertyProblems([("Other", "IdentityId", typeof(string))]).Should().ContainSingle();
    }

    [GeneratedRegex("""HasColumnName\("([^"]+)"\)""", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ColumnName();

    private static List<string> SnapshotProblems(string fileName, string text) =>
    [
        .. ColumnName().Matches(text).Select(m => m.Groups[1].Value)
            .Where(column => ForbiddenColumns.Contains(column, StringComparer.Ordinal))
            .Where(column => !(column == "identity_id" && fileName.StartsWith("IdentityOps", StringComparison.Ordinal)))
            .Select(column => $"{fileName} names the column {column}"),
    ];

    [Fact]
    public void No_model_snapshot_names_an_identity_id_column_except_identity_ops_identity_links_identity_id()
    {
        var snapshots = Directory.EnumerateFiles(RepoPaths.Find(Path.Combine("src", "Modules")), "*ModelSnapshot.cs", SearchOption.AllDirectories)
            .Where(f => f.Contains(Path.DirectorySeparatorChar + "Migrations" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToList();

        snapshots.Should().HaveCount(5);
        var problems = snapshots.SelectMany(f => SnapshotProblems(Path.GetFileName(f), File.ReadAllText(f))).ToList();
        problems.Should().BeEmpty(string.Join("; ", problems));
        snapshots.Select(f => File.ReadAllText(f)).Should().Contain(t => t.Contains("\"actor_person_id\"", StringComparison.Ordinal))
            .And.Contain(t => t.Contains("\"person_id\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Red_a_snapshot_text_with_a_user_id_column_is_reported_and_identity_id_is_allowed_only_in_the_IdentityOps_snapshot()
    {
        const string text = """b.Property<string>("UserId").HasColumnName("user_id"); b.Property<string>("X").HasColumnName("identity_id");""";

        SnapshotProblems("TenancyDbContextModelSnapshot.cs", text).Should().HaveCount(2);
        SnapshotProblems("IdentityOpsDbContextModelSnapshot.cs", text).Should().ContainSingle().Which.Should().Contain("user_id");
        SnapshotProblems("AuditDbContextModelSnapshot.cs", """.HasColumnName("subject_id")""").Should().BeEmpty();
    }

    private sealed class UserIdRow
    {
        public Guid Id { get; set; }

        public string UserId { get; set; } = string.Empty;
    }

    private sealed class UserIdFixtureContext(DbContextOptions<UserIdFixtureContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<UserIdRow>().HasKey(r => r.Id);
    }
}
