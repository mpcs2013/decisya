namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// One register page, newest first (issue #413). The items, every <c>BalanceAfter</c> and <see cref="Balance"/> (the
/// account's current balance) come from one database snapshot. <see cref="PageSize"/> echoes the size used.
/// <see cref="NextCursor"/> is opaque text, null on the last page.
/// </summary>
public sealed record TransactionPageDto(
    IReadOnlyList<TransactionListItemDto> Items,
    MoneyDto Balance,
    int PageSize,
    string? NextCursor);
