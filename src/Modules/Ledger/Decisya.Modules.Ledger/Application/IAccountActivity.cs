using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The one seam between accounts and their transactions (issue #341, G2 "Balance"; issue #413 gave it its answer,
/// <see cref="TransactionActivity"/>). The request's instant is passed in, so one <c>now</c> serves a whole command.
/// </summary>
internal interface IAccountActivity
{
    /// <summary>
    /// The net of each account's counting transactions (live, dated on or after the account's opening date) and whether
    /// it holds a transaction (live, or pending with <paramref name="now"/> before its undo deadline). A missing key
    /// means <c>(0, false)</c>. One SQL statement per call, so a balance read is never torn.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, AccountActivitySummary>> SummarizeAsync(
        IReadOnlyCollection<Guid> accountIds, Instant now, CancellationToken cancellationToken);
}

/// <summary>An account's transactions in summary: their net in minor units, and whether there is at least one.</summary>
internal readonly record struct AccountActivitySummary(long NetMinor, bool HoldsTransaction);
