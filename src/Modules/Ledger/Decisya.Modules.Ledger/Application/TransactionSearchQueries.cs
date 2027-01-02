using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>How a search ended.</summary>
internal enum TransactionSearchOutcome
{
    Succeeded = 1,
    NotFound = 2,
    Forbidden = 3,
}

/// <summary>The outcome of a search; <see cref="Page"/> is set exactly when it succeeded.</summary>
internal sealed record TransactionSearchResult(TransactionSearchOutcome Outcome, TransactionSearchPageDto? Page);

/// <summary>One line as it comes back from the database, with the count of all matching rows.</summary>
internal sealed record TransactionSearchRow(
    Guid Id,
    Guid AccountId,
    LocalDate OccurredOn,
    long AmountMinor,
    Currency Currency,
    string? Payee,
    TransactionKind Kind,
    Guid? CategoryId,
    Guid? SubcategoryId,
    Instant CreatedAt,
    int Count);

/// <summary>
/// The space's transaction list with filters (issue #477). It only reads: no write, purge, audit record or explicit
/// transaction. Every <c>DbSet</c> goes through <see cref="LedgerDbContext"/>'s tenant filter. The page and the count
/// come from one SQL statement, which is one snapshot at READ COMMITTED. Every filter value is a bound parameter.
/// </summary>
internal sealed class TransactionSearchQueries(
    LedgerDbContext db,
    ICurrentTenant tenant,
    ILogger<TransactionSearchQueries> logger)
{
    /// <summary>
    /// One page of the space's live transactions that match <paramref name="search"/>, newest first.
    /// <see cref="TransactionSearchOutcome.NotFound"/> when a given account, category or sub-category id is missing,
    /// deleted or another space's, or the sub-category is not under the category.
    /// </summary>
    public async Task<TransactionSearchResult> SearchAsync(TransactionSearch search, CancellationToken cancellationToken)
    {
        const string operation = LedgerTelemetry.OperationTransactionSearch;

        using var span = LedgerTelemetry.StartSpan("Ledger.SearchTransactions", tenant);

        try
        {
            if (tenant.Resolution.Kind != TenantResolutionKind.Tenant)
            {
                LedgerWriteReport.Refused(logger, span, operation, LedgerTelemetry.ReasonForbidden);
                return new TransactionSearchResult(TransactionSearchOutcome.Forbidden, null);
            }

            // The count and the page are built from this one query.
            var matching = Matching(search);
            var page = matching;

            if (search.After is { } after)
            {
                var afterDate = after.OccurredOn;
                var afterCreated = after.CreatedAt;
                var afterId = after.Id;

                // The leading bound on the date is redundant: it gives the index a range to start from.
                page = page.Where(t => t.OccurredOn <= afterDate
                    && (t.OccurredOn < afterDate
                        || (t.OccurredOn == afterDate
                            && (t.CreatedAt < afterCreated
                                || (t.CreatedAt == afterCreated && t.Id.CompareTo(afterId) < 0)))));
            }

            var take = search.PageSize + 1;

            var rows = await page
                .OrderByDescending(t => t.OccurredOn)
                .ThenByDescending(t => t.CreatedAt)
                .ThenByDescending(t => t.Id)
                .Take(take)
                .Select(t => new TransactionSearchRow(
                    t.Id,
                    t.AccountId,
                    t.OccurredOn,
                    t.AmountMinor,
                    t.Currency,
                    db.Payees.Where(p => p.Id == t.PayeeId).Select(p => (string?)p.Name).FirstOrDefault(),
                    t.Kind,
                    t.CategoryId
                        ?? db.Subcategories.Where(s => s.Id == t.SubcategoryId).Select(s => (Guid?)s.CategoryId).FirstOrDefault(),
                    t.SubcategoryId,
                    t.CreatedAt,
                    matching.Count()))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            int count;
            if (rows.Count > 0)
            {
                // A row proves every given id: it references them, in the same snapshot.
                count = rows[0].Count;
            }
            else
            {
                if (!await FiltersExistAsync(search, cancellationToken).ConfigureAwait(false))
                {
                    LedgerWriteReport.Refused(logger, span, operation, LedgerTelemetry.ReasonNotFound);
                    return new TransactionSearchResult(TransactionSearchOutcome.NotFound, null);
                }

                count = search.After is null ? 0 : await matching.CountAsync(cancellationToken).ConfigureAwait(false);
            }

            var hasNext = rows.Count > search.PageSize;
            if (hasNext)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            var items = new List<TransactionSearchItemDto>(rows.Count);
            foreach (var row in rows)
            {
                items.Add(TransactionMapper.ToSearchItem(row));
            }

            var nextCursor = hasNext
                ? new TransactionCursor(rows[^1].OccurredOn, rows[^1].CreatedAt, rows[^1].Id).Encode()
                : null;

            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(operation, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);

            return new TransactionSearchResult(
                TransactionSearchOutcome.Succeeded,
                new TransactionSearchPageDto(items, count, search.PageSize, nextCursor));
        }
        catch (Exception)
        {
            LedgerWriteReport.Failed(span, operation);
            throw;
        }
    }

    /// <summary>The live rows of the space that match the filters, without the cursor, the order or the page size.</summary>
    private IQueryable<LedgerTransaction> Matching(TransactionSearch search)
    {
        var matching = db.Transactions.AsNoTracking().Where(t => t.DeletedAt == null);

        if (search.AccountId is { } account)
        {
            matching = matching.Where(t => t.AccountId == account);
        }

        if (search.From is { } fromDate)
        {
            matching = matching.Where(t => t.OccurredOn >= fromDate);
        }

        if (search.To is { } toDate)
        {
            matching = matching.Where(t => t.OccurredOn <= toDate);
        }

        if (search.Payee is { } payee)
        {
            if (payee.MatchesNothing)
            {
                // Rule A1 (issue #478): Contains("") would match every payee.
                matching = matching.Where(t => false);
            }
            else
            {
                // A literal substring: string.Contains, never a pattern of the caller's.
                var key = payee.Key;
                matching = matching.Where(t => t.PayeeId != null
                    && db.Payees.Where(p => p.SearchKey.Contains(key)).Select(p => p.Id).Contains(t.PayeeId.Value));
            }
        }

        switch (search.CategoryKind)
        {
            case CategoryFilterKind.Any:
                break;

            case CategoryFilterKind.Uncategorised:
                matching = matching.Where(t =>
                    t.Kind == TransactionKind.Ordinary && t.CategoryId == null && t.SubcategoryId == null);
                break;

            case CategoryFilterKind.Category:
                var category = search.CategoryId!.Value;
                matching = matching.Where(t => t.CategoryId == category
                    || db.Subcategories.Where(s => s.CategoryId == category).Select(s => (Guid?)s.Id).Contains(t.SubcategoryId));
                break;

            case CategoryFilterKind.Subcategory:
                var parent = search.CategoryId!.Value;
                var subcategory = search.SubcategoryId!.Value;
                matching = matching.Where(t => t.SubcategoryId == subcategory
                    && db.Subcategories.Any(s => s.Id == subcategory && s.CategoryId == parent));
                break;

            default:
                throw new InvalidOperationException("The category filter is undefined.");
        }

        return matching;
    }

    /// <summary>Whether every id the search names is the space's, and the sub-category is under the category.</summary>
    private async Task<bool> FiltersExistAsync(TransactionSearch search, CancellationToken cancellationToken)
    {
        if (search.AccountId is { } account
            && !await db.Accounts.AnyAsync(a => a.Id == account, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        if (search.CategoryId is { } category
            && !await db.Categories.AnyAsync(c => c.Id == category, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        if (search.SubcategoryId is { } subcategory)
        {
            var parent = search.CategoryId;
            return await db.Subcategories
                .AnyAsync(s => s.Id == subcategory && s.CategoryId == parent, cancellationToken)
                .ConfigureAwait(false);
        }

        return true;
    }
}
