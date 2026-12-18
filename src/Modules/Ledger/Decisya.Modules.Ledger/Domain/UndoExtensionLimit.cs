namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// How many times a pending deletion's undo window may be extended (issue #413, G2 Q-4 A). Pure: no clock and no
/// configuration; the Api owns the setting <c>Ledger:UndoMaxExtensions</c> and passes the value in. The longest life
/// of a pending deletion is 60 s x (1 + <see cref="MaxExtensions"/>).
/// </summary>
internal sealed class UndoExtensionLimit
{
    internal const int DefaultExtensions = 10;
    internal const int MinExtensions = 10;
    internal const int MaxExtensionsBound = 20;

    private UndoExtensionLimit(int maxExtensions)
    {
        MaxExtensions = maxExtensions;
    }

    /// <summary>The extensions one deletion may use.</summary>
    public int MaxExtensions { get; }

    /// <exception cref="ArgumentOutOfRangeException">Outside [<see cref="MinExtensions"/>, <see cref="MaxExtensionsBound"/>]; fixed message, no value.</exception>
    public static UndoExtensionLimit Create(int maxExtensions)
    {
        if (maxExtensions is < MinExtensions or > MaxExtensionsBound)
        {
            throw new ArgumentOutOfRangeException(nameof(maxExtensions), "The undo extension limit is outside its bounds.");
        }

        return new UndoExtensionLimit(maxExtensions);
    }

    /// <summary>The extensions still available after <paramref name="used"/>; never below zero.</summary>
    public int Left(int used) => Math.Max(0, MaxExtensions - used);
}
