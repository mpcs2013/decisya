using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// One person's mark of one category or one sub-category as their own favourite (issue #463, G2 Q1). Exactly one of
/// <see cref="CategoryId"/> and <see cref="SubcategoryId"/> is set. A rename or a move leaves the row untouched; a
/// delete of the entry removes it. Never changed once created.
/// </summary>
internal sealed class CategoryFavourite : ITenantScoped
{
    private CategoryFavourite()
    {
        // EF Core materialization constructor.
    }

    private CategoryFavourite(TenantId tenantId, PersonId personId, Guid? categoryId, Guid? subcategoryId, Instant now)
    {
        Id = Guid.CreateVersion7();
        TenantId = tenantId;
        PersonId = personId;
        CategoryId = categoryId;
        SubcategoryId = subcategoryId;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; }

    /// <summary>Whose mark it is. Never on the wire.</summary>
    public PersonId PersonId { get; private set; }

    public Guid? CategoryId { get; private set; }

    public Guid? SubcategoryId { get; private set; }

    public Instant CreatedAt { get; private set; }

    /// <exception cref="ArgumentException">The person is not initialized or the category id is empty.</exception>
    public static CategoryFavourite ForCategory(TenantId tenantId, PersonId personId, Guid categoryId, Instant now)
    {
        Require(personId);
        if (categoryId == Guid.Empty)
        {
            throw new ArgumentException("The category id is empty.", nameof(categoryId));
        }

        return new CategoryFavourite(tenantId, personId, categoryId, null, now);
    }

    /// <exception cref="ArgumentException">The person is not initialized or the sub-category id is empty.</exception>
    public static CategoryFavourite ForSubcategory(TenantId tenantId, PersonId personId, Guid subcategoryId, Instant now)
    {
        Require(personId);
        if (subcategoryId == Guid.Empty)
        {
            throw new ArgumentException("The sub-category id is empty.", nameof(subcategoryId));
        }

        return new CategoryFavourite(tenantId, personId, null, subcategoryId, now);
    }

    private static void Require(PersonId personId)
    {
        if (personId == default)
        {
            throw new ArgumentException("The person is not initialized.", nameof(personId));
        }
    }
}
