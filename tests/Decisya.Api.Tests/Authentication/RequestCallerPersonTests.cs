using Decisya.Api.Authentication;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401, G1 Story 6 scenarios 1 and 2 and G2 rules R-P08 to R-P10 (caller side): <c>RequestCaller.Set</c> sets the user id and
/// the person together, once; <c>PersonId</c> throws where none is resolved (before <c>Set</c>, for a tenant-less non-admin, for a
/// message scope); and <c>Set</c> refuses an uninitialized person and a person for a tenant-less non-admin.
/// </summary>
[Trait("Category", "Unit")]
public class RequestCallerPersonTests
{
    [Fact]
    public void Set_sets_the_user_id_and_the_person_together_for_a_tenant_caller()
    {
        var caller = new RequestCaller();
        var person = PersonId.New();

        caller.Set(TenantResolution.For(TenantId.New()), "synthetic-sub", person, isPlatformAdmin: false);

        caller.UserId.Should().Be("synthetic-sub");
        caller.PersonId.Should().Be(person);
    }

    [Fact]
    public void A_platform_admin_carries_its_person_with_no_tenant()
    {
        var caller = new RequestCaller();
        var person = PersonId.New();

        caller.Set(TenantResolution.NoTenant, "synthetic-admin", person, isPlatformAdmin: true);

        caller.PersonId.Should().Be(person);
        caller.Resolution.Kind.Should().Be(TenantResolutionKind.None, "the platform scope is never the ambient tenant");
    }

    [Fact]
    public void PersonId_throws_before_Set_and_where_no_person_was_resolved()
    {
        var beforeSet = new RequestCaller();
        var noPerson = new RequestCaller();
        noPerson.Set(TenantResolution.NoTenant, "synthetic-sub", person: null, isPlatformAdmin: false);
        var messageScope = new RequestCaller();
        messageScope.Set(TenantResolution.For(TenantId.New()), "synthetic-sub", person: null, isPlatformAdmin: false);

        foreach (var caller in new[] { beforeSet, noPerson, messageScope })
        {
            var act = () => caller.PersonId;

            act.Should().Throw<InvalidOperationException>();
        }
    }

    [Fact]
    public void Set_refuses_an_uninitialized_person_and_a_person_for_a_tenant_less_non_admin()
    {
        var uninitialized = () => new RequestCaller().Set(TenantResolution.For(TenantId.New()), "synthetic-sub", default(PersonId), isPlatformAdmin: false);
        var tenantLess = () => new RequestCaller().Set(TenantResolution.NoTenant, "synthetic-sub", PersonId.New(), isPlatformAdmin: false);

        uninitialized.Should().Throw<ArgumentException>();
        tenantLess.Should().Throw<ArgumentException>();
    }
}
