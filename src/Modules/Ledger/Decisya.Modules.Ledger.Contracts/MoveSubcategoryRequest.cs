namespace Decisya.Modules.Ledger.Contracts;

/// <summary>Move a sub-category to another category (issue #460).</summary>
/// <param name="CategoryId">The target category, canonical hyphenated uuid text.</param>
public sealed record MoveSubcategoryRequest(string CategoryId);
