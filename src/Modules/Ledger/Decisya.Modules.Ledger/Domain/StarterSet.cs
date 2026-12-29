using System.Collections.ObjectModel;
using Decisya.Modules.Ledger.Contracts;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>One category of a starter set with its sub-category names, in the set's order.</summary>
internal sealed record StarterCategory(string Name, IReadOnlyList<string> Subcategories);

/// <summary>
/// The starter set (issue #462, G1 "The set"): 4 categories with 3 sub-categories each, in four languages. This is the
/// one place in the source that holds the names, so a reviewer's wording change is one edit here. Each name is stored
/// exactly as written: precomposed letters (NFC) and U+0020 as the only space. The German, French and Portuguese names
/// were reviewed on 2026-12-29; a wording change is a change to this table and to the tests that pin
/// it.
/// </summary>
internal static class StarterSet
{
    internal const int CategoryCount = 4;

    internal const int SubcategoryCount = 3;

    private static readonly ReadOnlyCollection<StarterCategory> English = Build(
        Of("Home", "Rent or mortgage", "Furnishings", "Maintenance"),
        Of("Bills & Utilities", "Electricity", "Water & Sewer", "Internet & Mobile"),
        Of("Food", "Groceries", "Restaurants", "Takeaway"),
        Of("Transport", "Public transport", "Fuel", "Car costs"));

    private static readonly ReadOnlyCollection<StarterCategory> German = Build(
        Of("Wohnen", "Miete oder Hypothek", "Einrichtung", "Unterhalt"),
        Of("Rechnungen & Nebenkosten", "Strom", "Wasser & Abwasser", "Internet & Telefon"),
        Of("Essen", "Lebensmittel", "Restaurants", "Essen zum Mitnehmen"),
        Of("Mobilität", "Öffentliche Verkehrsmittel", "Benzin", "Autokosten"));

    private static readonly ReadOnlyCollection<StarterCategory> French = Build(
        Of("Logement", "Loyer ou crédit immobilier", "Ameublement", "Entretien"),
        Of("Factures et charges", "Électricité", "Eau et assainissement", "Internet et mobile"),
        Of("Alimentation", "Courses", "Restaurants", "Plats à emporter"),
        Of("Transports", "Transports en commun", "Carburant", "Frais de voiture"));

    private static readonly ReadOnlyCollection<StarterCategory> Portuguese = Build(
        Of("Habitação", "Renda ou crédito à habitação", "Mobiliário", "Manutenção"),
        Of("Faturas e serviços", "Eletricidade", "Água e saneamento", "Internet e telemóvel"),
        Of("Alimentação", "Supermercado", "Restaurantes", "Take-away"),
        Of("Transportes", "Transportes públicos", "Combustível", "Despesas com o carro"));

    /// <summary>The languages in the order the list answer carries them.</summary>
    internal static IReadOnlyList<StarterSetLanguage> Languages { get; } = Array.AsReadOnly(
    [
        StarterSetLanguage.English, StarterSetLanguage.German, StarterSetLanguage.French, StarterSetLanguage.Portuguese,
    ]);

    /// <summary>The set of one language, in the table's order.</summary>
    internal static IReadOnlyList<StarterCategory> For(StarterSetLanguage language) => language switch
    {
        StarterSetLanguage.English => English,
        StarterSetLanguage.German => German,
        StarterSetLanguage.French => French,
        StarterSetLanguage.Portuguese => Portuguese,
        _ => throw new ArgumentOutOfRangeException(nameof(language), "The starter set language is not defined."),
    };

    /// <summary>The language's value on the wire.</summary>
    internal static string CodeOf(StarterSetLanguage language) => language switch
    {
        StarterSetLanguage.English => StarterSetLanguages.English,
        StarterSetLanguage.German => StarterSetLanguages.German,
        StarterSetLanguage.French => StarterSetLanguages.French,
        StarterSetLanguage.Portuguese => StarterSetLanguages.Portuguese,
        _ => throw new ArgumentOutOfRangeException(nameof(language), "The starter set language is not defined."),
    };

    /// <summary>A closed allow-list: ordinal and exact, with no case folding, trimming or tag normalisation (M462-02).</summary>
    internal static bool TryParse(string? code, out StarterSetLanguage language)
    {
        switch (code)
        {
            case StarterSetLanguages.English:
                language = StarterSetLanguage.English;
                return true;
            case StarterSetLanguages.German:
                language = StarterSetLanguage.German;
                return true;
            case StarterSetLanguages.French:
                language = StarterSetLanguage.French;
                return true;
            case StarterSetLanguages.Portuguese:
                language = StarterSetLanguage.Portuguese;
                return true;
            default:
                language = default;
                return false;
        }
    }

    private static StarterCategory Of(string name, params string[] subcategories) => new(name, Array.AsReadOnly(subcategories));

    private static ReadOnlyCollection<StarterCategory> Build(params StarterCategory[] categories) => Array.AsReadOnly(categories);
}
