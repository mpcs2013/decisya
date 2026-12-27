using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Decisya.ArchitectureTests;

/// <summary>
/// Issue #393, G3 M393-03 (d): no cascading foreign key onto <c>Account</c>. The live check reads the real
/// <c>LedgerDbContext</c> model (no connection is ever opened); the red and green fixtures prove the rule's own detection
/// with small contexts whose entity is also called <c>Account</c>.
/// </summary>
[Trait("Category", "Architecture")]
public class AccountCascadeRuleTests
{
    // A connection string that is never dialled: reading the model opens no connection.
    private const string ModelOnlyConnectionString =
        "Host=model-only.invalid;Database=architecture-tests;Username=architecture-tests;Password=architecture-tests";

    [Fact]
    public void No_foreign_key_in_the_Ledger_model_references_Account_with_anything_but_Restrict_or_NoAction()
    {
        var options = new DbContextOptionsBuilder<LedgerDbContext>().UseNpgsql(ModelOnlyConnectionString).Options;
        using var db = new LedgerDbContext(options, new FixedNoTenant());

        db.Model.GetEntityTypes().Select(e => e.ClrType.Name).Should().Contain("Account", "the rule must be looking at the right entity");
        AccountCascadeRule.Violations(db.Model, "Account").Should().BeEmpty();
    }

    [Fact]
    public void The_Ledger_transaction_table_points_at_its_four_principals_with_no_cascading_key()
    {
        var options = new DbContextOptionsBuilder<LedgerDbContext>().UseNpgsql(ModelOnlyConnectionString).Options;
        using var db = new LedgerDbContext(options, new FixedNoTenant());

        db.Model.GetEntityTypes().Select(e => e.ClrType.Name).Should().Contain(["Account", "Payee", "LedgerTransaction"]);

        // The rule is not vacuous: the transaction entity declares exactly one key onto each principal.
        var transaction = db.Model.GetEntityTypes().Single(e => e.ClrType.Name == "LedgerTransaction");
        transaction.GetForeignKeys().Select(k => k.PrincipalEntityType.ClrType.Name)
            .Should().BeEquivalentTo("Account", "Payee", "Category", "Subcategory");

        AccountCascadeRule.LedgerPrincipals.Should().Equal("Account", "Payee", "Category", "Subcategory");
        AccountCascadeRule.Violations(db.Model, AccountCascadeRule.LedgerPrincipals).Should().BeEmpty();
    }

    [Fact]
    public void A_red_fixture_with_a_cascading_key_onto_Payee_fails_the_rule_for_the_ledger_principals()
    {
        using var db = new PayeeCascadeFixture(Options<PayeeCascadeFixture>());

        AccountCascadeRule.Violations(db.Model, AccountCascadeRule.LedgerPrincipals)
            .Should().ContainSingle().Which.Should().Contain("PayeePosting references Payee with Cascade");
    }

    [Fact]
    public void A_red_fixture_with_a_set_null_key_onto_Payee_fails_the_rule_for_the_ledger_principals()
    {
        using var db = new PayeeSetNullFixture(Options<PayeeSetNullFixture>());

        AccountCascadeRule.Violations(db.Model, AccountCascadeRule.LedgerPrincipals)
            .Should().ContainSingle().Which.Should().Contain("SetNull");
    }

    [Fact]
    public void A_green_fixture_with_a_restricting_key_onto_Payee_passes_the_rule_for_the_ledger_principals()
    {
        using var db = new PayeeRestrictFixture(Options<PayeeRestrictFixture>());

        db.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()).Should().ContainSingle("the fixture has the one key the rule looks at");
        AccountCascadeRule.Violations(db.Model, AccountCascadeRule.LedgerPrincipals).Should().BeEmpty();
    }

    [Fact]
    public void A_red_fixture_with_a_cascading_key_onto_Account_fails_the_rule()
    {
        using var db = new CascadeFixture(Options<CascadeFixture>());

        AccountCascadeRule.Violations(db.Model, "Account").Should().ContainSingle().Which.Should().Contain("Cascade");
    }

    [Fact]
    public void A_red_fixture_with_a_set_null_key_onto_Account_fails_the_rule()
    {
        using var db = new SetNullFixture(Options<SetNullFixture>());

        AccountCascadeRule.Violations(db.Model, "Account").Should().ContainSingle().Which.Should().Contain("SetNull");
    }

    [Fact]
    public void A_green_fixture_with_a_restricting_key_onto_Account_passes_the_rule()
    {
        using var db = new RestrictFixture(Options<RestrictFixture>());

        db.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()).Should().ContainSingle("the fixture has the one key the rule looks at");
        AccountCascadeRule.Violations(db.Model, "Account").Should().BeEmpty();
    }

    [Fact]
    public void A_green_fixture_with_a_no_action_key_onto_Account_passes_the_rule()
    {
        using var db = new NoActionFixture(Options<NoActionFixture>());

        AccountCascadeRule.Violations(db.Model, "Account").Should().BeEmpty();
    }

    [Fact]
    public void A_cascading_key_onto_another_entity_is_not_this_rules_business()
    {
        using var db = new CascadeFixture(Options<CascadeFixture>());

        AccountCascadeRule.Violations(db.Model, "Ledger").Should().BeEmpty();
    }

    private static DbContextOptions<T> Options<T>() where T : DbContext =>
        new DbContextOptionsBuilder<T>().UseNpgsql(ModelOnlyConnectionString).Options;

    private sealed class FixedNoTenant : ICurrentTenant
    {
        public TenantResolution Resolution => TenantResolution.NoTenant;
    }

    private sealed class Account
    {
        public Guid Id { get; set; }
    }

    private sealed class Posting
    {
        public Guid Id { get; set; }

        public Guid AccountId { get; set; }
    }

    private sealed class Payee
    {
        public Guid Id { get; set; }
    }

    private sealed class PayeePosting
    {
        public Guid Id { get; set; }

        public Guid PayeeId { get; set; }
    }

    private sealed class OptionalPayeePosting
    {
        public Guid Id { get; set; }

        public Guid? PayeeId { get; set; }
    }

    private sealed class PayeeCascadeFixture(DbContextOptions<PayeeCascadeFixture> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<PayeePosting>().HasOne<Payee>().WithMany().HasForeignKey(p => p.PayeeId).OnDelete(DeleteBehavior.Cascade);
    }

    private sealed class PayeeSetNullFixture(DbContextOptions<PayeeSetNullFixture> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<OptionalPayeePosting>().HasOne<Payee>().WithMany().HasForeignKey(p => p.PayeeId).OnDelete(DeleteBehavior.SetNull);
    }

    private sealed class PayeeRestrictFixture(DbContextOptions<PayeeRestrictFixture> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<PayeePosting>().HasOne<Payee>().WithMany().HasForeignKey(p => p.PayeeId).OnDelete(DeleteBehavior.Restrict);
    }

    private sealed class OptionalPosting
    {
        public Guid Id { get; set; }

        public Guid? AccountId { get; set; }
    }

    private sealed class CascadeFixture(DbContextOptions<CascadeFixture> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Posting>().HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.Cascade);
    }

    private sealed class SetNullFixture(DbContextOptions<SetNullFixture> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<OptionalPosting>().HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.SetNull);
    }

    private sealed class RestrictFixture(DbContextOptions<RestrictFixture> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Posting>().HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.Restrict);
    }

    private sealed class NoActionFixture(DbContextOptions<NoActionFixture> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Posting>().HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.NoAction);
    }
}
