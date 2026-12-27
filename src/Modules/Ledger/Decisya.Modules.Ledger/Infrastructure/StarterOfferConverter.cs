using Decisya.Modules.Ledger.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Decisya.Modules.Ledger.Infrastructure;

/// <summary>Stores a <see cref="StarterOffer"/> as a stable code, never the enum name (issue #460). An undefined value throws.</summary>
internal sealed class StarterOfferConverter : ValueConverter<StarterOffer, string>
{
    internal const string Pending = "pending";
    internal const string Accepted = "accepted";
    internal const string Declined = "declined";
    internal const string Withdrawn = "withdrawn";

    public StarterOfferConverter()
        : base(offer => ToCode(offer), code => FromCode(code))
    {
    }

    internal static string ToCode(StarterOffer offer) => offer switch
    {
        StarterOffer.Pending => Pending,
        StarterOffer.Accepted => Accepted,
        StarterOffer.Declined => Declined,
        StarterOffer.Withdrawn => Withdrawn,
        _ => throw new ArgumentOutOfRangeException(nameof(offer), "The starter offer state is not defined."),
    };

    internal static StarterOffer FromCode(string code) => code switch
    {
        Pending => StarterOffer.Pending,
        Accepted => StarterOffer.Accepted,
        Declined => StarterOffer.Declined,
        Withdrawn => StarterOffer.Withdrawn,
        _ => throw new InvalidOperationException("The stored starter offer state is not recognised."),
    };
}
