namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// The stored, closed kind of a transaction (issue #394, Q2 C, D1). Fixed for life (A17): no setter, no request member.
/// Stored as a text code through <c>TransactionKindConverter</c>, never the enum name or number.
/// </summary>
internal enum TransactionKind
{
    /// <summary>An ordinary income or spending with a payee.</summary>
    Ordinary = 1,

    /// <summary>A balance adjustment made by "Set balance": no payee and no note.</summary>
    BalanceAdjustment = 2,
}
