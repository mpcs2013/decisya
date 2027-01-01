using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using NodaTime;

namespace Decisya.Modules.Ledger.Endpoints;

/// <summary>
/// The shape checks of a search body (issue #477, G2 "Validation order"; G3 M477-03), before any query: ids, dates,
/// payee, page size, cursor. Each failure is a <see cref="LedgerErrorCodes"/> value. It reads the body only, and
/// nothing here logs or echoes a value.
/// </summary>
internal static class TransactionSearchInput
{
    /// <summary>Returns <see langword="null"/> and the search when the body is valid, otherwise the code.</summary>
    public static string? Read(SearchTransactionsRequest body, out TransactionSearch search)
    {
        search = null!;

        if (!TransactionInput.TryReadOptionalId(body.AccountId, out var accountId)
            || !TransactionInput.TryReadChoice(body.CategoryId, body.SubcategoryId, out var categoryId, out var subcategoryId)
            || (body.Uncategorised && (body.CategoryId is not null || body.SubcategoryId is not null)))
        {
            return LedgerErrorCodes.BodyInvalid;
        }

        if (!TryReadOptionalDate(body.From, out var from) || !TryReadOptionalDate(body.To, out var to))
        {
            return LedgerErrorCodes.BodyInvalid;
        }

        if (from is { } first && to is { } last && first > last)
        {
            return LedgerErrorCodes.DateRangeInvalid;
        }

        if (!PayeeSearchText.TryCreate(body.Payee, out var payee))
        {
            return LedgerErrorCodes.PayeeFilterInvalid;
        }

        if (body.PageSize is not (TransactionPageSizes.Small or TransactionPageSizes.Default or TransactionPageSizes.Large))
        {
            return LedgerErrorCodes.PageSizeInvalid;
        }

        TransactionCursor? after = null;
        if (body.Cursor is not null)
        {
            if (!TransactionCursor.TryParse(body.Cursor, out var parsed))
            {
                return LedgerErrorCodes.CursorInvalid;
            }

            after = parsed;
        }

        var kind = body.Uncategorised ? CategoryFilterKind.Uncategorised
            : subcategoryId is not null ? CategoryFilterKind.Subcategory
            : categoryId is not null ? CategoryFilterKind.Category
            : CategoryFilterKind.Any;

        search = new TransactionSearch(accountId, payee, kind, categoryId, subcategoryId, from, to, body.PageSize, after);
        return null;
    }

    private static bool TryReadOptionalDate(string? text, out LocalDate? date)
    {
        date = null;
        if (text is null)
        {
            return true;
        }

        if (!AccountInput.TryReadDate(text, out var parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }
}
