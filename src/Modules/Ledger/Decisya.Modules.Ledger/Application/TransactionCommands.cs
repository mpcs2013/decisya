using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using NodaTime;

namespace Decisya.Modules.Ledger.Application;

/// <summary>The validated input of an add (the endpoint has already refused every invalid shape). The amount is the request's Money, in the currency it named.</summary>
internal sealed record CreateTransaction(
    Guid AccountId,
    LocalDate Date,
    TransactionDirection Direction,
    Money Amount,
    PayeeName Payee,
    TransactionNote Note,
    Guid? CategoryId,
    Guid? SubcategoryId);

/// <summary>
/// The validated input of an edit (a move included). <paramref name="ExpectedKind"/> is the kind the route serves: the
/// ordinary edit sends <see cref="TransactionKind.Ordinary"/> with a payee, the adjustment edit sends
/// <see cref="TransactionKind.BalanceAdjustment"/> with no payee and no note (issue #394, D7).
/// </summary>
internal sealed record EditTransaction(
    Guid TransactionId,
    long Version,
    TransactionKind ExpectedKind,
    Guid AccountId,
    LocalDate Date,
    TransactionDirection Direction,
    Money Amount,
    PayeeName? Payee,
    TransactionNote Note,
    Guid? CategoryId,
    Guid? SubcategoryId);

/// <summary>The validated input of a set-balance write (issue #394, D6). Both amounts are the request's Money.</summary>
internal sealed record CreateBalanceAdjustment(Guid AccountId, Money NewBalance, Money ExpectedBalance);

/// <summary>The input of a delete (the endpoint has already checked the confirmation).</summary>
internal sealed record DeleteTransaction(Guid TransactionId);

/// <summary>The input of an undo.</summary>
internal sealed record UndoTransactionDelete(Guid TransactionId);

/// <summary>The input of an undo extension.</summary>
internal sealed record ExtendTransactionUndo(Guid TransactionId);

/// <summary>How a transaction write ended. The endpoint maps each value to one HTTP status.</summary>
internal enum TransactionOutcome
{
    Succeeded = 1,
    Forbidden = 2,
    NotFound = 3,
    CurrencyMismatch = 4,
    DateInvalid = 5,
    TransactionChanged = 6,
    TransactionUnchanged = 7,
    BalanceOutOfRange = 8,
    UndoExpired = 9,
    UndoExtensionLimit = 10,
    BalanceChanged = 11,
    BalanceUnchanged = 12,
    AdjustmentOutOfRange = 13,
    TransactionKindMismatch = 14,
    CategoryUnavailable = 15,
}

/// <summary>
/// A transaction write's outcome and, on success, its answer: <paramref name="Transaction"/> for an add, an edit and an
/// undo, <paramref name="Deletion"/> for a delete and an extension. <paramref name="TransactionId"/> is carried on its
/// own so the success log line never reads it from the DTO (NFR-87: the log path must not touch the object that holds
/// the payee and the note).
/// </summary>
internal readonly record struct TransactionCommandResult(
    TransactionOutcome Outcome,
    TransactionDto? Transaction = null,
    TransactionDeletionDto? Deletion = null,
    Guid? TransactionId = null);

/// <summary>
/// A set-balance write's outcome and, on success, its answer. <paramref name="TransactionId"/> travels separately for
/// the log line (NFR-87), like <see cref="TransactionCommandResult"/>.
/// </summary>
internal readonly record struct BalanceAdjustmentCommandResult(
    TransactionOutcome Outcome,
    BalanceAdjustmentDto? Adjustment = null,
    Guid? TransactionId = null);
