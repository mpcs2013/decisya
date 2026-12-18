using System.Diagnostics.CodeAnalysis;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Wolverine;

namespace Decisya.Api.Messaging;

/// <summary>
/// The two facts an envelope carries for Decisya (ADR-0024 points 3 and 4): the tenant, as the
/// exact canonical text, in Wolverine's <c>Envelope.TenantId</c>, and the originating caller id in
/// the <see cref="CallerIdHeader"/> header. The send side writes them
/// (<see cref="EnvelopeTenantStamp"/>) and the receive side reads them
/// (<see cref="EnvelopeTenantMiddleware"/>), both through this type so the two ends can never
/// disagree about the shape.
/// </summary>
/// <remarks>
/// Message records carry no tenant property for routing: the envelope carries the tenant, and a
/// handler reads the tenant only from <see cref="ICurrentTenant"/>, never from a member of the
/// message (G3 S-02). A <see cref="TenantId"/> member that a message does carry is either a
/// constructor parameter or <see langword="required"/>, so a payload without it fails to
/// deserialize instead of producing <c>default(TenantId)</c>.
/// </remarks>
internal static class EnvelopeFacts
{
    /// <summary>The header that carries the originating caller id. It attributes work, never authorizes it.</summary>
    internal const string CallerIdHeader = "decisya-caller-id";

    /// <summary>
    /// The exact canonical tenant text or nothing. <see cref="TenantId.TryParse(ReadOnlySpan{char}, out TenantId)"/>
    /// alone trims whitespace and accepts upper-case hex, so the parsed value must also format back
    /// to the input, ordinally (ADR-0024 point 3).
    /// </summary>
    internal static bool TryReadTenant(string? text, out TenantId tenant, [NotNullWhen(false)] out EnvelopeRefusalReason? reason)
    {
        tenant = default;
        reason = null;

        if (string.IsNullOrEmpty(text))
        {
            reason = EnvelopeRefusalReason.Missing;
            return false;
        }

        if (!TenantId.TryParse(text.AsSpan(), out var parsed) || !string.Equals(parsed.ToString(), text, StringComparison.Ordinal))
        {
            reason = EnvelopeRefusalReason.Malformed;
            return false;
        }

        tenant = parsed;
        return true;
    }

    /// <summary>
    /// True only when the caller-id header exists, is non-null and is the canonical person id.
    /// <see cref="PersonId.TryParse(ReadOnlySpan{char}, out PersonId)"/> already demands exactly 36
    /// characters, the lower-case "D" form, not <see cref="Guid.Empty"/>, an ordinal round trip and
    /// no trimming (ADR-0028 decision 8).
    /// </summary>
    internal static bool TryReadCaller(Envelope envelope, out PersonId person)
    {
        person = default;
        return envelope.Headers is { } headers
            && headers.TryGetValue(CallerIdHeader, out var value)
            && value is not null
            && PersonId.TryParse(value.AsSpan(), out person);
    }
}
