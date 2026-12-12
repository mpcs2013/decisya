namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// The answer to a delete and to an undo extension (issue #413). <see cref="UndoUntil"/> is a UTC instant,
/// <c>uuuu-MM-ddTHH:mm:ss.fffZ</c> (truncated to milliseconds). <see cref="UndoRemainingMilliseconds"/> is
/// <see cref="UndoUntil"/> minus the server's now of the same request, so the screen counts down without a browser
/// clock. <see cref="ExtensionsLeft"/> is the server setting <c>Ledger:UndoMaxExtensions</c> minus the extensions
/// used, never below 0.
/// </summary>
public sealed record TransactionDeletionDto(
    Guid TransactionId,
    string UndoUntil,
    long UndoRemainingMilliseconds,
    int ExtensionsLeft);
