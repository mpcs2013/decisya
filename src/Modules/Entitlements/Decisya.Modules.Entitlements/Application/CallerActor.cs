using Decisya.SharedKernel.Tenancy;

namespace Decisya.Modules.Entitlements.Application;

/// <summary>
/// The actor check of the admin commands (issue #24, G2 D5; G3 G4-24-04). A command is audited
/// under the caller's resolved person id, so a command with no such person is refused, never
/// attributed to a placeholder.
/// </summary>
internal static class CallerActor
{
    /// <summary>
    /// <see langword="false"/> when <see cref="ICurrentCaller.PersonId"/> throws
    /// <see cref="InvalidOperationException"/> (the documented "no resolved person" contract) or
    /// is uninitialized. No other exception is swallowed.
    /// </summary>
    public static bool IsKnown(ICurrentCaller caller)
    {
        try
        {
            return caller.PersonId.IsInitialized;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
