namespace Decisya.Modules.Audit.Contracts;

/// <summary>
/// The closed, code-defined set of audited actions (issue #24, G2; G1 Story 3). The Audit
/// module maps each value to its stored code (<c>entitlements.trial.start</c>,
/// <c>entitlements.override.grant</c>, <c>entitlements.override.revoke</c>) and rejects any
/// undefined value before reaching the database. A new action is a reviewed change here.
/// </summary>
public enum AuditAction
{
    /// <summary>A platform admin started the target tenant's one trial. Carries no feature key.</summary>
    EntitlementsTrialStart = 1,

    /// <summary>A platform admin granted (or replaced) a feature override for the target tenant. Carries the feature key.</summary>
    EntitlementsOverrideGrant = 2,

    /// <summary>A platform admin revoked a feature override of the target tenant, whether or not one existed. Carries the feature key.</summary>
    EntitlementsOverrideRevoke = 3,

    /// <summary>A tenant owner created a ledger account (#341, ADR-0013 amendment 1). Carries the account id as subject, no feature key. Appended only by Modules.Ledger.</summary>
    LedgerAccountCreate = 4,

    /// <summary>A tenant owner renamed a ledger account. Carries the account id as subject, no feature key. Appended only by Modules.Ledger.</summary>
    LedgerAccountRename = 5,

    /// <summary>A tenant owner changed a ledger account's currency. Carries the account id as subject, no feature key. Appended only by Modules.Ledger.</summary>
    LedgerAccountCurrencyChange = 6,

    /// <summary>A tenant owner corrected a ledger account's opening balance and date. Subject = account id. Appended only by Modules.Ledger.</summary>
    LedgerAccountOpeningBalanceCorrect = 7,

    /// <summary>A tenant owner deleted a ledger account that held no transaction (self-service). Subject = account id. Appended only by Modules.Ledger.</summary>
    LedgerAccountDelete = 8,

    /// <summary>A tenant user (owner or member) added a ledger transaction. Subject = transaction id. Appended only by Modules.Ledger.</summary>
    LedgerTransactionCreate = 9,

    /// <summary>A tenant user edited a ledger transaction, a move to another account included. Subject = transaction id. Appended only by Modules.Ledger.</summary>
    LedgerTransactionUpdate = 10,

    /// <summary>A tenant user deleted a ledger transaction (undo window opened). Subject = transaction id. Appended only by Modules.Ledger.</summary>
    LedgerTransactionDelete = 11,

    /// <summary>A tenant user undid a deletion within its window. Subject = transaction id. Appended only by Modules.Ledger.</summary>
    LedgerTransactionUndo = 12,

    /// <summary>A tenant user extended a pending deletion's undo window by 60 s. Subject = transaction id. Appended only by Modules.Ledger.</summary>
    LedgerTransactionUndoExtend = 13,

    /// <summary>A tenant user (owner or member) set an account's balance by adding a balance adjustment (#394). Subject = transaction id. Appended only by Modules.Ledger, by CreateBalanceAdjustmentHandler only.</summary>
    LedgerBalanceAdjustmentCreate = 14,

    /// <summary>A tenant user (owner or member) created a category (#460). Subject = category id. Appended only by Modules.Ledger.</summary>
    LedgerCategoryCreate = 15,

    /// <summary>A tenant owner renamed a category. Subject = category id. Appended only by Modules.Ledger.</summary>
    LedgerCategoryRename = 16,

    /// <summary>A tenant owner deleted a category with its sub-categories. Subject = category id. Appended only by Modules.Ledger.</summary>
    LedgerCategoryDelete = 17,

    /// <summary>A tenant user (owner or member) created a sub-category. Subject = sub-category id. Appended only by Modules.Ledger.</summary>
    LedgerSubcategoryCreate = 18,

    /// <summary>A tenant owner renamed a sub-category. Subject = sub-category id. Appended only by Modules.Ledger.</summary>
    LedgerSubcategoryRename = 19,

    /// <summary>A tenant owner moved a sub-category to another category. Subject = sub-category id. Appended only by Modules.Ledger.</summary>
    LedgerSubcategoryMove = 20,

    /// <summary>A tenant owner deleted a sub-category. Subject = sub-category id. Appended only by Modules.Ledger.</summary>
    LedgerSubcategoryDelete = 21,

    /// <summary>A tenant owner accepted the starter category set (#462). Subject = category book id. Appended only by Modules.Ledger.</summary>
    LedgerStarterSetAccept = 22,

    /// <summary>A tenant owner declined the starter category set (#462). Subject = category book id. Appended only by Modules.Ledger.</summary>
    LedgerStarterSetDecline = 23,

    /// <summary>A tenant user (owner or member) marked a category or sub-category as their own favourite (#463). Subject = category or sub-category id. Appended only by Modules.Ledger.</summary>
    LedgerFavouriteMark = 24,

    /// <summary>A tenant user (owner or member) removed their own favourite mark (#463). Subject = category or sub-category id. Appended only by Modules.Ledger.</summary>
    LedgerFavouriteUnmark = 25,
}
