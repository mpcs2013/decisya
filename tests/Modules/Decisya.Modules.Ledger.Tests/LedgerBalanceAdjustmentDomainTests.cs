using System.Reflection;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Identity;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G2 D1, D7 and A16/A17 at the domain level: a balance adjustment is recorded with no payee and no note,
/// signed by its direction, and its kind is fixed for life (no setter). <c>Edit</c> refuses an adjustment and
/// <c>EditAdjustment</c> refuses an ordinary transaction, each with a fixed message. No database, no host, no clock.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerBalanceAdjustmentDomainTests
{
    private static readonly PersonId Actor = PersonId.New();
    private static readonly PersonId Colleague = PersonId.New();
    private static readonly Instant T = Instant.FromUtc(2026, 12, 15, 10, 0, 0);
    private static readonly LocalDate Day = new(2026, 12, 15);

    private static LedgerTransaction Adjustment(
        long amountMinor = 2500, TransactionDirection direction = TransactionDirection.Income, PersonId? actor = null) =>
        LedgerTransaction.RecordAdjustment(
            TransactionSamples.Tenant,
            TransactionSamples.AccountId,
            Currency.FromCode("EUR"),
            Day,
            direction,
            amountMinor,
            actor ?? Actor,
            T);

    private static void EditAdjustment(
        LedgerTransaction transaction, long amount = 700, string currency = "EUR", PersonId? actor = null,
        TransactionDirection direction = TransactionDirection.Spending) =>
        transaction.EditAdjustment(
            TransactionSamples.AccountId,
            Currency.FromCode(currency),
            new LocalDate(2026, 12, 9),
            direction,
            amount,
            actor ?? Actor);

    private static void EditOrdinary(LedgerTransaction transaction) =>
        transaction.Edit(
            TransactionSamples.AccountId,
            Currency.FromCode("EUR"),
            new LocalDate(2026, 12, 9),
            TransactionDirection.Income,
            1500,
            TransactionSamples.PayeeId,
            TransactionNote.None,
            CategoryChoice.None,
            Actor);

    // ---- RecordAdjustment ----

    [Fact]
    public void A_recorded_adjustment_has_the_balance_adjustment_kind_no_payee_no_note_and_is_live_at_version_1()
    {
        var transaction = Adjustment();

        transaction.Kind.Should().Be(TransactionKind.BalanceAdjustment);
        transaction.PayeeId.Should().BeNull();
        transaction.Note.Should().BeNull();
        transaction.Version.Should().Be(1);
        transaction.IsLive.Should().BeTrue();
        transaction.DeletedAt.Should().BeNull();
        transaction.UndoUntil.Should().BeNull();
        transaction.UndoExtensions.Should().Be(0);
        transaction.TenantId.Should().Be(TransactionSamples.Tenant);
        transaction.AccountId.Should().Be(TransactionSamples.AccountId);
        transaction.Currency.Code.Should().Be("EUR");
        transaction.OccurredOn.Should().Be(Day);
        transaction.CreatedBy.Should().Be(Actor);
        transaction.LastEditedBy.Should().Be(Actor);
        transaction.CreatedAt.Should().Be(T);
    }

    [Fact]
    public void An_ordinary_transaction_has_the_ordinary_kind_and_a_payee()
    {
        var transaction = TransactionSamples.Record(Actor);

        transaction.Kind.Should().Be(TransactionKind.Ordinary);
        transaction.PayeeId.Should().Be(TransactionSamples.PayeeId);
    }

    [Fact]
    public void An_adjustment_is_stored_negative_for_spending_and_positive_for_income()
    {
        Adjustment(4550, TransactionDirection.Spending).AmountMinor.Should().Be(-4550);
        Adjustment(1000, TransactionDirection.Income).AmountMinor.Should().Be(1000);
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(100L)]
    [InlineData(TransactionLimits.MaxAmountMinor)]
    public void An_adjustment_amount_from_1_to_the_largest_is_accepted(long amount)
    {
        Adjustment(amount).AmountMinor.Should().Be(amount);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(TransactionLimits.MaxAmountMinor + 1)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void An_adjustment_amount_outside_1_to_the_largest_is_refused_with_a_fixed_message_that_never_holds_the_value(long amount)
    {
        var act = () => Adjustment(amount);

        var failure = act.Should().Throw<ArgumentException>().Which;
        failure.Message.Should().StartWith("The transaction amount is outside its bounds.");
        failure.Message.Should().NotContain(amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void An_adjustment_with_an_actor_that_is_not_set_is_refused()
    {
        var act = () => LedgerTransaction.RecordAdjustment(
            TransactionSamples.Tenant, TransactionSamples.AccountId, Currency.FromCode("EUR"), Day,
            TransactionDirection.Income, 100, default, T);

        act.Should().Throw<ArgumentException>().Which.Message.Should().StartWith("The transaction actor is not initialized.");
    }

    [Fact]
    public void An_adjustment_with_a_currency_that_is_not_set_is_refused()
    {
        var act = () => LedgerTransaction.RecordAdjustment(
            TransactionSamples.Tenant, TransactionSamples.AccountId, default, Day,
            TransactionDirection.Income, 100, Actor, T);

        act.Should().Throw<ArgumentException>().Which.Message.Should().StartWith("The transaction currency is not initialized.");
    }

    [Fact]
    public void The_adjustment_id_is_a_new_version_7_uuid_unless_one_is_given()
    {
        var given = Guid.Parse("0197c8a0-aaaa-7000-8000-000000000394");

        var kept = LedgerTransaction.RecordAdjustment(
            TransactionSamples.Tenant, TransactionSamples.AccountId, Currency.FromCode("EUR"), Day,
            TransactionDirection.Income, 5, Actor, T, given);

        kept.Id.Should().Be(given);
        Adjustment().Id.Should().NotBe(Guid.Empty).And.NotBe(Adjustment().Id);
    }

    [Fact]
    public void The_adjustment_creation_instant_is_kept_at_the_microsecond_the_database_stores()
    {
        var transaction = LedgerTransaction.RecordAdjustment(
            TransactionSamples.Tenant, TransactionSamples.AccountId, Currency.FromCode("EUR"), Day,
            TransactionDirection.Income, 5, Actor, Instant.FromUnixTimeTicks(17_657_000_000_123_459));

        transaction.CreatedAt.ToUnixTimeTicks().Should().Be(17_657_000_000_123_450);
    }

    // ---- EditAdjustment ----

    [Fact]
    public void An_adjustment_edit_sets_the_fields_and_the_editor_adds_one_to_the_version_and_keeps_payee_and_note_null()
    {
        var transaction = Adjustment(2500, TransactionDirection.Income, Actor);

        EditAdjustment(transaction, 700, "EUR", Colleague, TransactionDirection.Spending);

        transaction.AmountMinor.Should().Be(-700);
        transaction.OccurredOn.Should().Be(new LocalDate(2026, 12, 9));
        transaction.Version.Should().Be(2);
        transaction.LastEditedBy.Should().Be(Colleague);
        transaction.CreatedBy.Should().Be(Actor, "the creator never changes");
        transaction.PayeeId.Should().BeNull();
        transaction.Note.Should().BeNull();
        transaction.Kind.Should().Be(TransactionKind.BalanceAdjustment);
        transaction.IsLive.Should().BeTrue();
    }

    [Fact]
    public void Each_adjustment_edit_adds_exactly_one_to_the_version()
    {
        var transaction = Adjustment();

        EditAdjustment(transaction);
        EditAdjustment(transaction);

        transaction.Version.Should().Be(3);
    }

    [Fact]
    public void An_adjustment_move_to_another_currency_stores_the_destination_currency_and_the_amount_as_sent()
    {
        var transaction = Adjustment();

        EditAdjustment(transaction, 7770, "JPY", direction: TransactionDirection.Income);

        transaction.Currency.Code.Should().Be("JPY");
        transaction.AmountMinor.Should().Be(7770);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [InlineData(TransactionLimits.MaxAmountMinor + 1)]
    public void An_adjustment_edit_with_an_amount_outside_the_bounds_is_refused_and_changes_nothing(long amount)
    {
        var transaction = Adjustment(1000, TransactionDirection.Spending);

        var act = () => EditAdjustment(transaction, amount);

        act.Should().Throw<ArgumentException>().Which.Message.Should().StartWith("The transaction amount is outside its bounds.");
        transaction.AmountMinor.Should().Be(-1000);
        transaction.Version.Should().Be(1);
    }

    [Fact]
    public void An_adjustment_edit_with_an_actor_that_is_not_set_is_refused_and_changes_nothing()
    {
        var transaction = Adjustment(1000, TransactionDirection.Spending);

        var act = () => transaction.EditAdjustment(
            TransactionSamples.AccountId, Currency.FromCode("EUR"), Day, TransactionDirection.Income, 5, default);

        act.Should().Throw<ArgumentException>().Which.Message.Should().StartWith("The transaction actor is not initialized.");
        transaction.AmountMinor.Should().Be(-1000);
        transaction.Version.Should().Be(1);
        transaction.LastEditedBy.Should().Be(Actor);
    }

    [Fact]
    public void A_deleted_adjustment_cannot_be_edited()
    {
        var transaction = Adjustment();
        transaction.MarkDeleted(T);

        var act = () => EditAdjustment(transaction);

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Be("A deleted transaction cannot be edited.");
        transaction.Version.Should().Be(1);
    }

    // ---- the kind is fixed for life ----

    [Fact]
    public void Kind_has_no_setter_and_no_method_writes_it()
    {
        var kind = typeof(LedgerTransaction).GetProperty(nameof(LedgerTransaction.Kind))!;

        kind.GetMethod.Should().NotBeNull();
        kind.SetMethod.Should().BeNull("the kind is assigned only by the private constructor (R-394-1)");

        var setters = typeof(LedgerTransaction)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m.Name.Contains("set_Kind", StringComparison.Ordinal) || m.Name.Contains("SetKind", StringComparison.Ordinal));
        setters.Should().BeEmpty();

        var backing = typeof(LedgerTransaction).GetField("<Kind>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
        backing.Should().NotBeNull();
        backing!.IsInitOnly.Should().BeTrue("a read-only property's backing field can be written only in a constructor");
    }

    [Fact]
    public void The_kind_of_an_adjustment_survives_an_edit_a_delete_and_an_undo()
    {
        var transaction = Adjustment();

        EditAdjustment(transaction);
        transaction.Kind.Should().Be(TransactionKind.BalanceAdjustment);

        transaction.MarkDeleted(T);
        transaction.Kind.Should().Be(TransactionKind.BalanceAdjustment);

        transaction.TryRestore(T + Duration.FromSeconds(5)).Should().Be(UndoOutcome.Restored);
        transaction.Kind.Should().Be(TransactionKind.BalanceAdjustment);
        transaction.PayeeId.Should().BeNull();
        transaction.Note.Should().BeNull();
    }

    [Fact]
    public void The_kind_of_an_ordinary_transaction_survives_an_edit_a_delete_and_an_undo()
    {
        var transaction = TransactionSamples.Record(Actor);

        EditOrdinary(transaction);
        transaction.MarkDeleted(T);
        transaction.TryRestore(T + Duration.FromSeconds(5)).Should().Be(UndoOutcome.Restored);

        transaction.Kind.Should().Be(TransactionKind.Ordinary);
        transaction.PayeeId.Should().Be(TransactionSamples.PayeeId);
    }

    // ---- each edit refuses the other kind ----

    [Fact]
    public void Edit_refuses_a_balance_adjustment_with_a_fixed_message_and_changes_nothing()
    {
        var transaction = Adjustment(1000, TransactionDirection.Spending);

        var act = () => EditOrdinary(transaction);

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Be("Only an ordinary transaction can be edited with a payee.");
        transaction.AmountMinor.Should().Be(-1000);
        transaction.PayeeId.Should().BeNull();
        transaction.Version.Should().Be(1);
        transaction.Kind.Should().Be(TransactionKind.BalanceAdjustment);
    }

    [Fact]
    public void EditAdjustment_refuses_an_ordinary_transaction_with_a_fixed_message_and_changes_nothing()
    {
        var transaction = TransactionSamples.Record(Actor, 1000, TransactionDirection.Spending);

        var act = () => EditAdjustment(transaction);

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Be("Only a balance adjustment can be edited as an adjustment.");
        transaction.AmountMinor.Should().Be(-1000);
        transaction.PayeeId.Should().Be(TransactionSamples.PayeeId);
        transaction.Version.Should().Be(1);
        transaction.Kind.Should().Be(TransactionKind.Ordinary);
    }

    [Fact]
    public void The_kind_check_comes_before_the_deleted_check_in_both_edits()
    {
        var adjustment = Adjustment();
        adjustment.MarkDeleted(T);
        var ordinary = TransactionSamples.Record(Actor);
        ordinary.MarkDeleted(T);

        var editAdjustmentAsOrdinary = () => EditOrdinary(adjustment);
        var editOrdinaryAsAdjustment = () => EditAdjustment(ordinary);

        editAdjustmentAsOrdinary.Should().Throw<InvalidOperationException>().Which.Message.Should().StartWith("Only an ordinary");
        editOrdinaryAsAdjustment.Should().Throw<InvalidOperationException>().Which.Message.Should().StartWith("Only a balance adjustment");
    }

    // ---- SameAs with null payees ----

    [Fact]
    public void SameAs_treats_two_null_payee_texts_as_equal_for_an_adjustment()
    {
        var transaction = Adjustment(1000, TransactionDirection.Spending);

        transaction.SameAs(TransactionSamples.AccountId, Day, -1000, null, null, TransactionNote.None, null, null).Should().BeTrue();
    }

    [Fact]
    public void SameAs_is_false_when_only_one_of_the_payee_texts_is_null()
    {
        var transaction = Adjustment(1000, TransactionDirection.Spending);

        transaction.SameAs(TransactionSamples.AccountId, Day, -1000, "ACME", null, TransactionNote.None, null, null).Should().BeFalse();
        transaction.SameAs(TransactionSamples.AccountId, Day, -1000, null, "ACME", TransactionNote.None, null, null).Should().BeFalse();
    }

    [Fact]
    public void SameAs_for_an_adjustment_still_compares_account_date_amount_and_note()
    {
        var transaction = Adjustment(1000, TransactionDirection.Spending);
        var other = Guid.Parse("0197c8a0-0000-7000-8000-0000000000bb");

        transaction.SameAs(other, Day, -1000, null, null, TransactionNote.None, null, null).Should().BeFalse("another account");
        transaction.SameAs(TransactionSamples.AccountId, Day.PlusDays(1), -1000, null, null, TransactionNote.None, null, null).Should().BeFalse("another date");
        transaction.SameAs(TransactionSamples.AccountId, Day, 1000, null, null, TransactionNote.None, null, null).Should().BeFalse("another direction");
        transaction.SameAs(TransactionSamples.AccountId, Day, -1000, null, null, TransactionSamples.Note("x"), null, null).Should().BeFalse("an adjustment has no note");
    }
}
