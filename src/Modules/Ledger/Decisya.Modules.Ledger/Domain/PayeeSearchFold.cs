using System.Text;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The payee search fold (issue #478, G1 Q1 B), used only by the payee filter; category names keep
/// <see cref="TextKey"/>. In this order: NFD, the combining marks U+0300 to U+036F dropped, the invariant lowercase
/// mapping (parity with pg_c_utf8), U+00F8 U+0142 U+0111 to o l d, U+00DF U+00E6 U+0153 to ss ae oe, NFC. The same
/// function as the database's <c>payees.search_key</c>. Input must already be validated (no lone surrogate, no
/// noncharacter), or <see cref="string.Normalize(NormalizationForm)"/> throws.
/// </summary>
internal static class PayeeSearchFold
{
    private const char FirstDroppedMark = '\u0300';
    private const char LastDroppedMark = '\u036F';

    internal static string Fold(string validated)
    {
        var decomposed = validated.Normalize(NormalizationForm.FormD);

        var unmarked = new StringBuilder(decomposed.Length);
        foreach (var unit in decomposed)
        {
            // The range holds no surrogate, so a walk over UTF-16 units never splits a pair.
            if (unit is < FirstDroppedMark or > LastDroppedMark)
            {
                unmarked.Append(unit);
            }
        }

        // Only lower-case letters are listed: the capitals arrive lowered.
        return unmarked.ToString()
            .ToLowerInvariant()
            .Replace('\u00F8', 'o')
            .Replace('\u0142', 'l')
            .Replace('\u0111', 'd')
            .Replace("\u00DF", "ss", StringComparison.Ordinal)
            .Replace("\u00E6", "ae", StringComparison.Ordinal)
            .Replace("\u0153", "oe", StringComparison.Ordinal)
            .Normalize(NormalizationForm.FormC);
    }
}
