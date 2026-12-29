using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// The one place a write's end is turned into its metric, its span tag and its log line (A5: a refusal leaves
/// a log line and a metric, never an audit record). Only bounded values go in; never a name or an amount.
/// </summary>
internal static class LedgerWriteReport
{
    public static void Completed(ILogger logger, Activity? span, string operation, AccountCommandResult result)
    {
        if (result.Outcome == LedgerOutcome.Succeeded)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(operation, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);
            LedgerLog.Succeeded(logger, operation, LedgerTelemetry.ResultOk, result.AccountId);
            return;
        }

        Refused(logger, span, operation, ReasonFor(result.Outcome));
    }

    public static void Completed(ILogger logger, Activity? span, string operation, TransactionCommandResult result)
    {
        if (result.Outcome == TransactionOutcome.Succeeded)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(operation, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);
            LedgerLog.TransactionSucceeded(logger, operation, LedgerTelemetry.ResultOk, result.TransactionId);
            return;
        }

        Refused(logger, span, operation, ReasonFor(result.Outcome));
    }

    public static void Completed(ILogger logger, Activity? span, string operation, BalanceAdjustmentCommandResult result)
    {
        if (result.Outcome == TransactionOutcome.Succeeded)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(operation, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);
            LedgerLog.TransactionSucceeded(logger, operation, LedgerTelemetry.ResultOk, result.TransactionId);
            return;
        }

        Refused(logger, span, operation, ReasonFor(result.Outcome));
    }

    public static void Completed(ILogger logger, Activity? span, string operation, CategoryCommandResult result)
    {
        if (result.Outcome == CategoryOutcome.Succeeded)
        {
            LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultOk);
            LedgerTelemetry.Record(operation, LedgerTelemetry.ResultOk, LedgerTelemetry.ReasonNone);
            LedgerLog.CategorySucceeded(logger, operation, LedgerTelemetry.ResultOk, result.EntryId);
            return;
        }

        Refused(logger, span, operation, ReasonFor(result.Outcome));
    }

    public static void Refused(ILogger logger, Activity? span, string operation, string reason)
    {
        LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultRefused);
        LedgerTelemetry.Record(operation, LedgerTelemetry.ResultRefused, reason);
        LedgerLog.Refused(logger, operation, LedgerTelemetry.ResultRefused, reason);
    }

    public static void Failed(Activity? span, string operation)
    {
        LedgerTelemetry.SetResult(span, LedgerTelemetry.ResultError);
        LedgerTelemetry.Record(operation, LedgerTelemetry.ResultError, LedgerTelemetry.ReasonNone);
    }

    private static string ReasonFor(TransactionOutcome outcome) => outcome switch
    {
        TransactionOutcome.Forbidden => LedgerTelemetry.ReasonForbidden,
        TransactionOutcome.NotFound => LedgerTelemetry.ReasonNotFound,
        TransactionOutcome.CurrencyMismatch => LedgerTelemetry.ReasonInvalid,
        TransactionOutcome.DateInvalid => LedgerTelemetry.ReasonInvalid,
        TransactionOutcome.TransactionChanged => LedgerTelemetry.ReasonTransactionChanged,
        TransactionOutcome.TransactionUnchanged => LedgerTelemetry.ReasonTransactionUnchanged,
        TransactionOutcome.BalanceOutOfRange => LedgerTelemetry.ReasonBalanceOutOfRange,
        TransactionOutcome.UndoExpired => LedgerTelemetry.ReasonUndoExpired,
        TransactionOutcome.UndoExtensionLimit => LedgerTelemetry.ReasonUndoExtensionLimit,
        TransactionOutcome.BalanceChanged => LedgerTelemetry.ReasonBalanceChanged,
        TransactionOutcome.BalanceUnchanged => LedgerTelemetry.ReasonBalanceUnchanged,
        TransactionOutcome.AdjustmentOutOfRange => LedgerTelemetry.ReasonAdjustmentOutOfRange,
        TransactionOutcome.TransactionKindMismatch => LedgerTelemetry.ReasonTransactionKindMismatch,
        TransactionOutcome.CategoryUnavailable => LedgerTelemetry.ReasonCategoryUnavailable,
        _ => throw new InvalidOperationException("The transaction outcome has no refusal reason."),
    };

    private static string ReasonFor(CategoryOutcome outcome) => outcome switch
    {
        CategoryOutcome.Forbidden => LedgerTelemetry.ReasonForbidden,
        CategoryOutcome.NotFound => LedgerTelemetry.ReasonNotFound,
        CategoryOutcome.NameInUse => LedgerTelemetry.ReasonNameInUse,
        CategoryOutcome.CategoryLimitReached => LedgerTelemetry.ReasonLimitReached,
        CategoryOutcome.SubcategoryLimitReached => LedgerTelemetry.ReasonLimitReached,
        CategoryOutcome.Unchanged => LedgerTelemetry.ReasonCategoryUnchanged,
        CategoryOutcome.StarterSetUnavailable => LedgerTelemetry.ReasonStarterSetUnavailable,
        _ => throw new InvalidOperationException("The category outcome has no refusal reason."),
    };

    private static string ReasonFor(LedgerOutcome outcome) => outcome switch
    {
        LedgerOutcome.Forbidden => LedgerTelemetry.ReasonForbidden,
        LedgerOutcome.NotFound => LedgerTelemetry.ReasonNotFound,
        LedgerOutcome.LimitReached => LedgerTelemetry.ReasonLimitReached,
        LedgerOutcome.CurrencyLocked => LedgerTelemetry.ReasonCurrencyLocked,
        LedgerOutcome.CurrencyUnchanged => LedgerTelemetry.ReasonCurrencyUnchanged,
        LedgerOutcome.OpeningDateTooFarAhead => LedgerTelemetry.ReasonOpeningDateTooFar,
        LedgerOutcome.OpeningBalanceUnchanged => LedgerTelemetry.ReasonOpeningBalanceUnchanged,
        LedgerOutcome.AccountHasTransactions => LedgerTelemetry.ReasonHasTransactions,
        LedgerOutcome.CurrencyMismatch => LedgerTelemetry.ReasonInvalid,
        _ => throw new InvalidOperationException("The ledger outcome has no refusal reason."),
    };
}
