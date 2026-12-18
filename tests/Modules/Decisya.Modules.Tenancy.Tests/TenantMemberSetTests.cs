using Decisya.Modules.Tenancy.Application;
using Decisya.Modules.Tenancy.Contracts;
using Decisya.Modules.Tenancy.Domain;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Tenancy.Tests;

/// <summary>
/// Issue #402, G1 Story 2 and Story 9 (membership half), G2 rule R-P17 and the "(Story 2)" rows: <c>ITenantMemberSet</c> returns the
/// ambient tenant's persons and only them, and returns an empty set with no query outside a <c>Tenant</c> resolution. Real Postgres
/// for the isolation cases; a placeholder host (any connection attempt would throw) for the no-query case.
/// </summary>
public sealed class TenantMemberSetTests(PostgresFixture pg)
{
    private static readonly Instant Now = SystemClock.Instance.GetCurrentInstant();

    [Trait("Category", "Integration")]
    [Fact]
    public async Task Under_tenant_A_the_set_is_exactly_A_s_persons_and_never_tenant_B_s_and_vice_versa()
    {
        var ct = TestContext.Current.CancellationToken;
        var a = TenantId.New();
        var b = TenantId.New();
        PersonId[] inA = [PersonId.New(), PersonId.New()];
        PersonId[] inB = [PersonId.New(), PersonId.New(), PersonId.New()];
        var alice = inA[0];
        var db = await pg.CreateDatabaseAsync<TenancyDbContext>(ct);
        await Seed(db, a, inA, ct);
        await Seed(db, b, inB, ct);

        await using var contextA = db.CreateContext(a);
        await using var contextB = db.CreateContext(b);
        var setA = await new TenantMemberSet(contextA, new TestCurrentTenant { Resolution = TenantResolution.For(a) }).GetCurrentAsync(ct);
        var setB = await new TenantMemberSet(contextB, new TestCurrentTenant { Resolution = TenantResolution.For(b) }).GetCurrentAsync(ct);

        setA.SetEquals(inA).Should().BeTrue("tenant A's set is exactly A's persons");
        setB.SetEquals(inB).Should().BeTrue("tenant B's set is exactly B's persons");
        setB.Contains(alice).Should().BeFalse("tenant B's set never holds tenant A's person");
    }

    [Trait("Category", "Integration")]
    [Fact]
    public async Task A_tenant_with_no_members_gives_an_empty_set()
    {
        var ct = TestContext.Current.CancellationToken;
        var t = TenantId.New();
        var db = await pg.CreateDatabaseAsync<TenancyDbContext>(ct);
        await using var context = db.CreateContext(t);

        (await new TenantMemberSet(context, new TestCurrentTenant { Resolution = TenantResolution.For(t) }).GetCurrentAsync(ct)).Should().BeEmpty();
    }

    [Trait("Category", "Unit")]
    [Theory]
    [InlineData("none")]
    [InlineData("invalid")]
    public async Task Outside_a_Tenant_resolution_the_set_is_empty_and_no_query_runs(string kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new DbContextOptionsBuilder<TenancyDbContext>();
        TenancyDbContextOptions.Configure(options, "Host=db.invalid;Database=decisya;Username=placeholder;Password=placeholder;Timeout=1;Command Timeout=1");
        var tenant = new TestCurrentTenant { Resolution = kind == "none" ? TenantResolution.NoTenant : TenantResolution.Invalid };
        await using var context = new TenancyDbContext(options.Options, tenant);

        var set = await new TenantMemberSet(context, tenant).GetCurrentAsync(ct);

        set.Should().BeEmpty("no query ran: a connection to the placeholder host would have thrown");
    }

    [Trait("Category", "Unit")]
    [Fact]
    public void The_contract_exports_one_method_and_the_implementation_is_internal_and_unattributed()
    {
        typeof(ITenantMemberSet).GetMethods().Select(m => m.Name).Should().Equal(nameof(ITenantMemberSet.GetCurrentAsync));
        typeof(TenantMemberSet).IsPublic.Should().BeFalse();
        typeof(TenantMemberSet).GetCustomAttributes(inherit: false).Select(a => a.GetType().Name).Should().NotContain("AllowCrossTenantAttribute");
    }

    private static async Task Seed(PostgresTestDatabase<TenancyDbContext> db, TenantId tenant, PersonId[] people, CancellationToken ct)
    {
        await using var seed = db.CreateContext(tenant);
        seed.Tenants.Add(new Tenant(tenant, Now));
        foreach (var person in people)
        {
            seed.Memberships.Add(new Membership(tenant, person, TenantRole.Member, Now));
        }

        await seed.SaveChangesAsync(ct);
    }
}
