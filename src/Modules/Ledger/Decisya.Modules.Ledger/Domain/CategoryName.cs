using System.Globalization;
using System.Text;
using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The name of a category or a sub-category (issue #460, G1 A1 and D8; G3 M460-04, S460-01). Trimmed, then 1 to
/// <see cref="MaxLength"/> Unicode scalar values. Each scalar (never each UTF-16 unit) is checked: a lone surrogate, a
/// noncharacter, a control, format or line or paragraph separator character is refused, and so is a name with no visible
/// character. Only after those checks is <see cref="Key"/> computed, the value uniqueness is compared on. The reserved
/// keys "uncategorised" and "uncategorized" are refused. The stored name is exactly the trimmed input.
/// </summary>
internal readonly record struct CategoryName
{
    /// <summary>The most Unicode scalar values a name holds.</summary>
    internal const int MaxLength = 80;

    private const string ReservedBritish = "uncategorised";
    private const string ReservedAmerican = "uncategorized";

    private CategoryName(string value, string key)
    {
        Value = value;
        Key = key;
    }

    /// <summary>The trimmed name. Null only for <c>default(CategoryName)</c>, which no factory returns.</summary>
    [Sensitive]
    internal string Value { get; }

    /// <summary>NFC, then the invariant lowercase mapping: the same function as the database's <c>name_key</c> column.</summary>
    [Sensitive]
    internal string Key { get; }

    /// <summary>Validates <paramref name="raw"/> and returns the trimmed name with its key.</summary>
    internal static bool TryCreate(string? raw, out CategoryName name)
    {
        name = default;
        if (raw is null)
        {
            return false;
        }

        var trimmed = raw.Trim();

        // A name of at most 80 scalar values is at most 160 UTF-16 code units: refuse anything longer
        // before the scan, so the cost never depends on the input's size.
        if (trimmed.Length == 0 || trimmed.Length > MaxLength * 2)
        {
            return false;
        }

        var scalars = 0;
        var visible = false;
        var index = 0;
        while (index < trimmed.Length)
        {
            // False for a lone surrogate, which neither Normalize nor the database can take.
            if (!Rune.TryGetRuneAt(trimmed, index, out var rune))
            {
                return false;
            }

            index += rune.Utf16SequenceLength;

            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control
                    or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator
                || IsNoncharacter(rune.Value))
            {
                return false;
            }

            visible |= !IsInvisible(rune.Value, category);

            scalars++;
            if (scalars > MaxLength)
            {
                return false;
            }
        }

        if (!visible)
        {
            return false;
        }

        // Parity with pg_c_utf8 simple case mapping: it lowers U+0130 to U+0069, ToLowerInvariant keeps it.
        var folded = trimmed.Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('\u0130', 'i');
        if (folded is ReservedBritish or ReservedAmerican)
        {
            return false;
        }

        name = new CategoryName(trimmed, folded);
        return true;
    }

    // Normalize refuses some noncharacters with an exception, which would be a 500.
    private static bool IsNoncharacter(int value) =>
        (value & 0xFFFE) == 0xFFFE || value is >= 0xFDD0 and <= 0xFDEF;

    // What draws nothing on its own: combining marks, variation selectors, the Hangul and Braille fillers and spaces.
    private static bool IsInvisible(int value, UnicodeCategory category) =>
        category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpaceSeparator
        || value is (>= 0xFE00 and <= 0xFE0F)
            or (>= 0xE0100 and <= 0xE01EF)
            or 0x115F
            or 0x1160
            or 0x3164
            or 0xFFA0
            or 0x2800;
}
