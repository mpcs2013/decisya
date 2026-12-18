using System.Buffers.Text;
using System.Globalization;
using System.Text;
using NodaTime;
using NodaTime.Text;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The register's keyset position (issue #413, G2 "The register"): the last item served, as its date, creation instant
/// and id. Wire form: base64url (no padding) of <c>yyyy-MM-dd|&lt;Unix ticks&gt;|&lt;id "D"&gt;</c>, at most
/// <see cref="MaxLength"/> characters. Opaque to clients but not encrypted; it carries no amount, payee, note or person
/// id. Parsing is strict and every failure, an overflowing tick count and an unrepresentable date included, is a
/// <see langword="false"/> that the endpoint turns into 400 <c>ledger.cursor_invalid</c>, never a 500 (G3 M413-05 (c)). The
/// length is checked before anything is decoded.
/// </summary>
internal sealed record TransactionCursor(LocalDate OccurredOn, Instant CreatedAt, Guid Id)
{
    /// <summary>The longest cursor text accepted (the longest one issued is 90 characters).</summary>
    internal const int MaxLength = 96;

    // The Unix tick counts of 1970-01-01 and 9999-12-31T23:59:59.9999999Z: the span a stored instant can have.
    private const long MinTicks = 0;
    private const long MaxTicks = 2_534_023_007_999_999_999;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public string Encode()
    {
        var text = string.Create(
            CultureInfo.InvariantCulture,
            $"{LocalDatePattern.Iso.Format(OccurredOn)}|{CreatedAt.ToUnixTimeTicks()}|{Id:D}");
        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>Parses a cursor. Anything this server did not issue (byte for byte) is <see langword="false"/>.</summary>
    public static bool TryParse(string? text, out TransactionCursor cursor)
    {
        cursor = null!;

        if (string.IsNullOrEmpty(text) || text.Length > MaxLength)
        {
            return false;
        }

        foreach (var c in text)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                return false;
            }
        }

        var buffer = new byte[Base64Url.GetMaxDecodedLength(text.Length)];
        int written;
        try
        {
            if (!Base64Url.TryDecodeFromChars(text, buffer, out written))
            {
                return false;
            }
        }
        catch (FormatException)
        {
            // Malformed base64url (for example a single character) throws instead of returning false.
            return false;
        }

        // Only the issued canonical form is valid: spare base64 bits that decode to the same bytes are refused.
        if (!string.Equals(Base64Url.EncodeToString(buffer.AsSpan(0, written)), text, StringComparison.Ordinal))
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = StrictUtf8.GetString(buffer, 0, written);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var parts = decoded.Split('|');
        if (parts.Length != 3 || parts[0].Length != 10 || parts[1].Length is < 1 or > 19)
        {
            return false;
        }

        var date = LocalDatePattern.Iso.Parse(parts[0]);
        if (!date.Success || date.Value.Year is < 1 or > 9999)
        {
            return false;
        }

        if (!long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks is < MinTicks or > MaxTicks)
        {
            return false;
        }

        if (!Guid.TryParseExact(parts[2], "D", out var id) || id == Guid.Empty)
        {
            return false;
        }

        var parsed = new TransactionCursor(date.Value, Instant.FromUnixTimeTicks(ticks), id);

        // Canonical form only: no leading zeros, no upper-case uuid, no spare base64 bits.
        if (!string.Equals(parsed.Encode(), text, StringComparison.Ordinal))
        {
            return false;
        }

        cursor = parsed;
        return true;
    }
}
