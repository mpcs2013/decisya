using System.Reflection;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.SharedKernel.Tests.Tenancy;

/// <summary>
/// Issue #21, G2 D5 and issue #25, G2 D2, moved to the final shape by #402 (G2 rule R-P03): <c>ICurrentCaller</c> declares exactly
/// <c>PersonId PersonId</c> (abstract getter, no setter) and <c>bool IsPlatformAdmin</c> (a default member returning false), and no
/// member returns <c>string</c>; there is no identity-id member left.
/// </summary>
[Trait("Category", "Unit")]
public class ICurrentCallerShapeTests
{
    [Fact]
    public void ICurrentCaller_declares_exactly_two_members_read_only_IsPlatformAdmin_and_PersonId()
    {
        var type = typeof(ICurrentCaller);

        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
        properties.Select(p => p.Name).Should().Equal(nameof(ICurrentCaller.IsPlatformAdmin), nameof(ICurrentCaller.PersonId));

        var isPlatformAdmin = properties[0];
        isPlatformAdmin.PropertyType.Should().Be<bool>();
        isPlatformAdmin.SetMethod.Should().BeNull("ICurrentCaller.IsPlatformAdmin must have no public setter");

        var personIdProperty = properties[1];
        personIdProperty.PropertyType.Should().Be<PersonId>();
        personIdProperty.SetMethod.Should().BeNull("ICurrentCaller.PersonId must have no public setter (#401, ADR-0028)");

        var accessors = properties.SelectMany(p => p.GetAccessors(nonPublic: true)).ToList();
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        methods.Should().OnlyContain(m => accessors.Contains(m));
        methods.Should().NotContain(m => m.ReturnType == typeof(string), "no member exposes the identity-service id (ADR-0028 decision 4)");
    }

    [Fact]
    public void ICurrentCaller_has_no_UserId_member()
    {
        typeof(ICurrentCaller).GetProperty("UserId").Should().BeNull();
    }

    [Fact]
    public void A_double_that_supplies_only_PersonId_is_not_a_platform_admin()
    {
        ICurrentCaller caller = new PersonOnlyCaller();

        caller.IsPlatformAdmin.Should().BeFalse(
            "IsPlatformAdmin is a default interface member returning false, so a double with no role information is never an admin");
    }

    [Fact]
    public void IsPlatformAdmin_is_a_default_interface_member_not_an_abstract_one()
    {
        var getter = typeof(ICurrentCaller).GetProperty(nameof(ICurrentCaller.IsPlatformAdmin))!.GetMethod!;

        getter.IsAbstract.Should().BeFalse();
    }

    [Fact]
    public void PersonId_is_an_abstract_member_so_every_implementation_must_supply_it()
    {
        var getter = typeof(ICurrentCaller).GetProperty(nameof(ICurrentCaller.PersonId))!.GetMethod!;

        getter.IsAbstract.Should().BeTrue("the interim default member of #401 is gone: a caller either has a person or throws by its own rule");
    }

    private sealed class PersonOnlyCaller : ICurrentCaller
    {
        public PersonId PersonId => PersonId.From(Guid.NewGuid());
    }
}
