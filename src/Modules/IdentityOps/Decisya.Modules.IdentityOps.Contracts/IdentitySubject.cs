using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.IdentityOps.Contracts;

/// <summary>
/// The identity service's validated <c>sub</c> as the one input of <see cref="IPersonResolver"/>
/// (ADR-0028). It exists so the raw string is not passed around: <see cref="ToString"/> is always
/// <c>***</c>, there is no <c>TryParse</c> and no <c>IParsable</c> (so it can never be model-bound), and
/// <see cref="Value"/> is read only inside <c>Decisya.Modules.IdentityOps</c> (rule R-P02).
/// </summary>
[Sensitive]
public readonly struct IdentitySubject : IEquatable<IdentitySubject>
{
    private const int MaxLength = 255;

    private readonly string? _value;

    private IdentitySubject(string value)
    {
        _value = value;
    }

    /// <summary>
    /// The subject text. Throws <see cref="InvalidOperationException"/> for <c>default(IdentitySubject)</c>.
    /// Read only inside <c>Decisya.Modules.IdentityOps</c> (rule R-P02).
    /// </summary>
    [Sensitive]
    public string Value => _value
        ?? throw new InvalidOperationException("This IdentitySubject was never created via IdentitySubject.TryCreate.");

    /// <summary>
    /// Wraps an already-validated <c>sub</c>: 1 to 255 characters, no control character, and no leading or
    /// trailing whitespace. Anything else gives <see langword="false"/>.
    /// </summary>
    public static bool TryCreate(string? validatedSub, out IdentitySubject subject)
    {
        subject = default;

        if (validatedSub is null || validatedSub.Length is < 1 or > MaxLength)
        {
            return false;
        }

        if (char.IsWhiteSpace(validatedSub[0]) || char.IsWhiteSpace(validatedSub[^1]))
        {
            return false;
        }

        foreach (var c in validatedSub)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        subject = new IdentitySubject(validatedSub);
        return true;
    }

    /// <summary>Always <c>***</c>.</summary>
    public override string ToString() => "***";

    /// <summary>Ordinal equality on the subject text.</summary>
    public bool Equals(IdentitySubject other) => string.Equals(_value, other._value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is IdentitySubject other && Equals(other);

    public override int GetHashCode() => _value is null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

    public static bool operator ==(IdentitySubject left, IdentitySubject right) => left.Equals(right);

    public static bool operator !=(IdentitySubject left, IdentitySubject right) => !left.Equals(right);
}
