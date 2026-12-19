namespace Decisya.Modules.Ledger.Contracts;

/// <summary>The only wire values of a transaction's kind (issue #394, Q2 C). Closed set.</summary>
public static class TransactionKinds
{
    /// <summary>An ordinary income or spending with a payee.</summary>
    public const string Ordinary = "ordinary";

    /// <summary>A balance adjustment made by "Set balance": no payee and no note.</summary>
    public const string BalanceAdjustment = "balanceAdjustment";
}
