using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 Stories 1 to 4 at the domain level (AC-04-1 to AC-04-4): a transaction is recorded with a positive amount
/// of 1 to 2^53 - 1 minor units that the direction signs, keeps its id, creator and version across a delete and an undo, is
/// edited (a move included) as one version step, and is pending for exactly its undo window (the deadline itself is too
/// late). No database, no host, no clock.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerTransactionDomainTests
{
    private static readonly PersonId Actor = PersonId.New();
    private static readonly Instant T = Instant.FromUtc(2026, 12, 12, 10, 0, 0);

    private static void Edit(LedgerTransaction transaction, long amount = 1500, string currency = "EUR", PersonId? actor = null) =>
        transaction.Edit(
            TransactionSamples.AccountId,
            Currency.FromCode(currency),
            new LocalDate(2026, 12, 9),
            TransactionDirection.Income,
            amount,
            TransactionSamples.PayeeId,
            TransactionNote.None,
            CategoryChoice.None,
            actor ?? Actor);

    // ---- Record ----

    [Fact]
    public void A_spending_is_stored_negative_and_an_income_positive()
    {
        TransactionSamples.Record(Actor, 4550, TransactionDirection.Spending).AmountMinor.Should().Be(-4550);
        TransactionSamples.Record(Actor, 1000, TransactionDirection.Income).AmountMinor.Should().Be(1000);
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(100L)]
    [InlineData(TransactionLimits.MaxAmountMinor)]
    public void An_amount_from_1_to_the_largest_is_accepted(long amount)
    {
        TransactionSamples.Record(Actor, amount, TransactionDirection.Income).AmountMinor.Should().Be(amount);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(TransactionLimits.MaxAmountMinor + 1)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void An_amount_outside_1_to_the_largest_is_refused_with_a_fixed_message_that_never_holds_the_value(long amount)
    {
        var act = () => TransactionSamples.Record(Actor, amount);

        var failure = act.Should().Throw<ArgumentException>().Which;
        failure.Message.Should().StartWith("The transaction amount is outside its bounds.");
        failure.Message.Should().NotContain(amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_currency_that_is_not_set_is_refused()
    {
        var act = () => LedgerTransaction.Record(
            TransactionSamples.Tenant,
            TransactionSamples.AccountId,
            default,
            new LocalDate(2026, 12, 10),
            TransactionDirection.Spending,
            100,
            TransactionSamples.PayeeId,
            TransactionNote.None,
            CategoryChoice.None,
            Actor,
            T);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_new_transaction_is_live_at_version_1_with_no_deadline_and_the_given_values()
    {
        var transaction = TransactionSamples.Record(Actor, 1000, TransactionDirection.Spending, T);

        transaction.IsLive.Should().BeTrue();
        transaction.IsPendingAt(T).Should().BeFalse();
        transaction.Version.Should().Be(1);
        transaction.DeletedAt.Should().BeNull();
        transaction.UndoUntil.Should().BeNull();
        transaction.UndoExtensions.Should().Be(0);
        transaction.TenantId.Should().Be(TransactionSamples.Tenant);
        transaction.AccountId.Should().Be(TransactionSamples.AccountId);
        transaction.PayeeId.Should().Be(TransactionSamples.PayeeId);
        transaction.Currency.Code.Should().Be("EUR");
        transaction.OccurredOn.Should().Be(new LocalDate(2026, 12, 10));
        transaction.Note.Should().BeNull();
    }

    [Fact]
    public void A_note_is_stored_as_the_trimmed_text_and_no_note_as_null()
    {
        var withNote = LedgerTransaction.Record(
            TransactionSamples.Tenant,
            TransactionSamples.AccountId,
            Currency.FromCode("EUR"),
            new LocalDate(2026, 12, 10),
            TransactionDirection.Spending,
            100,
            TransactionSamples.PayeeId,
            TransactionSamples.Note("  Lunch\nwith Ana  "),
            CategoryChoice.None,
            Actor,
            T);

        withNote.Note.Should().Be("Lunch\nwith Ana");
        TransactionSamples.Record(Actor).Note.Should().BeNull();
    }

    [Fact]
    public void The_id_is_a_new_version_7_uuid_unless_one_is_given()
    {
        var given = Guid.Parse("0197c8a0-aaaa-7000-8000-000000000001");

        var generated = TransactionSamples.Record(Actor);
        var kept = LedgerTransaction.Record(
            TransactionSamples.Tenant,
            TransactionSamples.AccountId,
            Currency.FromCode("EUR"),
            new LocalDate(2026, 12, 10),
            TransactionDirection.Income,
            5,
            TransactionSamples.PayeeId,
            TransactionNote.None,
            CategoryChoice.None,
            Actor,
            T,
            given);

        generated.Id.Should().NotBe(Guid.Empty);
        generated.Id.Should().NotBe(TransactionSamples.Record(Actor).Id);
        kept.Id.Should().Be(given);
    }

    [Fact]
    public void The_creation_instant_is_kept_at_the_microsecond_the_database_stores()
    {
        var transaction = TransactionSamples.Record(Actor, now: Instant.FromUnixTimeTicks(17_657_000_000_123_459));

        transaction.CreatedAt.ToUnixTimeTicks().Should().Be(17_657_000_000_123_450);
        LedgerTransaction.StoredInstant(transaction.CreatedAt).Should().Be(transaction.CreatedAt);
    }

    // ---- Edit ----

    [Fact]
    public void An_edit_sets_the_fields_and_adds_one_to_the_version()
    {
        var transaction = TransactionSamples.Record(Actor, 1000, TransactionDirection.Spending);

        Edit(transaction, 1500);

        transaction.AmountMinor.Should().Be(1500, "the direction is now income");
        transaction.OccurredOn.Should().Be(new LocalDate(2026, 12, 9));
        transaction.Version.Should().Be(2);
        transaction.IsLive.Should().BeTrue();
    }

    [Fact]
    public void A_move_to_another_currency_stores_the_destination_currency_and_the_amount_as_sent_without_conversion()
    {
        var transaction = TransactionSamples.Record(Actor, 1000, TransactionDirection.Spending);

        Edit(transaction, 7770, "JPY");

        transaction.Currency.Code.Should().Be("JPY");
        transaction.AmountMinor.Should().Be(7770);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [InlineData(TransactionLimits.MaxAmountMinor + 1)]
    public void An_edit_with_an_amount_outside_the_bounds_is_refused_and_changes_nothing(long amount)
    {
        var transaction = TransactionSamples.Record(Actor, 1000, TransactionDirection.Spending);

        var act = () => Edit(transaction, amount);

        act.Should().Throw<ArgumentException>();
        transaction.AmountMinor.Should().Be(-1000);
        transaction.Version.Should().Be(1);
    }

    [Fact]
    public void SameAs_is_true_only_when_account_date_signed_amount_payee_text_and_note_are_all_equal()
    {
        var transaction = TransactionSamples.Record(Actor, 1000, TransactionDirection.Spending);
        var date = new LocalDate(2026, 12, 10);
        var other = Guid.Parse("0197c8a0-0000-7000-8000-0000000000bb");

        transaction.SameAs(TransactionSamples.AccountId, date, -1000, "ACME", "ACME", TransactionNote.None, null, null).Should().BeTrue();
        transaction.SameAs(other, date, -1000, "ACME", "ACME", TransactionNote.None, null, null).Should().BeFalse("another account");
        transaction.SameAs(TransactionSamples.AccountId, date.PlusDays(1), -1000, "ACME", "ACME", TransactionNote.None, null, null).Should().BeFalse("another date");
        transaction.SameAs(TransactionSamples.AccountId, date, 1000, "ACME", "ACME", TransactionNote.None, null, null).Should().BeFalse("another direction");
        transaction.SameAs(TransactionSamples.AccountId, date, -999, "ACME", "ACME", TransactionNote.None, null, null).Should().BeFalse("another amount");
        transaction.SameAs(TransactionSamples.AccountId, date, -1000, "acme", "ACME", TransactionNote.None, null, null).Should().BeFalse("the payee text is case-sensitive");
        transaction.SameAs(TransactionSamples.AccountId, date, -1000, "ACME", "ACME", TransactionSamples.Note("x"), null, null).Should().BeFalse("another note");
        transaction.SameAs(TransactionSamples.AccountId, date, -1000, "ACME", "ACME", TransactionNote.None, Guid.CreateVersion7(), null)
            .Should().BeFalse("a change of category only is a real edit (#460)");
        transaction.SameAs(TransactionSamples.AccountId, date, -1000, "ACME", "ACME", TransactionNote.None, null, Guid.CreateVersion7())
            .Should().BeFalse("a change of sub-category only is a real edit (#460)");
    }

    // ---- delete and undo: the window ----

    [Fact]
    public void A_delete_opens_a_60_second_window_and_hides_the_transaction()
    {
        var transaction = TransactionSamples.Record(Actor);

        transaction.MarkDeleted(T);

        transaction.IsLive.Should().BeFalse();
        transaction.DeletedAt.Should().Be(T);
        transaction.UndoUntil.Should().Be(T + Duration.FromSeconds(60));
        transaction.UndoExtensions.Should().Be(0);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(59_900, true)]
    [InlineData(60_000, false)]
    [InlineData(61_000, false)]
    public void A_deletion_is_pending_until_its_deadline_and_the_deadline_itself_is_too_late(int millisecondsAfterDelete, bool pending)
    {
        var transaction = TransactionSamples.Record(Actor);
        transaction.MarkDeleted(T);

        transaction.IsPendingAt(T + Duration.FromMilliseconds(millisecondsAfterDelete)).Should().Be(pending);
    }

    [Theory]
    [InlineData(59_900, true)]
    [InlineData(60_000, false)]
    [InlineData(61_000, false)]
    public void An_undo_restores_the_same_transaction_before_the_deadline_only(int millisecondsAfterDelete, bool restored)
    {
        var transaction = TransactionSamples.Record(Actor, 1234, TransactionDirection.Spending);
        var id = transaction.Id;
        transaction.MarkDeleted(T);

        var outcome = transaction.TryRestore(T + Duration.FromMilliseconds(millisecondsAfterDelete));

        outcome.Should().Be(restored ? UndoOutcome.Restored : UndoOutcome.Expired);
        transaction.IsLive.Should().Be(restored);
        transaction.Id.Should().Be(id);
        transaction.AmountMinor.Should().Be(-1234);
        transaction.CreatedBy.Should().Be(Actor);
        transaction.Version.Should().Be(1);
        if (restored)
        {
            transaction.DeletedAt.Should().BeNull();
            transaction.UndoUntil.Should().BeNull();
        }
    }

    [Fact]
    public void A_transaction_that_was_never_deleted_cannot_be_restored_or_extended()
    {
        var transaction = TransactionSamples.Record(Actor);

        transaction.TryRestore(T).Should().Be(UndoOutcome.Expired);
        transaction.TryExtendUndo(T, UndoExtensionLimit.Create(10)).Should().Be(ExtendOutcome.Expired);
    }

    [Fact]
    public void A_deleted_transaction_cannot_be_edited()
    {
        var transaction = TransactionSamples.Record(Actor);
        transaction.MarkDeleted(T);

        var act = () => Edit(transaction);

        act.Should().Throw<InvalidOperationException>();
        transaction.Version.Should().Be(1);
    }

    [Fact]
    public void A_restored_transaction_has_no_extensions_left_over_for_its_next_deletion()
    {
        var transaction = TransactionSamples.Record(Actor);
        var limit = UndoExtensionLimit.Create(10);
        transaction.MarkDeleted(T);
        _ = transaction.TryExtendUndo(T, limit);
        _ = transaction.TryExtendUndo(T, limit);
        transaction.UndoExtensions.Should().Be(2);

        transaction.TryRestore(T).Should().Be(UndoOutcome.Restored);

        transaction.UndoExtensions.Should().Be(0);
        transaction.MarkDeleted(T + Duration.FromMinutes(1));
        transaction.UndoExtensions.Should().Be(0);
        limit.Left(transaction.UndoExtensions).Should().Be(10);
    }
}
