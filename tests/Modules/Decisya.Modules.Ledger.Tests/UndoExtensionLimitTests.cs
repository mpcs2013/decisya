using System.Globalization;
using System.Reflection;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Tests.TestSupport;
using Decisya.SharedKernel.Identity;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G2 Q-4 A, R-413-15 and R-413-18 (unit half): how many times a pending deletion's undo window may be extended.
/// The default is 10, the bounds are 10 to 20 (WCAG 2.2.1 asks for at least ten extensions), each extension adds 60 seconds
/// to the current deadline, the eleventh extension is refused at the default and the twenty-first at 20, and the factory
/// throws, with a fixed message that never holds the value, outside the bounds. No database, no host; the clock is an
/// <see cref="Instant"/> the test chooses.
/// </summary>
[Trait("Category", "Unit")]
public sealed class UndoExtensionLimitTests
{
    private const BindingFlags AllStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Instant Deleted = Instant.FromUtc(2026, 12, 12, 10, 0, 0);

    private static UndoExtensionLimit Limit(int extensions = 10) => UndoExtensionLimit.Create(extensions);

    private static LedgerTransaction DeletedAtT()
    {
        var transaction = TransactionSamples.Record(PersonId.New());
        transaction.MarkDeleted(Deleted);
        return transaction;
    }

    // ---- R-413-15: the constants ----

    [Fact]
    public void The_default_is_10_the_bounds_are_10_to_20_and_the_module_constants_equal_them_in_that_order()
    {
        UndoExtensionLimit.DefaultExtensions.Should().Be(10);
        UndoExtensionLimit.MinExtensions.Should().Be(10);
        UndoExtensionLimit.MaxExtensionsBound.Should().Be(20);

        LedgerModule.UndoMaxExtensionsDefault.Should().Be(UndoExtensionLimit.DefaultExtensions);
        LedgerModule.UndoMaxExtensionsMin.Should().Be(UndoExtensionLimit.MinExtensions);
        LedgerModule.UndoMaxExtensionsMax.Should().Be(UndoExtensionLimit.MaxExtensionsBound);
    }

    [Fact]
    public void UndoExtensionLimit_holds_exactly_the_three_constants()
    {
        var constants = typeof(UndoExtensionLimit).GetFields(AllStatic).Where(f => f.IsLiteral).ToDictionary(f => f.Name, f => (int)f.GetRawConstantValue()!);

        constants.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["DefaultExtensions"] = 10,
            ["MinExtensions"] = 10,
            ["MaxExtensionsBound"] = 20,
        });
    }

    [Fact]
    public void The_hard_bound_is_20_so_the_longest_pending_deletion_lives_21_minutes()
    {
        var limit = Limit(UndoExtensionLimit.MaxExtensionsBound);

        (TransactionLimits.UndoWindow * (1 + limit.MaxExtensions)).Should().Be(Duration.FromMinutes(21));
        (TransactionLimits.UndoWindow * (1 + Limit().MaxExtensions)).Should().Be(Duration.FromMinutes(11));
    }

    // ---- the factory ----

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(15)]
    [InlineData(19)]
    [InlineData(20)]
    public void A_limit_inside_the_bounds_is_kept(int extensions)
    {
        Limit(extensions).MaxExtensions.Should().Be(extensions);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(21)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-10)]
    [InlineData(1000)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void A_limit_outside_the_bounds_throws_with_a_fixed_message_that_never_holds_the_value(int extensions)
    {
        var act = () => UndoExtensionLimit.Create(extensions);

        var failure = act.Should().Throw<ArgumentOutOfRangeException>().Which;
        failure.Message.Should().NotContain(extensions.ToString(CultureInfo.InvariantCulture));
        failure.ActualValue.Should().BeNull("the exception carries no value either");
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(3, 7)]
    [InlineData(10, 0)]
    [InlineData(11, 0)]
    [InlineData(int.MaxValue, 0)]
    public void The_extensions_left_never_drop_below_zero_even_after_the_setting_was_lowered(int used, int left)
    {
        Limit().Left(used).Should().Be(left);
    }

    [Fact]
    public void At_the_maximum_twenty_extensions_are_left_after_a_delete()
    {
        Limit(20).Left(0).Should().Be(20);
        Limit(20).Left(20).Should().Be(0);
    }

    // ---- the extensions, one minute each ----

    [Fact]
    public void Ten_extensions_succeed_at_the_default_each_adding_exactly_60_seconds_and_the_eleventh_is_refused()
    {
        var transaction = DeletedAtT();
        var limit = Limit();
        var deadline = Deleted + Duration.FromSeconds(60);
        transaction.UndoUntil.Should().Be(deadline);

        for (var used = 1; used <= 10; used++)
        {
            transaction.TryExtendUndo(Deleted, limit).Should().Be(ExtendOutcome.Extended, $"extension {used}");

            deadline += Duration.FromSeconds(60);
            transaction.UndoUntil.Should().Be(deadline, $"extension {used} adds 60 s to the previous deadline");
            transaction.UndoExtensions.Should().Be(used);
            limit.Left(transaction.UndoExtensions).Should().Be(10 - used, "extensionsLeft counts down 9 ... 0");
        }

        transaction.TryExtendUndo(Deleted, limit).Should().Be(ExtendOutcome.LimitReached, "the eleventh is refused");
        transaction.UndoUntil.Should().Be(deadline, "a refused extension changes nothing");
        transaction.UndoExtensions.Should().Be(10);
        deadline.Should().Be(Deleted + Duration.FromMinutes(11), "ten extensions = the initial 60 s plus ten minutes");
    }

    [Fact]
    public void Twenty_extensions_succeed_at_the_maximum_and_the_twenty_first_is_refused()
    {
        var transaction = DeletedAtT();
        var limit = Limit(20);

        for (var used = 1; used <= 20; used++)
        {
            transaction.TryExtendUndo(Deleted, limit).Should().Be(ExtendOutcome.Extended, $"extension {used}");
        }

        transaction.TryExtendUndo(Deleted, limit).Should().Be(ExtendOutcome.LimitReached, "the twenty-first is refused");
        transaction.UndoExtensions.Should().Be(20);
        transaction.UndoUntil.Should().Be(Deleted + Duration.FromMinutes(21));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(20)]
    public void The_deadline_never_passes_the_delete_time_plus_60_seconds_times_one_plus_the_limit(int extensions)
    {
        var transaction = DeletedAtT();
        var limit = Limit(extensions);

        for (var attempt = 0; attempt < extensions + 5; attempt++)
        {
            _ = transaction.TryExtendUndo(Deleted, limit);
        }

        transaction.UndoUntil.Should().Be(Deleted + (TransactionLimits.UndoWindow * (1 + extensions)));
        (transaction.UndoUntil!.Value <= transaction.DeletedAt!.Value + (TransactionLimits.UndoWindow * (1 + limit.MaxExtensions))).Should().BeTrue();
    }

    [Fact]
    public void Extending_early_loses_nothing_because_each_step_is_added_to_the_current_deadline()
    {
        var early = DeletedAtT();
        var late = DeletedAtT();
        var limit = Limit();

        _ = early.TryExtendUndo(Deleted, limit);
        _ = late.TryExtendUndo(Deleted + Duration.FromSeconds(59), limit);

        early.UndoUntil.Should().Be(late.UndoUntil).And.Be(Deleted + Duration.FromSeconds(120));
    }

    [Fact]
    public void An_extension_at_or_after_the_deadline_is_expired_and_changes_nothing()
    {
        var atDeadline = DeletedAtT();
        var afterDeadline = DeletedAtT();
        var limit = Limit();

        atDeadline.TryExtendUndo(Deleted + Duration.FromSeconds(60), limit).Should().Be(ExtendOutcome.Expired, "the deadline itself is too late");
        afterDeadline.TryExtendUndo(Deleted + Duration.FromSeconds(61), limit).Should().Be(ExtendOutcome.Expired);

        atDeadline.UndoUntil.Should().Be(Deleted + Duration.FromSeconds(60));
        atDeadline.UndoExtensions.Should().Be(0);
        afterDeadline.UndoExtensions.Should().Be(0);
    }

    [Fact]
    public void An_extension_just_before_the_deadline_succeeds()
    {
        var transaction = DeletedAtT();

        transaction.TryExtendUndo(Deleted + Duration.FromMilliseconds(59_900), Limit()).Should().Be(ExtendOutcome.Extended);
    }

    [Fact]
    public void After_ten_extensions_an_undo_at_10_minutes_59_point_9_seconds_restores_and_at_11_minutes_is_expired()
    {
        var restored = DeletedAtT();
        var expired = DeletedAtT();
        var limit = Limit();
        for (var used = 0; used < 10; used++)
        {
            _ = restored.TryExtendUndo(Deleted, limit);
            _ = expired.TryExtendUndo(Deleted, limit);
        }

        restored.TryRestore(Deleted + Duration.FromMilliseconds((10 * 60_000) + 59_900)).Should().Be(UndoOutcome.Restored);
        expired.TryRestore(Deleted + Duration.FromMinutes(11)).Should().Be(UndoOutcome.Expired);
        restored.IsLive.Should().BeTrue();
        expired.IsLive.Should().BeFalse();
    }

    [Fact]
    public void Expired_wins_over_the_limit_once_the_deadline_has_passed()
    {
        var transaction = DeletedAtT();
        var limit = Limit();
        for (var used = 0; used < 10; used++)
        {
            _ = transaction.TryExtendUndo(Deleted, limit);
        }

        transaction.TryExtendUndo(Deleted + Duration.FromMinutes(11), limit).Should().Be(ExtendOutcome.Expired);
    }

    [Fact]
    public void A_lowered_setting_after_a_restart_refuses_a_further_extension_without_a_negative_count()
    {
        var transaction = DeletedAtT();
        for (var used = 0; used < 15; used++)
        {
            _ = transaction.TryExtendUndo(Deleted, Limit(20));
        }

        transaction.TryExtendUndo(Deleted, Limit(10)).Should().Be(ExtendOutcome.LimitReached);
        Limit(10).Left(transaction.UndoExtensions).Should().Be(0);
    }

    [Fact]
    public void A_missing_limit_is_an_argument_error()
    {
        var act = () => DeletedAtT().TryExtendUndo(Deleted, null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
