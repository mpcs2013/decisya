namespace Decisya.Modules.Ledger.Contracts;

/// <summary>The allowed register page sizes (issue #413, Q-1 A). Any other value is <c>ledger.page_size_invalid</c>.</summary>
public static class TransactionPageSizes
{
    /// <summary>The small page.</summary>
    public const int Small = 10;

    /// <summary>The page size when none is given.</summary>
    public const int Default = 50;

    /// <summary>The large page.</summary>
    public const int Large = 100;
}
