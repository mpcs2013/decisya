using System.Buffers.Text;
using System.Text;
using Decisya.Modules.Ledger.Application;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G2 "The register" and G3 M413-05 (c): the keyset cursor is opaque but not trusted. It round-trips what the
/// server issued, byte for byte; everything else (malformed, oversized, wrong alphabet, forged parts, an overflowing or
/// out-of-range tick count, an unrepresentable date, a non-canonical form) is <see langword="false"/>, never an exception
/// and never a 500, and the length is checked before anything is decoded. The endpoint turns each refusal into 400
/// <c>ledger.cursor_invalid</c>. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class TransactionCursorTests
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    private static readonly Guid SomeId = Guid.Parse("0197c8a0-1234-7abc-8def-0123456789ab");

    private static TransactionCursor Sample() =>
        new(new LocalDate(2026, 12, 12), Instant.FromUnixTimeTicks(17_657_000_000_123_450), SomeId);

    private static string Forge(string text) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));

    // ---- the round trip ----

    [Fact]
    public void A_cursor_the_server_issued_parses_back_to_the_same_position()
    {
        var issued = Sample();

        TransactionCursor.TryParse(issued.Encode(), out var parsed).Should().BeTrue();

        parsed.Should().Be(issued);
        parsed.OccurredOn.Should().Be(new LocalDate(2026, 12, 12));
        parsed.CreatedAt.ToUnixTimeTicks().Should().Be(17_657_000_000_123_450);
        parsed.Id.Should().Be(SomeId);
    }

    [Theory]
    [InlineData(1990, 1, 1, 0L)]
    [InlineData(2026, 12, 12, 1L)]
    [InlineData(2027, 12, 12, 17_657_000_000_000_000L)]
    [InlineData(9999, 12, 31, 2_534_023_007_999_999_999L)]
    public void The_round_trip_holds_across_the_date_and_tick_range(int year, int month, int day, long ticks)
    {
        var issued = new TransactionCursor(new LocalDate(year, month, day), Instant.FromUnixTimeTicks(ticks), SomeId);

        TransactionCursor.TryParse(issued.Encode(), out var parsed).Should().BeTrue();

        parsed.Should().Be(issued);
    }

    [Fact]
    public void An_issued_cursor_uses_only_the_url_safe_alphabet_and_stays_inside_the_length_cap()
    {
        var longest = new TransactionCursor(
            new LocalDate(9999, 12, 31), Instant.FromUnixTimeTicks(2_534_023_007_999_999_999), Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));

        var text = longest.Encode();

        text.Should().HaveLength(90).And.MatchRegex("^[A-Za-z0-9_-]+$");
        text.Length.Should().BeLessThanOrEqualTo(TransactionCursor.MaxLength);
        TransactionCursor.MaxLength.Should().Be(96);
    }

    // ---- refused input: nothing throws ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_missing_or_empty_cursor_is_invalid(string? text)
    {
        TransactionCursor.TryParse(text, out var cursor).Should().BeFalse();

        cursor.Should().BeNull();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("not a cursor")]
    [InlineData("%%%%")]
    [InlineData("a")]
    [InlineData("AAAA")]
    public void A_malformed_cursor_is_invalid(string text)
    {
        TransactionCursor.TryParse(text, out _).Should().BeFalse();
    }

    [Fact]
    public void An_oversized_cursor_is_invalid_and_is_refused_before_it_is_decoded()
    {
        TransactionCursor.TryParse(new string('A', TransactionCursor.MaxLength + 1), out _).Should().BeFalse();
        TransactionCursor.TryParse(new string('A', 1_000_000), out _).Should().BeFalse();
        TransactionCursor.TryParse(Sample().Encode() + new string('A', 7), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData('+')]
    [InlineData('/')]
    [InlineData('=')]
    [InlineData(' ')]
    [InlineData('.')]
    public void A_character_outside_the_url_safe_alphabet_makes_the_cursor_invalid(char intruder)
    {
        var text = Sample().Encode();

        TransactionCursor.TryParse(string.Concat(text.AsSpan(0, 10), intruder.ToString(), text.AsSpan(11)), out _).Should().BeFalse();
        TransactionCursor.TryParse(text + intruder, out _).Should().BeFalse();
    }

    [Fact]
    public void A_standard_base64_cursor_with_padding_is_invalid()
    {
        var bytes = Encoding.UTF8.GetBytes($"2026-12-12|1|{SomeId:D}");

        TransactionCursor.TryParse(Convert.ToBase64String(bytes), out _).Should().BeFalse();
    }

    [Fact]
    public void A_cursor_that_is_not_valid_utf8_is_invalid()
    {
        TransactionCursor.TryParse(Base64Url.EncodeToString([0xFF, 0xFE, 0xFD]), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("2026-12-12|1")]
    [InlineData("2026-12-12|1|0197c8a0-1234-7abc-8def-0123456789ab|extra")]
    [InlineData("2026-12-12||0197c8a0-1234-7abc-8def-0123456789ab")]
    [InlineData("|1|0197c8a0-1234-7abc-8def-0123456789ab")]
    [InlineData("2026-12-12|abc|0197c8a0-1234-7abc-8def-0123456789ab")]
    [InlineData("2026-12-12|1.5|0197c8a0-1234-7abc-8def-0123456789ab")]
    [InlineData("2026-12-12|-5|0197c8a0-1234-7abc-8def-0123456789ab")]
    [InlineData("2026-12-12|+5|0197c8a0-1234-7abc-8def-0123456789ab")]
    [InlineData("2026-12-12| 5|0197c8a0-1234-7abc-8def-0123456789ab")]
    [InlineData("2026-12-12|1|not-a-guid")]
    [InlineData("2026-12-12|1|0197c8a01234-7abc-8def-0123456789ab")]
    [InlineData("2026-12-12|1|{0197c8a0-1234-7abc-8def-0123456789ab}")]
    [InlineData("2026-12-12|1|00000000-0000-0000-0000-000000000000")]
    public void A_forged_cursor_with_a_wrong_part_is_invalid(string text)
    {
        TransactionCursor.TryParse(Forge(text), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-30")]
    [InlineData("2026-1-1")]
    [InlineData("2026/12/12")]
    [InlineData("0000-01-01")]
    [InlineData("10000-01-01")]
    [InlineData("-001-01-01")]
    [InlineData("26-12-12")]
    public void An_out_of_range_or_unrepresentable_date_is_invalid(string date)
    {
        TransactionCursor.TryParse(Forge($"{date}|1|{SomeId:D}"), out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("9223372036854775808")]
    [InlineData("9999999999999999999")]
    [InlineData("99999999999999999999")]
    [InlineData("2534023008000000000")]
    public void A_tick_count_that_overflows_or_leaves_the_instant_range_is_invalid_and_does_not_throw(string ticks)
    {
        var act = () => TransactionCursor.TryParse(Forge($"2026-12-12|{ticks}|{SomeId:D}"), out _);

        act.Should().NotThrow().Which.Should().BeFalse();
    }

    [Theory]
    [InlineData("01")]
    [InlineData("0001")]
    [InlineData("00")]
    public void A_non_canonical_tick_count_with_leading_zeros_is_invalid(string ticks)
    {
        TransactionCursor.TryParse(Forge($"2026-12-12|{ticks}|{SomeId:D}"), out _).Should().BeFalse();
    }

    [Fact]
    public void An_upper_case_guid_is_not_the_canonical_form_and_is_invalid()
    {
        TransactionCursor.TryParse(Forge($"2026-12-12|1|{SomeId.ToString("D").ToUpperInvariant()}"), out _).Should().BeFalse();
    }

    [Fact]
    public void Spare_base64_bits_that_decode_to_the_same_bytes_are_not_the_issued_form_and_are_invalid()
    {
        var text = Sample().Encode();
        var last = Alphabet.IndexOf(text[^1], StringComparison.Ordinal);
        var mutated = string.Concat(text.AsSpan(0, text.Length - 1), Alphabet[last | 1].ToString());

        mutated.Should().NotBe(text);
        TransactionCursor.TryParse(mutated, out _).Should().BeFalse();
    }

    [Fact]
    public void A_hand_built_cursor_of_the_exact_issued_form_is_only_ever_a_position()
    {
        // Opaque, not encrypted and not signed (G3 M413-05): it carries no amount, payee, note or person id, so a
        // hand-built one grants nothing beyond a position in the caller's own account.
        TransactionCursor.TryParse(Forge($"2026-12-12|1000000|{SomeId:D}"), out var parsed).Should().BeTrue();

        parsed.OccurredOn.Should().Be(new LocalDate(2026, 12, 12));
        parsed.CreatedAt.ToUnixTimeTicks().Should().Be(1_000_000);
        parsed.Id.Should().Be(SomeId);
    }
}
