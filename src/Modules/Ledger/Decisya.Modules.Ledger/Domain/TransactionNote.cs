using System.Globalization;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// A transaction's note (issue #413, G1 A6). Trimmed; empty after trimming means "no note" (<see cref="Value"/> is
/// <see langword="null"/>). Otherwise 1 to <see cref="MaxLength"/> Unicode scalar values, no lone surrogate and no
/// control character except U+000A and U+000D (line breaks are allowed).
/// </summary>
internal readonly record struct TransactionNote
{
    /// <summary>The most Unicode scalar values a note holds.</summary>
    internal const int MaxLength = 500;

    private TransactionNote(string? value)
    {
        Value = value;
    }

    /// <summary>The trimmed note, or <see langword="null"/> for no note.</summary>
    internal string? Value { get; }

    /// <summary>The note that says nothing.</summary>
    internal static TransactionNote None => default;

    /// <summary>Validates <paramref name="raw"/> (null or blank is a valid "no note") and returns the trimmed note.</summary>
    internal static bool TryCreate(string? raw, out TransactionNote note)
    {
        note = default;
        if (raw is null)
        {
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (trimmed.Length > MaxLength * 2)
        {
            return false;
        }

        var scalars = 0;
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= trimmed.Length || !char.IsLowSurrogate(trimmed[i + 1]))
                {
                    return false;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c))
            {
                return false;
            }
            else if (c is not ('\n' or '\r') && CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Control)
            {
                return false;
            }

            scalars++;
            if (scalars > MaxLength)
            {
                return false;
            }
        }

        note = new TransactionNote(trimmed);
        return true;
    }
}
