namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// The <c>code</c> member of a <c>/api/ledger</c> problem body (issue #341, G2). A 400 and the two 409s carry
/// one; a 403 and a 404 never do. Stable: a rename is a breaking change for the SPA client.
/// </summary>
public static class LedgerErrorCodes
{
    /// <summary>The body is not valid JSON of the expected shape, is too large, or has the wrong content type.</summary>
    public const string BodyInvalid = "ledger.body_invalid";

    /// <summary>The account name is not 1 to 80 characters after trimming, or holds a control character or a lone surrogate.</summary>
    public const string NameInvalid = "ledger.name_invalid";

    /// <summary>A currency is not three upper-case ASCII letters, or not an active ISO 4217 code.</summary>
    public const string CurrencyInvalid = "ledger.currency_invalid";

    /// <summary>An amount lies outside the wire range of ADR-0027.</summary>
    public const string AmountInvalid = "ledger.amount_invalid";

    /// <summary>The opening balance's currency differs from the account's.</summary>
    public const string CurrencyMismatch = "ledger.currency_mismatch";

    /// <summary>The opening date is not a calendar date <c>yyyy-MM-dd</c> in years 1 to 9999.</summary>
    public const string OpeningDateInvalid = "ledger.opening_date_invalid";

    /// <summary>The opening balance and the opening date were not given together.</summary>
    public const string OpeningPairInvalid = "ledger.opening_pair_invalid";

    /// <summary>The new currency equals the account's current one.</summary>
    public const string CurrencyUnchanged = "ledger.currency_unchanged";

    /// <summary>The space already holds the most accounts it may hold.</summary>
    public const string AccountLimitReached = "ledger.account_limit_reached";

    /// <summary>The account holds a transaction, so its currency can no longer change.</summary>
    public const string CurrencyLocked = "ledger.currency_locked";

    /// <summary>The opening date lies further in the future than the configured limit (the body carries <c>maxDaysAhead</c>).</summary>
    public const string OpeningDateTooFarAhead = "ledger.opening_date_too_far_ahead";

    /// <summary>A correction restated the stored opening balance and date.</summary>
    public const string OpeningBalanceUnchanged = "ledger.opening_balance_unchanged";

    /// <summary>The account holds a transaction, so its opening balance cannot be corrected and it cannot be deleted here.</summary>
    public const string AccountHasTransactions = "ledger.account_has_transactions";

    /// <summary>A transaction's direction is neither <c>income</c> nor <c>spending</c>.</summary>
    public const string DirectionInvalid = "ledger.direction_invalid";

    /// <summary>A transaction's date is not a calendar date <c>yyyy-MM-dd</c> from 1990-01-01 to the server's UTC date plus 365 days.</summary>
    public const string TransactionDateInvalid = "ledger.transaction_date_invalid";

    /// <summary>The payee is not 1 to 80 characters after trimming, or holds a control character or a lone surrogate.</summary>
    public const string PayeeInvalid = "ledger.payee_invalid";

    /// <summary>The note is longer than 500 characters after trimming, or holds a forbidden control character or a lone surrogate.</summary>
    public const string NoteInvalid = "ledger.note_invalid";

    /// <summary>A delete arrived without the exact <c>Decisya-Confirm: delete</c> header.</summary>
    public const string ConfirmationRequired = "ledger.confirmation_required";

    /// <summary>The transaction changed since the caller read it (another version, or it moved to another account).</summary>
    public const string TransactionChanged = "ledger.transaction_changed";

    /// <summary>An edit changed nothing.</summary>
    public const string TransactionUnchanged = "ledger.transaction_unchanged";

    /// <summary>The write would take an account's balance, or a balance on its register, outside the wire range.</summary>
    public const string BalanceOutOfRange = "ledger.balance_out_of_range";

    /// <summary>The undo window of a deleted transaction has ended.</summary>
    public const string UndoExpired = "ledger.undo_expired";

    /// <summary>The deleted transaction's undo window cannot be extended again.</summary>
    public const string UndoExtensionLimit = "ledger.undo_extension_limit";

    /// <summary>The register's cursor is not one this server issued.</summary>
    public const string CursorInvalid = "ledger.cursor_invalid";

    /// <summary>The register's page size is not 10, 50 or 100.</summary>
    public const string PageSizeInvalid = "ledger.page_size_invalid";

    /// <summary>The expected balance differs from the account's current balance (409).</summary>
    public const string BalanceChanged = "ledger.balance_changed";

    /// <summary>The new balance equals the account's current balance (409).</summary>
    public const string BalanceUnchanged = "ledger.balance_unchanged";

    /// <summary>The difference to the new balance lies outside one transaction's amount, 1 to 2^53-1 (409).</summary>
    public const string AdjustmentOutOfRange = "ledger.adjustment_out_of_range";

    /// <summary>The transaction's kind does not match the edit route (409).</summary>
    public const string TransactionKindMismatch = "ledger.transaction_kind_mismatch";

    /// <summary>A category or sub-category name is not allowed (400).</summary>
    public const string CategoryNameInvalid = "ledger.category_name_invalid";

    /// <summary>The name is already in use at the same place (409).</summary>
    public const string CategoryNameInUse = "ledger.category_name_in_use";

    /// <summary>The space already holds the most categories it may hold (409, the body carries <c>limit</c>).</summary>
    public const string CategoryLimitReached = "ledger.category_limit_reached";

    /// <summary>The category already holds the most sub-categories it may hold (409, the body carries <c>limit</c>).</summary>
    public const string SubcategoryLimitReached = "ledger.subcategory_limit_reached";

    /// <summary>A rename to the same name, or a move to the sub-category's own category (409).</summary>
    public const string CategoryUnchanged = "ledger.category_unchanged";

    /// <summary>A transaction's choice is unknown, deleted, another space's or a sub-category of another category (409).</summary>
    public const string CategoryUnavailable = "ledger.category_unavailable";

    /// <summary>The starter set is not on offer: answered, withdrawn, or the space holds a category (409).</summary>
    public const string StarterSetUnavailable = "ledger.starter_set_unavailable";

    /// <summary>The starter set's language is not one of <see cref="StarterSetLanguages"/> (400).</summary>
    public const string LanguageInvalid = "ledger.language_invalid";

    /// <summary>The search's "To" date lies before its "From" date (400).</summary>
    public const string DateRangeInvalid = "ledger.date_range_invalid";

    /// <summary>The payee filter is longer than 80 characters after trimming, or holds a control character, a lone surrogate or a noncharacter (400).</summary>
    public const string PayeeFilterInvalid = "ledger.payee_filter_invalid";
}
