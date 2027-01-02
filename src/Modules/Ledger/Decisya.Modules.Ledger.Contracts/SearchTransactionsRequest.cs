using Decisya.SharedKernel.Observability;

namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// <c>POST /api/ledger/transactions/search</c> (issue #477). Every member is optional; <c>{}</c> is the first page of the
/// whole list. Filters combine with AND. No member names a tenant, person or sort order; an unknown member is refused.
/// Filter values are personal data: never logged, traced or echoed (NFR-107).
/// </summary>
/// <param name="AccountId">One account of the space, canonical uuid text. Absent or null: every account.</param>
/// <param name="Payee">Part of a payee's name, matched ignoring case, Unicode form, accents (U+0300 to U+036F) and the letters ø ł đ ß æ œ. Blank after trimming: no payee filter.</param>
/// <param name="CategoryId">A category, canonical uuid text: its own transactions and those of its sub-categories.</param>
/// <param name="SubcategoryId">A sub-category of <paramref name="CategoryId"/>; needs it.</param>
/// <param name="Uncategorised">True: ordinary transactions with no category. Excludes <paramref name="CategoryId"/> and <paramref name="SubcategoryId"/>.</param>
/// <param name="From">First date, ISO <c>yyyy-MM-dd</c>, inclusive.</param>
/// <param name="To">Last date, ISO <c>yyyy-MM-dd</c>, inclusive; not before <paramref name="From"/>.</param>
/// <param name="PageSize">One of <see cref="TransactionPageSizes"/>.</param>
/// <param name="Cursor">The previous page's <c>nextCursor</c>; absent or null for the first page.</param>
public sealed record SearchTransactionsRequest(
    [property: Sensitive] string? AccountId = null,
    [property: Sensitive] string? Payee = null,
    [property: Sensitive] string? CategoryId = null,
    [property: Sensitive] string? SubcategoryId = null,
    bool Uncategorised = false,
    [property: Sensitive] string? From = null,
    [property: Sensitive] string? To = null,
    int PageSize = TransactionPageSizes.Default,
    [property: Sensitive] string? Cursor = null);
