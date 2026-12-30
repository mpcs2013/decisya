using System.Diagnostics;
using System.Diagnostics.Metrics;
using Decisya.SharedKernel.Tenancy;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The module's instruments (G2 "Telemetry"; NFR-87). Every tag value comes from a bounded set below. There is
/// no user id, account id, tenant id, currency or amount in any metric attribute. A span carries the tenant id
/// and the result, never an account id, name or amount, and no exception text.
/// </summary>
internal static class LedgerTelemetry
{
    public const string OperationList = "list";
    public const string OperationGet = "get";
    public const string OperationCreate = "create";
    public const string OperationRename = "rename";
    public const string OperationCurrencyChange = "currency_change";
    public const string OperationOpeningBalanceCorrect = "opening_balance_correct";
    public const string OperationDelete = "delete";
    public const string OperationTransactionCreate = "transaction_create";
    public const string OperationTransactionGet = "transaction_get";
    public const string OperationTransactionUpdate = "transaction_update";
    public const string OperationTransactionDelete = "transaction_delete";
    public const string OperationTransactionUndo = "transaction_undo";
    public const string OperationTransactionUndoExtend = "transaction_undo_extend";
    public const string OperationTransactionList = "transaction_list";
    public const string OperationBalanceAdjustmentCreate = "balance_adjustment_create";
    public const string OperationTransactionSearch = "transaction_search";

    public const string OperationCategoryList = "category_list";
    public const string OperationCategoryGet = "category_get";
    public const string OperationCategoryCreate = "category_create";
    public const string OperationCategoryRename = "category_rename";
    public const string OperationCategoryDelete = "category_delete";
    public const string OperationSubcategoryCreate = "subcategory_create";
    public const string OperationSubcategoryRename = "subcategory_rename";
    public const string OperationSubcategoryMove = "subcategory_move";
    public const string OperationSubcategoryDelete = "subcategory_delete";
    public const string OperationStarterSetAccept = "starter_set_accept";
    public const string OperationStarterSetDecline = "starter_set_decline";
    public const string OperationFavouriteMark = "favourite_mark";
    public const string OperationFavouriteUnmark = "favourite_unmark";

    public const string ResultOk = "ok";
    public const string ResultRefused = "refused";
    public const string ResultError = "error";

    public const string ReasonNone = "none";
    public const string ReasonInvalid = "invalid";
    public const string ReasonForbidden = "forbidden";
    public const string ReasonNotFound = "not_found";
    public const string ReasonLimitReached = "limit_reached";
    public const string ReasonCurrencyLocked = "currency_locked";
    public const string ReasonCurrencyUnchanged = "currency_unchanged";
    public const string ReasonOpeningDateTooFar = "opening_date_too_far";
    public const string ReasonOpeningBalanceUnchanged = "opening_balance_unchanged";
    public const string ReasonHasTransactions = "has_transactions";
    public const string ReasonTransactionChanged = "transaction_changed";
    public const string ReasonTransactionUnchanged = "transaction_unchanged";
    public const string ReasonBalanceOutOfRange = "balance_out_of_range";
    public const string ReasonUndoExpired = "undo_expired";
    public const string ReasonUndoExtensionLimit = "undo_extension_limit";
    public const string ReasonConfirmationRequired = "confirmation_required";
    public const string ReasonBalanceChanged = "balance_changed";
    public const string ReasonBalanceUnchanged = "balance_unchanged";
    public const string ReasonAdjustmentOutOfRange = "adjustment_out_of_range";
    public const string ReasonTransactionKindMismatch = "transaction_kind_mismatch";
    public const string ReasonNameInUse = "name_in_use";
    public const string ReasonCategoryUnchanged = "category_unchanged";
    public const string ReasonCategoryUnavailable = "category_unavailable";
    public const string ReasonStarterSetUnavailable = "starter_set_unavailable";

    private static readonly Counter<long> Requests =
        LedgerModule.Meter.CreateCounter<long>("decisya.ledger.requests", unit: "{request}");

    private static readonly Counter<long> Purged =
        LedgerModule.Meter.CreateCounter<long>("decisya.ledger.transactions.purged", unit: "{transaction}");

    /// <summary>Adds the rows a committed write purged (G2 "Telemetry"). No attributes. Nothing when none.</summary>
    public static void RecordPurged(int rows)
    {
        if (rows > 0)
        {
            Purged.Add(rows);
        }
    }

    public static void Record(string operation, string result, string reason) =>
        Requests.Add(
            1,
            new KeyValuePair<string, object?>("decisya.ledger.operation", operation),
            new KeyValuePair<string, object?>("result", result),
            new KeyValuePair<string, object?>("decisya.ledger.reason", reason));

    /// <summary>Starts the operation's span (<c>Ledger.CreateAccount</c> and so on). The caller sets the result tag when it ends.</summary>
    public static Activity? StartSpan(string spanName, ICurrentTenant tenant)
    {
        var activity = LedgerModule.ActivitySource.StartActivity(spanName);
        if (activity is not null && tenant.Resolution.Kind == TenantResolutionKind.Tenant)
        {
            activity.SetTag("decisya.tenant_id", tenant.Resolution.TenantId.ToString());
        }

        return activity;
    }

    public static void SetResult(Activity? activity, string result) =>
        activity?.SetTag("decisya.ledger.result", result);
}
