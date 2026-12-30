using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>Issue #463, G2 Q1: the two factories of a mark set exactly one reference and refuse no person or no entry.</summary>
[Trait("Category", "Unit")]
public sealed class CategoryFavouriteDomainTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 29, 9, 0);

    [Fact]
    public void Each_factory_marks_exactly_its_own_level()
    {
        var tenant = TenantId.New();
        var person = PersonId.New();
        var entry = Guid.CreateVersion7();

        var category = CategoryFavourite.ForCategory(tenant, person, entry, Now);
        var subcategory = CategoryFavourite.ForSubcategory(tenant, person, entry, Now);

        category.CategoryId.Should().Be(entry);
        category.SubcategoryId.Should().BeNull();
        subcategory.SubcategoryId.Should().Be(entry);
        subcategory.CategoryId.Should().BeNull();
        category.TenantId.Should().Be(tenant);
        category.PersonId.Should().Be(person);
    }

    [Fact]
    public void A_mark_of_no_person_or_of_no_entry_is_refused()
    {
        var tenant = TenantId.New();
        var person = PersonId.New();
        var entry = Guid.CreateVersion7();

        var acts = new Action[]
        {
            () => CategoryFavourite.ForCategory(tenant, default, entry, Now),
            () => CategoryFavourite.ForSubcategory(tenant, default, entry, Now),
            () => CategoryFavourite.ForCategory(tenant, person, Guid.Empty, Now),
            () => CategoryFavourite.ForSubcategory(tenant, person, Guid.Empty, Now),
        };

        foreach (var act in acts)
        {
            act.Should().Throw<ArgumentException>();
        }
    }
}
