namespace Decisya.Modules.Ledger.Domain;

/// <summary>The state of the space's one-time starter set offer (issue #460, A13; accept and decline: issue #462).</summary>
internal enum StarterOffer
{
    Pending = 1,
    Accepted = 2,
    Declined = 3,
    Withdrawn = 4,
}
