using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using NodaTime;

namespace Decisya.Modules.Ledger.Endpoints;

/// <summary>
/// The shape checks of a transaction request, after parsing and before any database access (issue #413, G2 "Validation
/// order at the endpoint"; G3 M413-05 (a)). Each returns a <see cref="LedgerErrorCodes"/> value, or
/// <see langword="null"/> when the input is valid. The date's range needs today and is the handler's first step; the
/// currency's match with the account needs the account and is the handler's check under the lock. Nothing here logs or
/// echoes a value.
/// </summary>
internal static class TransactionInput
{
    private const int MaxVersionDigits = 16;

    /// <summary>A validated transaction body.</summary>
    internal readonly record struct Fields(
        Guid AccountId, LocalDate Date, TransactionDirection Direction, Money Amount, PayeeName Payee, TransactionNote Note);

    /// <summary>
    /// The order: account id (body_invalid), direction, currency, amount range, date shape, payee, note.
    /// </summary>
    public static string? Read(
        string accountId, string date, string direction, MoneyDto amount, string payee, string? note, out Fields fields)
    {
        fields = default;

        if (!Guid.TryParseExact(accountId, "D", out var id) || id == Guid.Empty)
        {
            return LedgerErrorCodes.BodyInvalid;
        }

        if (!TransactionDirectionText.TryParse(direction, out var parsedDirection))
        {
            return LedgerErrorCodes.DirectionInvalid;
        }

        if (!AccountInput.TryReadCurrency(amount.Currency, out var currency))
        {
            return LedgerErrorCodes.CurrencyInvalid;
        }

        if (amount.AmountMinor is < 1 or > TransactionLimits.MaxAmountMinor)
        {
            return LedgerErrorCodes.AmountInvalid;
        }

        if (!AccountInput.TryReadDate(date, out var parsedDate))
        {
            return LedgerErrorCodes.TransactionDateInvalid;
        }

        if (!PayeeName.TryCreate(payee, out var payeeName))
        {
            return LedgerErrorCodes.PayeeInvalid;
        }

        if (!TransactionNote.TryCreate(note, out var noteValue))
        {
            return LedgerErrorCodes.NoteInvalid;
        }

        fields = new Fields(
            id, parsedDate, parsedDirection, Money.FromMinorUnits(amount.AmountMinor, currency), payeeName, noteValue);
        return null;
    }

    /// <summary>
    /// The category choice (issue #460): each id is absent or a canonical non-empty <c>D</c> uuid, and a sub-category
    /// needs a category. False is <c>ledger.body_invalid</c>.
    /// </summary>
    public static bool TryReadChoice(string? categoryId, string? subcategoryId, out Guid? category, out Guid? subcategory)
    {
        subcategory = null;
        return TryReadOptionalId(categoryId, out category)
            && TryReadOptionalId(subcategoryId, out subcategory)
            && (subcategory is null || category is not null);
    }

    /// <summary>An optional id: absent, or a canonical non-empty <c>D</c> uuid.</summary>
    internal static bool TryReadOptionalId(string? text, out Guid? id)
    {
        id = null;
        if (text is null)
        {
            return true;
        }

        if (!Guid.TryParseExact(text, "D", out var parsed) || parsed == Guid.Empty)
        {
            return false;
        }

        id = parsed;
        return true;
    }

    /// <summary>A validated balance-adjustment edit body: no payee and no note (issue #394, D7).</summary>
    internal readonly record struct AdjustmentFields(Guid AccountId, LocalDate Date, TransactionDirection Direction, Money Amount);

    /// <summary>The #413 order without payee and note: account id (body_invalid), direction, currency, amount range, date shape.</summary>
    public static string? ReadAdjustment(
        string accountId, string date, string direction, MoneyDto amount, out AdjustmentFields fields)
    {
        fields = default;

        if (!Guid.TryParseExact(accountId, "D", out var id) || id == Guid.Empty)
        {
            return LedgerErrorCodes.BodyInvalid;
        }

        if (!TransactionDirectionText.TryParse(direction, out var parsedDirection))
        {
            return LedgerErrorCodes.DirectionInvalid;
        }

        if (!AccountInput.TryReadCurrency(amount.Currency, out var currency))
        {
            return LedgerErrorCodes.CurrencyInvalid;
        }

        if (amount.AmountMinor is < 1 or > TransactionLimits.MaxAmountMinor)
        {
            return LedgerErrorCodes.AmountInvalid;
        }

        if (!AccountInput.TryReadDate(date, out var parsedDate))
        {
            return LedgerErrorCodes.TransactionDateInvalid;
        }

        fields = new AdjustmentFields(id, parsedDate, parsedDirection, Money.FromMinorUnits(amount.AmountMinor, currency));
        return null;
    }

    /// <summary>The edit's <c>version</c>: <c>^[1-9][0-9]{0,15}$</c>, then a <see cref="long"/>.</summary>
    public static bool TryReadVersion(string? text, out long version)
    {
        version = 0;
        if (string.IsNullOrEmpty(text) || text.Length > MaxVersionDigits || text[0] is < '1' or > '9')
        {
            return false;
        }

        foreach (var c in text)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out version);
    }

    /// <summary>A page size is exactly <c>10</c>, <c>50</c> or <c>100</c> (ordinal): no sign, space, leading zero or other number.</summary>
    public static bool TryReadPageSize(string? text, out int pageSize)
    {
        pageSize = 0;
        if (string.Equals(text, "10", StringComparison.Ordinal))
        {
            pageSize = TransactionPageSizes.Small;
        }
        else if (string.Equals(text, "50", StringComparison.Ordinal))
        {
            pageSize = TransactionPageSizes.Default;
        }
        else if (string.Equals(text, "100", StringComparison.Ordinal))
        {
            pageSize = TransactionPageSizes.Large;
        }

        return pageSize != 0;
    }
}
