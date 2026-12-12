namespace Decisya.SharedKernel.Identity;

/// <summary>
/// Raised when a <see cref="Guid"/> cannot be wrapped as a <see cref="PersonId"/>. The message is fixed
/// and never carries the offending input (ADR-0028; the same rule as <c>TenantIdFormatException</c>).
/// </summary>
public sealed class PersonIdFormatException : FormatException
{
    private const string FixedMessage = "The supplied value is not a valid person identifier.";

    /// <summary>Creates the exception with its fixed, input-free message.</summary>
    public PersonIdFormatException()
        : base(FixedMessage)
    {
    }
}
