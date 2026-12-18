using Decisya.Modules.Ledger.Domain;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 A6: a transaction note is trimmed; empty after trimming means "no note" (stored <c>NULL</c>, returned
/// <c>null</c>); otherwise 1 to 500 Unicode scalar values, exact case kept, line breaks (U+000A, U+000D) allowed, every other
/// control character and any lone surrogate refused. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class TransactionNoteTests
{
    private const string Astral = "\U0001F600";

    [Fact]
    public void The_longest_note_is_500_characters()
    {
        TransactionNote.MaxLength.Should().Be(500);
    }

    // ---- no note ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n")]
    [InlineData("\r\n\r\n")]
    [InlineData(" \t \n ")]
    public void A_missing_or_blank_note_means_no_note(string? raw)
    {
        TransactionNote.TryCreate(raw, out var note).Should().BeTrue();

        note.Value.Should().BeNull();
        note.Should().Be(TransactionNote.None);
    }

    [Fact]
    public void The_none_note_has_no_value()
    {
        TransactionNote.None.Value.Should().BeNull();
        default(TransactionNote).Value.Should().BeNull();
    }

    // ---- trim and exact text ----

    [Theory]
    [InlineData("Lunch", "Lunch")]
    [InlineData("  Lunch with Ana  ", "Lunch with Ana")]
    [InlineData(" Lunch ", "Lunch")]
    [InlineData("Lunch   with   Ana", "Lunch   with   Ana")]
    [InlineData("ACME refund", "ACME refund")]
    public void A_note_is_trimmed_and_otherwise_kept_exactly_as_typed(string raw, string expected)
    {
        TransactionNote.TryCreate(raw, out var note).Should().BeTrue();

        note.Value.Should().Be(expected);
    }

    // ---- line breaks are allowed ----

    [Theory]
    [InlineData("line one\nline two")]
    [InlineData("line one\r\nline two")]
    [InlineData("line one\rline two")]
    [InlineData("a\n\nb")]
    public void Line_breaks_inside_a_note_are_kept(string raw)
    {
        TransactionNote.TryCreate(raw, out var note).Should().BeTrue();

        note.Value.Should().Be(raw);
    }

    [Fact]
    public void A_line_break_at_either_end_is_trimmed_with_the_other_white_space()
    {
        TransactionNote.TryCreate("\nline one\nline two\r\n", out var note).Should().BeTrue();

        note.Value.Should().Be("line one\nline two");
    }

    [Fact]
    public void A_line_break_counts_as_one_character_each()
    {
        // 'a' + 498 CR LF characters (249 pairs) + 'b' = 500 characters; one more makes 501.
        var body = "a" + string.Concat(Enumerable.Repeat("\r\n", 249)) + "b";

        TransactionNote.TryCreate(body, out _).Should().BeTrue();
        TransactionNote.TryCreate(body + "c", out _).Should().BeFalse();
    }

    // ---- lengths: 0 to 500 scalar values ----

    [Fact]
    public void A_note_of_500_characters_is_accepted_and_501_is_refused()
    {
        TransactionNote.TryCreate(new string('n', 500), out var note).Should().BeTrue();
        note.Value.Should().HaveLength(500);

        TransactionNote.TryCreate(new string('n', 501), out _).Should().BeFalse();
    }

    [Fact]
    public void The_length_is_counted_after_trimming()
    {
        TransactionNote.TryCreate("  " + new string('n', 500) + "  ", out _).Should().BeTrue();
        TransactionNote.TryCreate("  " + new string('n', 501) + "  ", out _).Should().BeFalse();
    }

    [Fact]
    public void The_length_counts_scalar_values_not_UTF_16_units()
    {
        var accepted = string.Concat(Enumerable.Repeat(Astral, 500));
        var refused = string.Concat(Enumerable.Repeat(Astral, 501));

        TransactionNote.TryCreate(accepted, out var note).Should().BeTrue();
        note.Value.Should().HaveLength(1000);
        TransactionNote.TryCreate(refused, out _).Should().BeFalse();
    }

    [Fact]
    public void A_very_long_input_is_refused_without_scanning_it_all()
    {
        TransactionNote.TryCreate(new string('n', 5_000_000), out _).Should().BeFalse();
    }

    // ---- what Postgres cannot store ----

    [Theory]
    [InlineData("a\0b")]
    [InlineData("a\tb")]
    [InlineData("a\u0007b")]
    [InlineData("a\u000Bb")]
    [InlineData("a\u000Cb")]
    [InlineData("a\u001Bb")]
    [InlineData("a\u007Fb")]
    [InlineData("a\u0085b")]
    public void A_control_character_other_than_a_line_break_is_refused(string raw)
    {
        TransactionNote.TryCreate(raw, out var note).Should().BeFalse();

        note.Value.Should().BeNull();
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

        TransactionNote.TryCreate(raw, out _).Should().BeFalse();
    }

    [Fact]
    public void A_valid_surrogate_pair_and_ordinary_punctuation_are_accepted()
    {
        var text = "Refund " + Astral + " (order #12) éè ü";

        TransactionNote.TryCreate(text, out var note).Should().BeTrue();

        note.Value.Should().Be(text);
    }
}
