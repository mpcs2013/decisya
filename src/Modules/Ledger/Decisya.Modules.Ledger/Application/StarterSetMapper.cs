using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Application;

/// <summary>Maps the constant starter set to the wire (issue #462), once, as read-only collections.</summary>
internal static class StarterSetMapper
{
    public static IReadOnlyList<StarterSetLanguageDto> Dto { get; } = Array.AsReadOnly(
        StarterSet.Languages
            .Select(language => new StarterSetLanguageDto(
                StarterSet.CodeOf(language),
                Array.AsReadOnly(
                    StarterSet.For(language)
                        .Select(category => new StarterCategoryDto(category.Name, category.Subcategories))
                        .ToArray())))
            .ToArray());
}
