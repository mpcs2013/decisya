using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using NodaTime;
using NodaTime.Text;

namespace Decisya.Modules.Ledger.Application;

/// <summary>
/// Maps a transaction to the wire (ADR-0027, R-P22). An amount outside the JavaScript-safe range is a defect and fails
/// the request as the generic 500 (ADR-0027 point 2); the write-time range check keeps it unreachable. Every exception
/// here carries a fixed message with no value.
/// </summary>
internal static class TransactionMapper
{
    private static readonly InstantPattern InstantText =
        InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    /// <summary>Maps one transaction to its wire form, as seen by <paramref name="caller"/>.</summary>
    /// <param name="transaction">The transaction to map.</param>
    /// <param name="payeeName">The payee's name, or <see langword="null"/> when there is none to show.</param>
    /// <param name="categoryId">The effective category: the stored one, or the stored sub-category's parent.</param>
    /// <param name="caller">The person asking; actors equal to it are shown as the caller.</param>
    /// <param name="members">The space's members, to tell a member from a former member.</param>
    public static TransactionDto ToDto(
        LedgerTransaction transaction, string? payeeName, Guid? categoryId, PersonId caller, IReadOnlySet<PersonId> members) =>
        new(
            transaction.Id,
            transaction.AccountId,
            LocalDatePattern.Iso.Format(transaction.OccurredOn),
            TransactionDirectionText.ToWire(transaction.AmountMinor),
            TransactionKindText.ToWire(transaction.Kind),
            MoneyOf(Math.Abs(transaction.AmountMinor), transaction.Currency),
            payeeName,
            transaction.Note,
            ActorView.Of(transaction.CreatedBy, caller, members),
            ActorView.Of(transaction.LastEditedBy, caller, members),
            VersionText(transaction.Version),
            categoryId,
            transaction.SubcategoryId);

    public static TransactionListItemDto ToListItem(
        TransactionRow row, Currency currency, long balanceAfterMinor, PersonId caller, IReadOnlySet<PersonId> members) =>
        new(
            row.Id,
            row.AccountId,
            LocalDatePattern.Iso.Format(row.OccurredOn),
            TransactionDirectionText.ToWire(row.AmountMinor),
            TransactionKindText.ToWire(row.Kind),
            MoneyOf(Math.Abs(row.AmountMinor), currency),
            row.Payee,
            row.Note,
            ActorView.Of(row.CreatedBy, caller, members),
            ActorView.Of(row.LastEditedBy, caller, members),
            VersionText(row.Version),
            MoneyOf(balanceAfterMinor, currency),
            row.CategoryId,
            row.SubcategoryId);

    /// <summary>One line of the space's list (issue #477), in its own account's currency.</summary>
    public static TransactionSearchItemDto ToSearchItem(TransactionSearchRow row) =>
        new(
            row.Id,
            row.AccountId,
            LocalDatePattern.Iso.Format(row.OccurredOn),
            TransactionDirectionText.ToWire(row.AmountMinor),
            TransactionKindText.ToWire(row.Kind),
            MoneyOf(Math.Abs(row.AmountMinor), row.Currency),
            row.Payee,
            row.CategoryId,
            row.SubcategoryId);

    public static TransactionDeletionDto ToDeletion(Guid transactionId, Instant undoUntil, Instant now, int extensionsLeft)
    {
        var remaining = (undoUntil - now).ToInt64Nanoseconds() / 1_000_000;
        return new TransactionDeletionDto(
            transactionId,
            InstantText.Format(undoUntil),
            Math.Max(0, remaining),
            extensionsLeft);
    }

    public static MoneyDto MoneyOf(long minor, Currency currency)
    {
        if (minor is < MoneyDto.MinAmountMinor or > MoneyDto.MaxAmountMinor)
        {
            throw new InvalidOperationException("An amount left the wire range of ADR-0027.");
        }

        return new MoneyDto(minor, currency.Code);
    }

    public static string VersionText(long version) =>
        version.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
