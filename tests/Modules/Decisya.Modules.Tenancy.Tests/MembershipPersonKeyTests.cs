using Decisya.Modules.Tenancy.Domain;
using Decisya.Modules.Tenancy.Infrastructure;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Decisya.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NodaTime;

namespace Decisya.Modules.Tenancy.Tests;

/// <summary>
/// Issue #402, G1 Story 1 (scenario 3, "One person in two spaces holds two memberships with the same person id", at the model level,
/// and scenario 5, "The membership key is unique per tenant and person"), on real Postgres: the database refuses a second membership
/// for one person in one tenant (23505 on <c>ux_memberships_tenant_person</c>), accepts the same person in another tenant, and
/// the module's own context reads each space's row under that space only.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MembershipPersonKeyTests(PostgresFixture pg)
{
    private static readonly Instant Now = SystemClock.Instance.GetCurrentInstant();

    [Fact]
    public async Task The_membership_key_is_unique_per_tenant_and_person()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenantA = TenantId.New();
        var tenantB = TenantId.New();
        var person = PersonId.New();
        var db = await pg.CreateDatabaseAsync<TenancyDbContext>(ct);

        await using (var seed = db.CreateContext(tenantA))
        {
            seed.Tenants.Add(new Tenant(tenantA, Now));
            seed.Memberships.Add(new Membership(tenantA, person, TenantRole.Owner, Now));
            await seed.SaveChangesAsync(ct);
        }

        await using (var duplicate = db.CreateContext(tenantA))
        {
            duplicate.Memberships.Add(new Membership(tenantA, person, TenantRole.Member, Now));

            var failure = await FluentActAsync(() => duplicate.SaveChangesAsync(ct));

            var postgres = failure.InnerException.Should().BeOfType<PostgresException>().Which;
            postgres.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
            postgres.ConstraintName.Should().Be("ux_memberships_tenant_person");
        }

        await using (var other = db.CreateContext(tenantB))
        {
            other.Tenants.Add(new Tenant(tenantB, Now));
            other.Memberships.Add(new Membership(tenantB, person, TenantRole.Member, Now));

            var act = () => other.SaveChangesAsync(ct);

            await act.Should().NotThrowAsync("the same person in another tenant is accepted");
        }
    }

    [Fact]
    public async Task One_person_in_two_spaces_holds_two_memberships_with_the_same_person_id()
    {
        var ct = TestContext.Current.CancellationToken;
        var spaceA = TenantId.New();
        var spaceB = TenantId.New();
        var person = PersonId.New();
        var db = await pg.CreateDatabaseAsync<TenancyDbContext>(ct);

        foreach (var (tenant, role) in new[] { (spaceA, TenantRole.Owner), (spaceB, TenantRole.Member) })
        {
            await using var seed = db.CreateContext(tenant);
            seed.Tenants.Add(new Tenant(tenant, Now));
            seed.Memberships.Add(new Membership(tenant, person, role, Now));
            await seed.SaveChangesAsync(ct);
        }

        await using var readA = db.CreateContext(spaceA);
        await using var readB = db.CreateContext(spaceB);
        var rowA = await readA.Memberships.SingleAsync(ct);
        var rowB = await readB.Memberships.SingleAsync(ct);

        rowA.PersonId.Should().Be(person);
        rowB.PersonId.Should().Be(person);
        rowA.TenantId.Should().Be(spaceA);
        rowB.TenantId.Should().Be(spaceB);
        rowA.TenantId.Should().NotBe(rowB.TenantId);
        rowA.Role.Should().Be(TenantRole.Owner);
        rowB.Role.Should().Be(TenantRole.Member);
    }

    private static async Task<DbUpdateException> FluentActAsync(Func<Task> action)
    {
        var act = () => action();
        return (await act.Should().ThrowAsync<DbUpdateException>()).Which;
    }
}
