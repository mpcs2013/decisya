using System.Text;
using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #462, G2 R-462-2 and G3 M462-02 (a): the four sets hold 4 categories with 3 sub-categories each, in G1's order
/// and letter for letter; every name passes the category name rules unchanged; keys are unique at each level; and the
/// language parse is a closed, exact allow-list. The pinned strings are G1's table: a reviewer's wording change edits
/// <c>Domain/StarterSet.cs</c>, that table and this pin together. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class StarterSetTests
{
    private static readonly Dictionary<string, string[][]> Table = new(StringComparer.Ordinal)
    {
        ["en"] =
        [
            ["Home", "Rent or mortgage", "Furnishings", "Maintenance"],
            ["Bills & Utilities", "Electricity", "Water & Sewer", "Internet & Mobile"],
            ["Food", "Groceries", "Restaurants", "Takeaway"],
            ["Transport", "Public transport", "Fuel", "Car costs"],
        ],
        ["de"] =
        [
            ["Wohnen", "Miete oder Kredit", "Einrichtung", "Instandhaltung"],
            ["Rechnungen & Nebenkosten", "Strom", "Wasser & Abwasser", "Internet & Mobilfunk"],
            ["Essen", "Lebensmittel", "Restaurants", "Essen zum Mitnehmen"],
            ["Mobilität", "Öffentliche Verkehrsmittel", "Kraftstoff", "Autokosten"],
        ],
        ["fr"] =
        [
            ["Logement", "Loyer ou crédit immobilier", "Ameublement", "Entretien"],
            ["Factures et charges", "Électricité", "Eau et assainissement", "Internet et mobile"],
            ["Alimentation", "Courses", "Restaurants", "Plats à emporter"],
            ["Transports", "Transports en commun", "Carburant", "Frais de voiture"],
        ],
        ["pt"] =
        [
            ["Habitação", "Renda ou crédito à habitação", "Mobiliário", "Manutenção"],
            ["Faturas e serviços", "Eletricidade", "Água e saneamento", "Internet e telemóvel"],
            ["Alimentação", "Supermercado", "Restaurantes", "Take-away"],
            ["Transportes", "Transportes públicos", "Combustível", "Despesas com o carro"],
        ],
    };

    private static StarterSetLanguage Language(string code)
    {
        StarterSet.TryParse(code, out var language).Should().BeTrue(code);
        return language;
    }

    [Fact]
    public void The_languages_are_English_German_French_Portuguese_in_that_order_with_their_wire_codes()
    {
        StarterSet.Languages.Should().Equal(
            StarterSetLanguage.English, StarterSetLanguage.German, StarterSetLanguage.French, StarterSetLanguage.Portuguese);
        StarterSet.Languages.Select(StarterSet.CodeOf).Should().Equal("en", "de", "fr", "pt");
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("pt")]
    public void Each_language_holds_the_names_of_the_table_letter_for_letter_in_order(string code)
    {
        var set = StarterSet.For(Language(code));

        set.Should().HaveCount(4);
        set.Count.Should().Be(StarterSet.CategoryCount);
        set.Should().OnlyContain(c => c.Subcategories.Count == 3);
        StarterSet.SubcategoryCount.Should().Be(3);
        for (var i = 0; i < 4; i++)
        {
            string[] actual = [set[i].Name, .. set[i].Subcategories];
            actual.Should().Equal(Table[code][i], $"{code}, category {i + 1}");
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("pt")]
    public void Every_name_is_NFC_has_only_ordinary_spaces_and_passes_the_name_rules_unchanged(string code)
    {
        var names = StarterSet.For(Language(code)).SelectMany(c => c.Subcategories.Prepend(c.Name)).ToList();

        names.Should().HaveCount(16);
        foreach (var name in names)
        {
            name.IsNormalized(NormalizationForm.FormC).Should().BeTrue($"{code}: '{name}' is precomposed");
            name.Any(c => char.IsWhiteSpace(c) && c != ' ').Should().BeFalse($"{code}: '{name}' holds only U+0020 spaces");
            CategoryName.TryCreate(name, out var parsed).Should().BeTrue($"{code}: '{name}' is an allowed, unreserved name");
            parsed.Value.Should().Be(name, "trimming changes nothing");
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("fr")]
    [InlineData("pt")]
    public void No_name_repeats_at_its_level_ignoring_case_and_Unicode_form(string code)
    {
        static string Key(string raw)
        {
            CategoryName.TryCreate(raw, out var name).Should().BeTrue(raw);
            return name.Key;
        }

        var set = StarterSet.For(Language(code));

        set.Select(c => Key(c.Name)).Should().OnlyHaveUniqueItems($"{code}: categories of one space");
        foreach (var category in set)
        {
            category.Subcategories.Select(Key).Should().OnlyHaveUniqueItems($"{code}: sub-categories of '{category.Name}'");
        }
    }

    [Fact]
    public void The_whole_set_fits_an_empty_space_and_not_one_that_holds_two_categories()
    {
        CategoryLimitCheck.AllowsCategories(0, StarterSet.CategoryCount).Should().BeTrue();
        CategoryLimitCheck.AllowsSubcategories(0, StarterSet.SubcategoryCount).Should().BeTrue();
        CategoryLimitCheck.AllowsCategories(1, StarterSet.CategoryCount).Should().BeTrue("4 + 1 is the limit");
        CategoryLimitCheck.AllowsCategories(2, StarterSet.CategoryCount).Should().BeFalse();
        CategoryLimitCheck.AllowsSubcategories(3, StarterSet.SubcategoryCount).Should().BeFalse();
    }

    // ---- M462-02 (a): a closed, exact allow-list ----

    [Theory]
    [InlineData("en", "en")]
    [InlineData("de", "de")]
    [InlineData("fr", "fr")]
    [InlineData("pt", "pt")]
    public void TryParse_accepts_the_four_codes(string code, string expected)
    {
        StarterSet.TryParse(code, out var language).Should().BeTrue();

        StarterSet.CodeOf(language).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" en")]
    [InlineData("en ")]
    [InlineData("EN")]
    [InlineData("En")]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("English")]
    [InlineData("pt_PT")]
    [InlineData("pt-PT")]
    [InlineData("pt-BR")]
    [InlineData("de-CH")]
    [InlineData("it")]
    public void TryParse_refuses_everything_else(string? code)
    {
        StarterSet.TryParse(code, out var language).Should().BeFalse();

        StarterSet.Languages.Should().NotContain(language, "a refused value yields no language");
    }
}
