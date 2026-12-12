using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Q1 B and Story 1: a payee name is trimmed, then 1 to 80 Unicode scalar values, and is otherwise kept exactly
/// as typed (no case change, no normalisation: <c>ACME</c> and <c>acme</c> are two payees until EP-05 merges them). A lone
/// surrogate or a control character is refused because Postgres cannot store them. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PayeeNameTests
{
    private const string Astral = "\U0001F600";

    private static PayeeName Name(string raw) =>
        PayeeName.TryCreate(raw, out var name) ? name : throw new InvalidOperationException("The test payee is invalid.");

    [Fact]
    public void The_longest_payee_is_80_characters()
    {
        PayeeName.MaxLength.Should().Be(80);
    }

    // ---- trim and exact text ----

    [Theory]
    [InlineData("ACME", "ACME")]
    [InlineData("  ACME  ", "ACME")]
    [InlineData("\tACME\n", "ACME")]
    [InlineData(" ACME ", "ACME")]
    [InlineData("Corner Shop", "Corner Shop")]
    [InlineData("Corner   Shop", "Corner   Shop")]
    [InlineData("  a  ", "a")]
    public void A_payee_is_trimmed_and_otherwise_kept_exactly_as_typed(string raw, string expected)
    {
        PayeeName.TryCreate(raw, out var name).Should().BeTrue();

        name.Value.Should().Be(expected);
    }

    [Fact]
    public void The_stored_case_is_the_entered_case_and_two_cases_are_two_payees()
    {
        var upper = Name("ACME");
        var lower = Name("acme");

        upper.Value.Should().Be("ACME");
        lower.Value.Should().Be("acme");
        upper.Should().NotBe(lower, "Q1: the match is exact and case-sensitive");
        Name("ACME").Should().Be(upper);
    }

    [Fact]
    public void Accents_and_composed_forms_are_not_normalised()
    {
        var composed = Name("Café");
        var decomposed = Name("Café");

        composed.Value.Should().Be("Café");
        decomposed.Value.Should().Be("Café");
        composed.Should().NotBe(decomposed);
    }

    // ---- lengths: 1 to 80 scalar values ----

    [Fact]
    public void A_payee_of_80_characters_is_accepted_and_81_is_refused()
    {
        PayeeName.TryCreate(new string('a', 80), out var name).Should().BeTrue();
        name.Value.Should().HaveLength(80);

        PayeeName.TryCreate(new string('a', 81), out _).Should().BeFalse();
    }

    [Fact]
    public void The_length_is_counted_after_trimming()
    {
        PayeeName.TryCreate("  " + new string('a', 80) + "  ", out _).Should().BeTrue();
        PayeeName.TryCreate("  " + new string('a', 81) + "  ", out _).Should().BeFalse();
    }

    [Fact]
    public void The_length_counts_scalar_values_not_UTF_16_units()
    {
        var eighty = string.Concat(Enumerable.Repeat(Astral, 80));
        var eightyOne = string.Concat(Enumerable.Repeat(Astral, 81));

        PayeeName.TryCreate(eighty, out var name).Should().BeTrue();
        name.Value.Should().HaveLength(160);
        PayeeName.TryCreate(eightyOne, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    [InlineData(" ")]
    public void A_missing_or_blank_payee_is_refused(string? raw)
    {
        PayeeName.TryCreate(raw, out var name).Should().BeFalse();

        name.Should().Be(default(PayeeName));
    }

    [Fact]
    public void A_very_long_input_is_refused_without_scanning_it_all()
    {
        PayeeName.TryCreate(new string('a', 5_000_000), out _).Should().BeFalse();
    }

    // ---- what Postgres cannot store ----

    [Theory]
    [InlineData("a\0b")]
    [InlineData("a\tb")]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("a\u0007b")]
    [InlineData("a\u007Fb")]
    [InlineData("a\u0085b")]
    public void A_control_character_inside_the_payee_is_refused(string raw)
    {
        PayeeName.TryCreate(raw, out _).Should().BeFalse();
    }

    // The surrogates are built inside the test: xUnit serialises InlineData strings when it discovers tests, and a lone
    // surrogate does not survive that round trip (it arrives as U+FFFD, a valid character).
    [Theory]
    [InlineData("a{H}")]
    [InlineData("{L}b")]
    [InlineData("a{H}b")]
    [InlineData("a{M}{M}")]
    public void A_lone_surrogate_is_refused(string template)
    {
        var raw = template.Replace("{H}", "\uD800", StringComparison.Ordinal)
            .Replace("{L}", "\uDC00", StringComparison.Ordinal)
            .Replace("{M}", "\uDBFF", StringComparison.Ordinal);

        PayeeName.TryCreate(raw, out _).Should().BeFalse();
    }

    [Fact]
    public void A_valid_surrogate_pair_and_ordinary_symbols_are_accepted()
    {
        PayeeName.TryCreate("Café " + Astral + " & Sons, Ltd. (No. 1)", out var name).Should().BeTrue();

        name.Value.Should().Be("Café " + Astral + " & Sons, Ltd. (No. 1)");
    }

    [Fact]
    public void A_default_payee_has_no_value_and_no_factory_returns_one()
    {
        default(PayeeName).Value.Should().BeNull();
    }
}
