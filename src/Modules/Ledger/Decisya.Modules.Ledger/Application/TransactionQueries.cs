using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.Modules.Tenancy.Contracts;
using Decisya.SharedKernel.Identity;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>One register row as it comes back from the database.</summary>
internal sealed record TransactionRow(
    Guid Id,
    Guid AccountId,
    LocalDate OccurredOn,
    long AmountMinor,
    string? Payee,
    string? Note,
    PersonId CreatedBy,
    PersonId LastEditedBy,
    long Version,
    Instant CreatedAt,
    TransactionKind Kind,
    Guid? CategoryId,
    Guid? SubcategoryId);

/// <summary>
/// The two transaction reads (issue #413, G2 "TransactionQueries"): one live transaction, and one account's register
/// with keyset pagination. Both go through <see cref="LedgerDbContext"/>'s tenant filter, so another space's id is as
/// invisible as a missing one, and a pending or expired deletion is as invisible as both. No explicit transaction: the
/// register's page, its balances and the current balance come from one SQL statement, which is one snapshot at READ
/// COMMITTED. Reads never purge.
/// </summary>
internal sealed class TransactionQueries(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ICurrentCaller caller,
    ITenantMemberSet memberSet,
    ILogger<TransactionQueries> logger)
{
    /// <summary>The live transaction, or <see langword="null"/> when it is missing, pending, purged or another space's (the four cannot be told apart).</summary>
    public async Task<TransactionDto?> GetAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        using var span = LedgerTelemetry.StartSpan("Ledger.GetTransaction", tenant);

        try
        {
            var found = await db.Transactions
                .AsNoTracking()
                .Where(t => t.Id == transactionId && t.DeletedAt == null)
                .Select(t => new
                {
                    Transaction = t,
                    Payee = db.Payees.Where(p => p.Id == t.PayeeId).Select(p => (string?)p.Name).FirstOrDefault(),

                    // Issue #460: the effective category, COALESCE over the sub-category's current parent.
                    CategoryId = t.CategoryId
                        ?? db.Subcategories.Where(s => s.Id == t.SubcategoryId).Select(s => (Guid?)s.CategoryId).FirstOrDefault(),
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (found is null)
            {
                LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultRefused);
                LedgerTelemetry.Record(LedgerTelemetry.OperationTransactionGet, LedgerTelemetry.ResultRefused, LedgerTelemetry.ReasonNotFound);
                LedgerLog.Refused(logger, LedgerTelemetry.OperationTransactionGet, LedgerTelemetry.ResultRefused, LedgerTelemetry.ReasonNotFound);
                return null;
            }

            var members = await memberSet.GetCurrentAsync(cancellationToken).ConfigureAwait(false);

            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(LedgerTelemetry.OperationTransactionGet, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);

            return TransactionMapper.ToDto(found.Transaction, found.Payee, found.CategoryId, caller.PersonId, members);
        }
        catch (Exception)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultError);
            LedgerTelemetry.Record(LedgerTelemetry.OperationTransactionGet, LedgerTelemetry.ResultError, LedgerTelemetry.ReasonNone);
            throw;
        }
    }

    /// <summary>
    /// One page of the account's register, newest first, or <see langword="null"/> when the account is missing or another
    /// space's. <paramref name="pageSize"/> is already one of <see cref="TransactionPageSizes"/>; <paramref name="after"/> is
    /// the previous page's last item, or null for the first page.
    /// </summary>
    public async Task<TransactionPageDto?> ListAsync(
        Guid accountId, int pageSize, TransactionCursor? after, CancellationToken cancellationToken)
    {
        using var span = LedgerTelemetry.StartSpan("Ledger.ListAccountTransactions", tenant);

        try
        {
            // Read before the statement: it carries no balance, so the snapshot rule is not affected.
            var members = await memberSet.GetCurrentAsync(cancellationToken).ConfigureAwait(false);

            var hasAfter = after is not null;
            var afterDate = after?.OccurredOn ?? default;
            var afterCreated = after?.CreatedAt ?? default;
            var afterId = after?.Id ?? Guid.Empty;
            var take = pageSize + 1;

            // One statement, one snapshot: the anchor, the three sums over the account's live rows and the page itself.
            var result = await db.Accounts
                .AsNoTracking()
                .Where(a => a.Id == accountId)
                .Select(a => new
                {
                    a.OpeningBalanceMinor,
                    a.OpeningDate,
                    a.Currency,
                    CountingNet = db.Transactions
                        .Where(t => t.AccountId == a.Id && t.DeletedAt == null
                            && (a.OpeningDate == null || t.OccurredOn >= a.OpeningDate.Value))
                        .Sum(t => t.AmountMinor),
                    CountingNewer = db.Transactions
                        .Where(t => t.AccountId == a.Id && t.DeletedAt == null && hasAfter
                            && (a.OpeningDate == null || t.OccurredOn >= a.OpeningDate.Value)
                            && !(t.OccurredOn < afterDate
                                || (t.OccurredOn == afterDate
                                    && (t.CreatedAt < afterCreated
                                        || (t.CreatedAt == afterCreated && t.Id.CompareTo(afterId) < 0)))))
                        .Sum(t => t.AmountMinor),
                    HistoryNewer = db.Transactions
                        .Where(t => t.AccountId == a.Id && t.DeletedAt == null && hasAfter
                            && a.OpeningDate != null && t.OccurredOn < a.OpeningDate.Value
                            && !(t.OccurredOn < afterDate
                                || (t.OccurredOn == afterDate
                                    && (t.CreatedAt < afterCreated
                                        || (t.CreatedAt == afterCreated && t.Id.CompareTo(afterId) < 0)))))
                        .Sum(t => t.AmountMinor),
                    Rows = db.Transactions
                        .Where(t => t.AccountId == a.Id && t.DeletedAt == null
                            && (!hasAfter
                                || t.OccurredOn < afterDate
                                || (t.OccurredOn == afterDate
                                    && (t.CreatedAt < afterCreated
                                        || (t.CreatedAt == afterCreated && t.Id.CompareTo(afterId) < 0)))))
                        .OrderByDescending(t => t.OccurredOn)
                        .ThenByDescending(t => t.CreatedAt)
                        .ThenByDescending(t => t.Id)
                        .Take(take)
                        .Select(t => new
                        {
                            t.Id,
                            t.AccountId,
                            t.OccurredOn,
                            t.AmountMinor,
                            Payee = db.Payees.Where(p => p.Id == t.PayeeId).Select(p => (string?)p.Name).FirstOrDefault(),
                            t.Note,
                            t.CreatedBy,
                            t.LastEditedBy,
                            t.Version,
                            t.CreatedAt,
                            t.Kind,
                            CategoryId = t.CategoryId
                                ?? db.Subcategories.Where(s => s.Id == t.SubcategoryId).Select(s => (Guid?)s.CategoryId).FirstOrDefault(),
                            t.SubcategoryId,
                        })
                        .ToList(),
                })
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (result is null)
            {
                LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultRefused);
                LedgerTelemetry.Record(LedgerTelemetry.OperationTransactionList, LedgerTelemetry.ResultRefused, LedgerTelemetry.ReasonNotFound);
                LedgerLog.Refused(logger, LedgerTelemetry.OperationTransactionList, LedgerTelemetry.ResultRefused, LedgerTelemetry.ReasonNotFound);
                return null;
            }

            var rows = new List<TransactionRow>(result.Rows.Count);
            foreach (var row in result.Rows)
            {
                rows.Add(new TransactionRow(
                    row.Id, row.AccountId, row.OccurredOn, row.AmountMinor, row.Payee, row.Note,
                    row.CreatedBy, row.LastEditedBy, row.Version, row.CreatedAt, row.Kind, row.CategoryId, row.SubcategoryId));
            }

            var hasNext = rows.Count > pageSize;
            if (hasNext)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            var forBalances = new List<(LocalDate OccurredOn, long AmountMinor)>(rows.Count);
            foreach (var row in rows)
            {
                forBalances.Add((row.OccurredOn, row.AmountMinor));
            }

            var balances = BalancePath.ForPage(
                result.OpeningBalanceMinor, result.OpeningDate, result.CountingNet, result.CountingNewer, result.HistoryNewer, forBalances);

            var viewer = caller.PersonId;
            var items = new List<TransactionListItemDto>(rows.Count);
            for (var i = 0; i < rows.Count; i++)
            {
                items.Add(TransactionMapper.ToListItem(rows[i], result.Currency, balances[i], viewer, members));
            }

            var nextCursor = hasNext
                ? new TransactionCursor(rows[^1].OccurredOn, rows[^1].CreatedAt, rows[^1].Id).Encode()
                : null;

            var balance = TransactionMapper.MoneyOf(checked(result.OpeningBalanceMinor + result.CountingNet), result.Currency);

            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(LedgerTelemetry.OperationTransactionList, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);

            return new TransactionPageDto(items, balance, pageSize, nextCursor);
        }
        catch (Exception)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultError);
            LedgerTelemetry.Record(LedgerTelemetry.OperationTransactionList, LedgerTelemetry.ResultError, LedgerTelemetry.ReasonNone);
            throw;
        }
    }
}
