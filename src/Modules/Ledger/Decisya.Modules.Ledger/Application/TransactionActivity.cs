using System.Collections.Frozen;
using Decisya.Modules.Ledger.Infrastructure;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The account summary over the module's own transactions (issue #413, G2 "Balance"), through the tenant filter. One
/// statement joins <c>transactions</c> to <c>accounts</c> for the opening date, keeps the rows that are live or pending
/// before their deadline, and groups by account: the net counts only live rows on or after the opening date, and every
/// group means the account holds a transaction. An expired deletion is in neither, by predicate, whether or not a write
/// has purged it yet.
/// </summary>
internal sealed class TransactionActivity(LedgerDbContext db) : IAccountActivity
{
    public async Task<IReadOnlyDictionary<Guid, AccountActivitySummary>> SummarizeAsync(
        IReadOnlyCollection<Guid> accountIds, Instant now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accountIds);

        if (accountIds.Count == 0)
        {
            return FrozenDictionary<Guid, AccountActivitySummary>.Empty;
        }

        var ids = accountIds.ToArray();

        var groups = await (
                from t in db.Transactions
                join a in db.Accounts on new { t.TenantId, t.AccountId } equals new { a.TenantId, AccountId = a.Id }
                where ids.Contains(t.AccountId) && (t.DeletedAt == null || t.UndoUntil > now)
                group new { t.AmountMinor, t.DeletedAt, t.OccurredOn, a.OpeningDate } by t.AccountId into g
                select new
                {
                    AccountId = g.Key,
                    NetMinor = g.Sum(x =>
                        x.DeletedAt == null && (x.OpeningDate == null || x.OccurredOn >= x.OpeningDate.Value)
                            ? x.AmountMinor
                            : 0L),
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var result = new Dictionary<Guid, AccountActivitySummary>(groups.Count);
        foreach (var group in groups)
        {
            result[group.AccountId] = new AccountActivitySummary(group.NetMinor, HoldsTransaction: true);
        }

        return result;
    }
}
