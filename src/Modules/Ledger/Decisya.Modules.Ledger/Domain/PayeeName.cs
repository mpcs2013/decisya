using System.Globalization;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// A payee's name (issue #413, G1 Q1 B). Trimmed (Unicode whitespace), then 1 to <see cref="MaxLength"/> Unicode
/// scalar values. A lone surrogate or a control character is refused, because Postgres cannot store invalid UTF-16
/// or <c>\0</c>. Otherwise the name is kept exactly as typed: no case change, no normalisation (<c>ACME</c> and
/// <c>acme</c> are two payees).
/// </summary>
internal readonly record struct PayeeName
{
    /// <summary>The most Unicode scalar values a payee name holds.</summary>
    internal const int MaxLength = 80;

    private PayeeName(string value)
    {
        Value = value;
    }

    /// <summary>The trimmed name. Null only for <c>default(PayeeName)</c>, which no factory returns.</summary>
    internal string Value { get; }

    /// <summary>Validates <paramref name="raw"/> and returns the trimmed name.</summary>
    internal static bool TryCreate(string? raw, out PayeeName name)
    {
        name = default;
        if (raw is null)
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxLength * 2)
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
            else if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Control)
            {
                return false;
            }

            scalars++;
            if (scalars > MaxLength)
            {
                return false;
            }
        }

        name = new PayeeName(trimmed);
        return true;
    }
}
