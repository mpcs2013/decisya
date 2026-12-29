using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Application;

/// <summary>The validated input of a category create.</summary>
internal sealed record CreateCategory(CategoryName Name);

/// <summary>The validated input of a category rename.</summary>
internal sealed record RenameCategory(Guid CategoryId, CategoryName Name);

/// <summary>The input of a category delete (the endpoint has already checked the confirmation).</summary>
internal sealed record DeleteCategory(Guid CategoryId);

/// <summary>The validated input of a sub-category create.</summary>
internal sealed record CreateSubcategory(Guid CategoryId, CategoryName Name);

/// <summary>The validated input of a sub-category rename.</summary>
internal sealed record RenameSubcategory(Guid SubcategoryId, CategoryName Name);

/// <summary>The validated input of a sub-category move.</summary>
internal sealed record MoveSubcategory(Guid SubcategoryId, Guid CategoryId);

/// <summary>The input of a sub-category delete (the endpoint has already checked the confirmation).</summary>
internal sealed record DeleteSubcategory(Guid SubcategoryId);

/// <summary>The validated input of a starter set accept (issue #462).</summary>
internal sealed record AcceptStarterSet(StarterSetLanguage Language);

/// <summary>
/// The input of a favourite mark or unmark (issue #463). It carries no person: the handler takes the caller's.
/// </summary>
internal sealed record SetFavourite(FavouriteLevel Level, Guid EntryId, bool Marked);

/// <summary>How a category-side write ended. The endpoint maps each value to one HTTP status.</summary>
internal enum CategoryOutcome
{
    Succeeded = 1,
    Forbidden = 2,
    NotFound = 3,
    NameInUse = 4,
    CategoryLimitReached = 5,
    SubcategoryLimitReached = 6,
    Unchanged = 7,
    StarterSetUnavailable = 8,
}

/// <summary>
/// A category-side write's outcome and answer. <paramref name="EntryId"/> travels on its own for the log line
/// (NFR-104: the log path never touches the object that holds a name).
/// </summary>
internal readonly record struct CategoryCommandResult(
    CategoryOutcome Outcome,
    CategoryDto? Category = null,
    SubcategoryDto? Subcategory = null,
    Guid? EntryId = null);
