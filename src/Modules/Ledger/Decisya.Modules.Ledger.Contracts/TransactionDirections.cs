namespace Decisya.Modules.Ledger.Contracts;

/// <summary>The only wire values of a transaction's direction (issue #413).</summary>
public static class TransactionDirections
{
    /// <summary>Money in: the stored amount is positive.</summary>
    public const string Income = "income";

    /// <summary>Money out: the stored amount is negative.</summary>
    public const string Spending = "spending";
}
