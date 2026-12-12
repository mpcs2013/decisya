using System.Text.Json.Serialization;
using Decisya.SharedKernel.Observability;

namespace Decisya.SharedKernel.Identity;

/// <summary>
/// The pseudonymous internal identifier of a person (ADR-0028). It is not the identity service's
/// <c>sub</c>, and it carries no email, name or other personal value. Immutable value type; an initialized
/// instance comes only from <see cref="New"/> (IdentityOps alone, rule R-P01), <see cref="From(Guid)"/> or
/// <see cref="TryParse(ReadOnlySpan{char}, out PersonId)"/>. <c>default(PersonId)</c> is an uninitialized
/// placeholder that every factory and the JSON converter reject.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="ToString"/> is always <c>***</c>, so logging a whole value is masked. The two readers of the
/// underlying value (<see cref="Value"/> and <see cref="ToCanonicalString"/>) are pinned by rule R-P24 to
/// <c>PersonId</c>, its JSON converter and its value converter.
/// </para>
/// <para>
/// There is deliberately no <c>TryParse(string, out PersonId)</c> overload and no <c>IParsable</c>: that shape
/// is the model-binding convention of ASP.NET Core, and a person id never comes from a route, query string or
/// header (the same reason <c>TenantId</c> has none).
/// </para>
/// </remarks>
[Sensitive]
[JsonConverter(typeof(PersonIdJsonConverter))]
public readonly struct PersonId : IEquatable<PersonId>
{
    private const int CanonicalLength = 36;

    private readonly Guid _value;

    private PersonId(Guid value)
    {
        _value = value;
    }

    /// <summary>
    /// The underlying <see cref="Guid"/>. Throws <see cref="InvalidOperationException"/> when
    /// <see cref="IsInitialized"/> is <see langword="false"/>.
    /// </summary>
    public Guid Value => IsInitialized
        ? _value
        : throw new InvalidOperationException(
            "This PersonId was never initialised via PersonId.New, PersonId.From or PersonId.TryParse; use default(PersonId) only as a placeholder, never as a value.");

    /// <summary><see langword="false"/> only for <c>default(PersonId)</c>.</summary>
    public bool IsInitialized => _value != Guid.Empty;

    /// <summary>
    /// Mints a fresh person id as a random (version 4) GUID, so the value carries no timestamp. Only
    /// <c>Decisya.Modules.IdentityOps</c> calls it (rule R-P01).
    /// </summary>
    public static PersonId New() => new(Guid.NewGuid());

    /// <summary>Wraps an already-known <see cref="Guid"/>.</summary>
    /// <exception cref="PersonIdFormatException"><paramref name="value"/> is <see cref="Guid.Empty"/>.</exception>
    public static PersonId From(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new PersonIdFormatException();
        }

        return new PersonId(value);
    }

    /// <summary>
    /// Parses the canonical text only: exactly 36 characters, lower-case hexadecimal, hyphens at indexes 8, 13,
    /// 18 and 23, not the all-zero GUID, and no trimming. Two different strings can therefore never name the
    /// same person.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<char> value, out PersonId personId)
    {
        personId = default;

        if (value.Length != CanonicalLength || !HasCanonicalShape(value))
        {
            return false;
        }

        if (!Guid.TryParseExact(value, "D", out var parsed) || parsed == Guid.Empty)
        {
            return false;
        }

        personId = new PersonId(parsed);
        return true;
    }

    private static bool HasCanonicalShape(ReadOnlySpan<char> value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (i is 8 or 13 or 18 or 23)
            {
                if (value[i] != '-')
                {
                    return false;
                }
            }
            else if (!(char.IsAsciiDigit(value[i]) || value[i] is >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The canonical lower-case hyphenated text. Throws when <see cref="IsInitialized"/> is
    /// <see langword="false"/>. Pinned reader (rule R-P24).
    /// </summary>
    public string ToCanonicalString() => Value.ToString("D");

    /// <summary>Always <c>***</c>: a person id is never rendered by accident.</summary>
    public override string ToString() => "***";

    /// <summary>Value-based equality on the underlying <see cref="Guid"/>.</summary>
    public bool Equals(PersonId other) => _value.Equals(other._value);

    public override bool Equals(object? obj) => obj is PersonId other && Equals(other);

    public override int GetHashCode() => _value.GetHashCode();

    public static bool operator ==(PersonId left, PersonId right) => left.Equals(right);

    public static bool operator !=(PersonId left, PersonId right) => !left.Equals(right);
}
