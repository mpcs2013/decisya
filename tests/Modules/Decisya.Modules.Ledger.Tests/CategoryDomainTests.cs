using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #460 at the domain level: the name rules of a category or sub-category (G1 A1, D8, DP-3; G3 M460-04 and
/// S460-01), the Free limits of 5 by 5 (G1 D3, D7) and the stored ids of a transaction's choice (G2 Q3). No database, no
/// host, no clock.
/// </summary>
[Trait("Category", "Unit")]
public sealed class CategoryDomainTests
{
    private const string Supplementary = "\U0001F34E";

    // A surrogate code point is built as the single UTF-16 unit it is: a lone surrogate.
    private static string Scalar(int codePoint) =>
        codePoint <= 0xFFFF ? ((char)codePoint).ToString() : char.ConvertFromUtf32(codePoint);

    private static CategoryName Name(string raw)
    {
        CategoryName.TryCreate(raw, out var name).Should().BeTrue();
        return name;
    }

    // ---- the name: what is kept ----

    [Theory]
    [InlineData("  Groceries  ", "Groceries")]
    [InlineData("\t Eating out \r\n", "Eating out")]
    [InlineData(" <b>Food</b> & \"drink\" ", "<b>Food</b> & \"drink\"")]
    [InlineData("<script>alert(1)</script>", "<script>alert(1)</script>")]
    [InlineData("**bold** &amp; %20", "**bold** &amp; %20")]
    public void A_name_is_trimmed_and_otherwise_kept_exactly_as_typed_markup_included(string raw, string stored)
    {
        Name(raw).Value.Should().Be(stored);
    }

    [Theory]
    [InlineData("a")]
    [InlineData(Supplementary)]
    public void Eighty_Unicode_scalar_values_are_accepted_and_eighty_one_refused(string scalar)
    {
        var eighty = string.Concat(Enumerable.Repeat(scalar, 80));
        var eightyOne = string.Concat(Enumerable.Repeat(scalar, 81));

        CategoryName.MaxLength.Should().Be(80);
        Name(eighty).Value.Should().Be(eighty);
        Name("  " + eighty + "  ").Value.Should().Be(eighty, "the length is counted after trimming");
        CategoryName.TryCreate(eightyOne, out var refused).Should().BeFalse();
        refused.Should().Be(default(CategoryName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" \t\r\n ")]
    [InlineData("\u00A0\u3000")]
    public void A_missing_empty_or_blank_name_is_refused(string? raw)
    {
        CategoryName.TryCreate(raw, out var name).Should().BeFalse();
        name.Should().Be(default(CategoryName));
    }

    // ---- the name: refused scalar values ----

    [Theory]
    [InlineData(0x0000)]
    [InlineData(0x000A)]
    [InlineData(0x0085)]
    [InlineData(0x00AD)]
    [InlineData(0x061C)]
    [InlineData(0x200B)]
    [InlineData(0x200C)]
    [InlineData(0x200D)]
    [InlineData(0x200E)]
    [InlineData(0x200F)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x202A)]
    [InlineData(0x202E)]
    [InlineData(0x2060)]
    [InlineData(0x2066)]
    [InlineData(0x2069)]
    [InlineData(0xFEFF)]
    [InlineData(0xFFFE)]
    [InlineData(0x13430)]
    [InlineData(0x1BCA0)]
    [InlineData(0x1D173)]
    [InlineData(0xE0001)]
    [InlineData(0xE0020)]
    [InlineData(0xE007F)]
    [InlineData(0xD800)]
    [InlineData(0xDBFF)]
    [InlineData(0xDC00)]
    [InlineData(0xDFFF)]
    public void A_name_holding_a_refused_scalar_value_is_refused(int codePoint)
    {
        // Between two letters, so trimming cannot remove it.
        CategoryName.TryCreate("a" + Scalar(codePoint) + "b", out var name).Should().BeFalse($"U+{codePoint:X4}");
        name.Should().Be(default(CategoryName));
    }

    // ---- the name: something must be visible ----

    [Theory]
    [InlineData(0x0301)]
    [InlineData(0x20DD)]
    [InlineData(0xFE0F)]
    [InlineData(0xE0100)]
    [InlineData(0x115F)]
    [InlineData(0x1160)]
    [InlineData(0x3164)]
    [InlineData(0xFFA0)]
    [InlineData(0x2800)]
    public void A_name_made_only_of_an_invisible_scalar_value_is_refused_and_the_same_value_beside_a_letter_is_accepted(int codePoint)
    {
        var invisible = Scalar(codePoint);

        CategoryName.TryCreate(invisible, out _).Should().BeFalse($"U+{codePoint:X4} alone");
        CategoryName.TryCreate(invisible + invisible, out _).Should().BeFalse($"U+{codePoint:X4} twice");
        CategoryName.TryCreate(invisible + " " + invisible, out _).Should().BeFalse($"U+{codePoint:X4} around a space");
        Name("a" + invisible).Value.Should().Be("a" + invisible);
    }

    // ---- the reserved names and the uniqueness key ----

    [Theory]
    [InlineData("Uncategorised")]
    [InlineData("uncategorised")]
    [InlineData("UNCATEGORISED")]
    [InlineData("  uNcAtEgOrIsEd  ")]
    [InlineData("Uncategorized")]
    [InlineData("uncategorized")]
    [InlineData("UNCATEGORIZED")]
    public void The_reserved_names_are_refused_in_any_case(string raw)
    {
        CategoryName.TryCreate(raw, out var name).Should().BeFalse();
        name.Should().Be(default(CategoryName));
    }

    [Fact]
    public void Composed_and_decomposed_forms_and_case_variants_give_the_same_key_and_keep_their_own_value()
    {
        const string composed = "\u00C9lectricit\u00E9";
        const string decomposed = "E\u0301lectricite\u0301";

        Name(decomposed).Key.Should().Be(Name(composed).Key);
        Name(composed.ToUpperInvariant()).Key.Should().Be(Name(composed).Key);
        Name(composed).Key.Should().Be("\u00E9lectricit\u00E9");
        Name(decomposed).Value.Should().Be(decomposed, "the stored name is the trimmed input, not the normalised one");
        Name("Food").Key.Should().Be(Name("FOOD").Key).And.Be(Name("  food ").Key);
        Name("Food").Key.Should().NotBe(Name("Foods").Key);
    }

    // ---- the limits ----

    [Theory]
    [InlineData(0, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(7, false)]
    public void A_new_entry_is_allowed_below_five_at_both_levels_and_refused_at_or_above_five(int used, bool allowed)
    {
        CategoryLimitCheck.AllowsCategory(used).Should().Be(allowed);
        CategoryLimitCheck.AllowsSubcategory(used).Should().Be(allowed);
    }

    [Fact]
    public void The_shown_limits_are_five_and_five()
    {
        CategoryLimitCheck.ShownCategoryLimit.Should().Be(5);
        CategoryLimitCheck.ShownSubcategoryLimit.Should().Be(5);
    }

    // ---- the choice and what the row stores ----

    [Fact]
    public void No_choice_stores_no_id()
    {
        var choice = CategoryChoice.None;

        choice.CategoryId.Should().BeNull();
        choice.SubcategoryId.Should().BeNull();
        choice.StoredCategoryId.Should().BeNull();
        choice.StoredSubcategoryId.Should().BeNull();
    }

    [Fact]
    public void A_category_only_choice_stores_the_category_id_only()
    {
        var category = Guid.CreateVersion7();

        var choice = CategoryChoice.CategoryOnly(category);

        choice.CategoryId.Should().Be(category);
        choice.StoredCategoryId.Should().Be(category);
        choice.StoredSubcategoryId.Should().BeNull();
    }

    [Fact]
    public void A_choice_with_a_subcategory_stores_the_subcategory_id_only_and_keeps_the_effective_category()
    {
        var category = Guid.CreateVersion7();
        var subcategory = Guid.CreateVersion7();

        var choice = CategoryChoice.WithSubcategory(category, subcategory);

        choice.CategoryId.Should().Be(category);
        choice.SubcategoryId.Should().Be(subcategory);
        choice.StoredCategoryId.Should().BeNull("the category is derived from the sub-category's parent (D1)");
        choice.StoredSubcategoryId.Should().Be(subcategory);
    }
}
