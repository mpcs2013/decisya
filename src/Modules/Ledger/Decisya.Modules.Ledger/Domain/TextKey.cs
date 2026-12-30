using System.Text;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The one fold for name keys (issues #460, #477): NFC, the invariant lowercase mapping, and U+0130 to U+0069 for
/// parity with pg_c_utf8. The same function as the database's <c>name_key</c> columns. Input must already be validated
/// (no lone surrogate, no noncharacter), or <see cref="string.Normalize(NormalizationForm)"/> throws.
/// </summary>
internal static class TextKey
{
    // pg_c_utf8 simple case mapping lowers U+0130 to U+0069; ToLowerInvariant keeps it.
    internal static string Fold(string validated) =>
        validated.Normalize(NormalizationForm.FormC).ToLowerInvariant().Replace('\u0130', 'i');
}
