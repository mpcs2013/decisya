namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The one predicate of the starter offer (issue #462, G2): it is open while it is unanswered and the space holds no
/// category. A missing category book row (<see langword="null"/>) means pending.
/// </summary>
internal static class StarterOfferRule
{
    internal static bool IsOpen(StarterOffer? stored, int categoriesHeld) =>
        (stored ?? StarterOffer.Pending) == StarterOffer.Pending && categoriesHeld == 0;
}
