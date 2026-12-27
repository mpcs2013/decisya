using System.Globalization;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The order of both levels (issue #460, G1 D9; G2 D10): invariant culture ignoring case, then the ordinal name, then
/// the id. Stable and locale-neutral.
/// </summary>
internal static class CategoryOrder
{
    private static readonly StringComparer IgnoreCase =
        StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase);

    public static int Compare(string nameA, Guid idA, string nameB, Guid idB)
    {
        var result = IgnoreCase.Compare(nameA, nameB);
        if (result == 0)
        {
            result = string.CompareOrdinal(nameA, nameB);
        }

        return result != 0 ? result : idA.CompareTo(idB);
    }
}
