using Decisya.Api.Authentication;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.Api.Tests.Authentication;

/// <summary>
/// Issue #401 G1 Story 6 scenarios 1 and 2, amended by #402 (G2 N-6, Story 8): <c>RequestCaller.Set</c> sets the person once;
/// <c>PersonId</c> throws where none is resolved (before <c>Set</c>, for a tenant-less non-admin); and <c>Set</c> refuses an invalid
/// resolution, an uninitialized person, a missing person for a tenant caller or an admin, and a person for a tenant-less non-admin.
/// A message scope carries a person: a tenant caller without one is refused at <c>Set</c>, not later in a module.
/// </summary>
[Trait("Category", "Unit")]
public class RequestCallerPersonTests
{
    [Fact]
    public void Set_sets_the_person_for_a_tenant_caller()
    {
        var caller = new RequestCaller();
        var person = PersonId.New();

        caller.Set(TenantResolution.For(TenantId.New()), person, isPlatformAdmin: false);

        caller.PersonId.Should().Be(person);
        caller.ResolvedPerson.Should().Be(person);
    }

    [Fact]
    public void A_platform_admin_carries_its_person_with_no_tenant()
    {
        var caller = new RequestCaller();
        var person = PersonId.New();

        caller.Set(TenantResolution.NoTenant, person, isPlatformAdmin: true);

        caller.PersonId.Should().Be(person);
        caller.Resolution.Kind.Should().Be(TenantResolutionKind.None, "the platform scope is never the ambient tenant");
    }

    [Fact]
    public void PersonId_throws_before_Set_and_for_a_tenant_less_non_admin()
    {
        var beforeSet = new RequestCaller();
        var noPerson = new RequestCaller();
        noPerson.Set(TenantResolution.NoTenant, person: null, isPlatformAdmin: false);

        foreach (var caller in new[] { beforeSet, noPerson })
        {
            var act = () => caller.PersonId;

            act.Should().Throw<InvalidOperationException>();
            caller.ResolvedPerson.Should().BeNull("ResolvedPerson never throws");
        }
    }

    [Fact]
    public void Set_refuses_a_tenant_caller_with_no_person_so_a_message_scope_always_has_one()
    {
        var messageScope = () => new RequestCaller().Set(TenantResolution.For(TenantId.New()), person: null, isPlatformAdmin: false);

        messageScope.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void The_envelope_path_person_equals_the_person_set_for_the_scope()
    {
        var caller = new RequestCaller();
        var person = PersonId.New();

        caller.Set(TenantResolution.For(TenantId.New()), person, isPlatformAdmin: false, hasMfaLevel: false);

        caller.PersonId.Should().Be(person);
        caller.IsPlatformAdmin.Should().BeFalse();
    }

    [Fact]
    public void Set_refuses_a_platform_admin_with_no_person()
    {
        var act = () => new RequestCaller().Set(TenantResolution.NoTenant, person: null, isPlatformAdmin: true);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Set_refuses_an_invalid_resolution()
    {
        var act = () => new RequestCaller().Set(default, PersonId.New(), isPlatformAdmin: false);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Set_refuses_an_uninitialized_person_and_a_person_for_a_tenant_less_non_admin()
    {
        var uninitialized = () => new RequestCaller().Set(TenantResolution.For(TenantId.New()), default(PersonId), isPlatformAdmin: false);
        var tenantLess = () => new RequestCaller().Set(TenantResolution.NoTenant, PersonId.New(), isPlatformAdmin: false);

        uninitialized.Should().Throw<ArgumentException>();
        tenantLess.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_second_Set_throws_even_with_identical_values()
    {
        var caller = new RequestCaller();
        var tenant = TenantResolution.For(TenantId.New());
        var person = PersonId.New();
        caller.Set(tenant, person, isPlatformAdmin: false);

        var again = () => caller.Set(tenant, person, isPlatformAdmin: false);

        again.Should().Throw<InvalidOperationException>();
        caller.PersonId.Should().Be(person);
    }
}
