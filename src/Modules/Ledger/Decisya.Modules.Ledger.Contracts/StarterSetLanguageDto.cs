namespace Decisya.Modules.Ledger.Contracts;

/// <summary>One language of the starter set: its categories in the set's order (issue #462).</summary>
/// <param name="Language">One of <see cref="StarterSetLanguages"/>.</param>
/// <param name="Categories">The four categories.</param>
public sealed record StarterSetLanguageDto(string Language, IReadOnlyList<StarterCategoryDto> Categories);
