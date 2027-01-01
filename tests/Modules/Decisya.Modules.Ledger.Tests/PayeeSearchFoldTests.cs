using System.Text;
using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #478 (G1 Q1 B, A1; G2 D2): the payee search fold and the typed filter built on it. The expected values are
/// literals. No database.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PayeeSearchFoldTests
{
    private static PayeeSearchText Filter(string typed)
    {
        PayeeSearchText.TryCreate(typed, out var search).Should().BeTrue();
        search.Should().NotBeNull();
        return search!.Value;
    }

    [Theory]
    [InlineData("Caf\u00E9 Noord", "cafe noord")]
    [InlineData("JO\u00C3O", "joao")]
    [InlineData("S\u00F8rensen", "sorensen")]
    [InlineData("\u0141ukasz", "lukasz")]
    [InlineData("\u0141\u00F3d\u017A", "lodz")]
    [InlineData("Stra\u00DFe", "strasse")]
    [InlineData("STRA\u1E9EE", "strasse")]
    [InlineData("\u00C6\u00D8\u00C5", "aeoa")]
    [InlineData("\u0152uvre", "oeuvre")]
    [InlineData("\u0110or\u0111e", "dorde")]
    [InlineData("Concei\u00E7\u00E3o", "conceicao")]
    [InlineData("\u0130kea", "ikea")]
    [InlineData("\u01FErsted", "orsted")]
    [InlineData("\u0439 \u0451", "\u0438 \u0435")]
    [InlineData("100% Caf\u00E9", "100% cafe")]
    [InlineData("A_\u00E9", "a_e")]
    [InlineData("L'\u00C9t\u00E9", "l'ete")]
    [InlineData("back\\slash", "back\\slash")]
    public void Accents_case_and_the_listed_letters_are_folded_whatever_the_Unicode_form(string typed, string expected)
    {
        Filter(typed.Normalize(NormalizationForm.FormC)).Key.Should().Be(expected);
        Filter(typed.Normalize(NormalizationForm.FormD)).Key.Should().Be(expected);
    }

    [Theory]
    [InlineData("\u00DE\u00F3r", "\u00FEor")] // thorn stays
    [InlineData("\u00D0", "\u00F0")] // eth is not the barred d
    [InlineData("\u304C\u3093\u3053", "\u304C\u3093\u3053")] // kana voicing mark stays
    [InlineData("\u304B\u3099", "\u304C")] // and is recomposed
    [InlineData("\uAC00", "\uAC00")]
    [InlineData("a\u1DC0", "a\u1DC0")] // a mark outside U+0300..U+036F
    [InlineData("a\u20D7", "a\u20D7")]
    [InlineData("\uFB01", "\uFB01")] // compatibility forms are not added (S4)
    [InlineData("\uFF21", "\uFF41")]
    public void Nothing_outside_the_rule_is_folded(string typed, string expected) =>
        Filter(typed).Key.Should().Be(expected);

    [Theory]
    [InlineData("\u0300")]
    [InlineData("\u036F")]
    [InlineData("\u0301")]
    [InlineData("\u0301\u0300")]
    public void A_text_of_accent_marks_only_is_a_filter_that_matches_nothing(string typed)
    {
        var search = Filter(typed);

        search.Key.Should().BeEmpty();
        search.MatchesNothing.Should().BeTrue();
    }

    // S478-02: marks around a space fold to the space, which is matched as such.
    [Fact]
    public void Marks_around_a_space_fold_to_the_space_and_are_not_an_empty_key()
    {
        var search = Filter("\u0301 \u0301");

        search.Key.Should().Be(" ");
        search.MatchesNothing.Should().BeFalse();
    }

    [Fact]
    public void The_limit_is_on_the_typed_text_and_the_key_may_be_longer()
    {
        Filter(new string('\u00DF', 80)).Key.Should().Be(new string('s', 160));
        Filter(new string('\u00E9', 80)).Key.Should().Be(new string('e', 80));

        // S5: the limit counts the text as typed, so 80 decomposed letters are 160 characters.
        foreach (var typed in new[] { new string('\u00E9', 81), new string('\u00E9', 80).Normalize(NormalizationForm.FormD) })
        {
            PayeeSearchText.TryCreate(typed, out var tooLong).Should().BeFalse();
            tooLong.Should().BeNull();
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_text_is_no_filter(string typed)
    {
        PayeeSearchText.TryCreate(typed, out var search).Should().BeTrue();
        search.Should().BeNull();
    }
}
