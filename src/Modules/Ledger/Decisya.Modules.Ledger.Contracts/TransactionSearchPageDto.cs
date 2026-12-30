namespace Decisya.Modules.Ledger.Contracts;

/// <summary>
/// One page of the space's transactions, newest first (issue #477). <see cref="Count"/> counts every live transaction of the
/// space that matches the filters, on all pages, read in the same statement as the items. <see cref="PageSize"/> echoes
/// the size used; <see cref="NextCursor"/> is opaque, null on the last page.
/// </summary>
public sealed record TransactionSearchPageDto(
    IReadOnlyList<TransactionSearchItemDto> Items,
    int Count,
    int PageSize,
    string? NextCursor);
