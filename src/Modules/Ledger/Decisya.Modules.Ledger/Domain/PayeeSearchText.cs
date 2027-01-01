using System.Globalization;
using System.Text;
using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The payee filter (issues #477, #478): trimmed, 1 to <see cref="MaxLength"/> Unicode scalar values as typed, its
/// <see cref="Key"/> matched as a literal substring of <c>payees.search_key</c>.
/// </summary>
internal readonly record struct PayeeSearchText
{
    /// <summary>The most Unicode scalar values the filter holds: a payee name's own limit.</summary>
    internal const int MaxLength = PayeeName.MaxLength;

    private PayeeSearchText(string key)
    {
        Key = key;
    }

    /// <summary>The folded text (<see cref="PayeeSearchFold.Fold"/>). Personal data: never logged.</summary>
    [Sensitive]
    internal string Key { get; }

    /// <summary>
    /// True when the text holds only accent marks, so nothing is left after folding (rule A1): the filter matches no
    /// payee. An empty <see cref="Key"/> must never reach a substring match, which would match every payee.
    /// </summary>
    internal bool MatchesNothing => Key.Length == 0;

    /// <summary>
    /// True with null: no payee filter (absent, or blank after trimming). False: <c>ledger.payee_filter_invalid</c>
    /// (over 80 scalars or 160 UTF-16 units after trimming, a lone surrogate, a control character or a noncharacter).
    /// </summary>
    internal static bool TryCreate(string? raw, out PayeeSearchText? text)
    {
        text = null;
        if (raw is null)
        {
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        // Refused before the scan, so the cost never depends on the input's size.
        if (trimmed.Length > MaxLength * 2)
        {
            return false;
        }

        var scalars = 0;
        var index = 0;
        while (index < trimmed.Length)
        {
            // False for a lone surrogate, which neither Normalize nor the database can take.
            if (!Rune.TryGetRuneAt(trimmed, index, out var rune))
            {
                return false;
            }

            index += rune.Utf16SequenceLength;

            if (Rune.GetUnicodeCategory(rune) == UnicodeCategory.Control || CategoryName.IsNoncharacter(rune.Value))
            {
                return false;
            }

            scalars++;
            if (scalars > MaxLength)
            {
                return false;
            }
        }

        // The limits above are on the typed text; the folded key is never trimmed or length-checked again.
        text = new PayeeSearchText(PayeeSearchFold.Fold(trimmed));
        return true;
    }
}
