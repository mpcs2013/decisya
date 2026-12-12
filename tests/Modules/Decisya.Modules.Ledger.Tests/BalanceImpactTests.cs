using Decisya.Modules.Ledger.Domain;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G2 "Range check on every write" (A3, A8b): every balance of an account's path, the current balance included,
/// must stay within plus or minus 2^53 - 1, so that ADR-0027's "an out-of-range amount is a defect" stays unreachable.
/// The fast path (triangle inequality) and the exact path (the whole stable-ordered path) are pure. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BalanceImpactTests
{
    private const long Max = 9_007_199_254_740_991;

    private static readonly LocalDate Opening = new(2026, 12, 1);
    private static readonly LocalDate Day1 = new(2026, 12, 2);
    private static readonly LocalDate Day2 = new(2026, 12, 3);
    private static readonly Instant T1 = Instant.FromUtc(2026, 12, 12, 9, 0, 0);
    private static readonly Instant T2 = Instant.FromUtc(2026, 12, 12, 9, 0, 1);
    private static readonly Instant T3 = Instant.FromUtc(2026, 12, 12, 9, 0, 2);

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:D12}");

    private static PathItem Item(LocalDate date, Instant created, int id, long amount) => new(date, created, Id(id), amount);

    // ---- the range ----

    [Theory]
    [InlineData(0L, true)]
    [InlineData(Max, true)]
    [InlineData(-Max, true)]
    [InlineData(Max + 1, false)]
    [InlineData(-Max - 1, false)]
    [InlineData(long.MaxValue, false)]
    [InlineData(long.MinValue, false)]
    public void A_balance_is_in_range_up_to_2_pow_53_minus_1_either_way(long value, bool inRange)
    {
        BalanceImpact.InRange(value).Should().Be(inRange);
    }

    [Fact]
    public void The_largest_balance_equals_the_largest_amount()
    {
        TransactionLimits.MaxAmountMinor.Should().Be(Max);
        Max.Should().Be((1L << 53) - 1);
    }

    // ---- the fast path ----

    [Theory]
    [InlineData(0L, 0, 1L, true)]
    [InlineData(1000L, 2000, 500L, true)]
    [InlineData(-1000L, 2000, -500L, true)]
    public void The_fast_path_holds_when_the_magnitudes_are_small(long anchor, int sum, long written, bool holds)
    {
        BalanceImpact.FastPathHolds(anchor, sum, written).Should().Be(holds);
    }

    [Fact]
    public void The_fast_path_holds_exactly_at_the_limit_and_fails_one_over()
    {
        BalanceImpact.FastPathHolds(0, Max - 10, 10).Should().BeTrue();
        BalanceImpact.FastPathHolds(0, Max - 10, 11).Should().BeFalse();
        BalanceImpact.FastPathHolds(-5, 5, -(Max - 10)).Should().BeTrue();
        BalanceImpact.FastPathHolds(-5, 6, -(Max - 10)).Should().BeFalse();
    }

    [Fact]
    public void The_fast_path_uses_magnitudes_so_opposite_signs_do_not_cancel()
    {
        // +Max live and a written -Max would net to 0, but the path could still touch Max: the fast path says no.
        BalanceImpact.FastPathHolds(0, Max, -Max).Should().BeFalse();
    }

    [Fact]
    public void The_fast_path_never_overflows_on_a_huge_sum()
    {
        BalanceImpact.FastPathHolds(long.MinValue, decimal.MaxValue / 4, long.MaxValue).Should().BeFalse();
    }

    // ---- the exact path ----

    [Fact]
    public void An_empty_account_with_a_small_write_is_in_range()
    {
        BalanceImpact.PathInRange(1000, Opening, [], null, Item(Day1, T1, 1, -250)).Should().BeTrue();
    }

    [Fact]
    public void A_write_that_leaves_the_current_balance_out_of_range_is_refused()
    {
        BalanceImpact.PathInRange(0, Opening, [Item(Day1, T1, 1, Max)], null, Item(Day2, T2, 2, 1)).Should().BeFalse();
    }

    [Fact]
    public void A_write_that_pushes_a_middle_balance_out_of_range_is_refused_even_when_the_current_balance_is_fine()
    {
        // +1 on the earlier date makes the line after the +Max one reach Max + 1, though the later -Max brings the end back.
        var live = new[] { Item(Day2, T2, 1, Max), Item(new LocalDate(2026, 12, 4), T3, 2, -Max) };

        BalanceImpact.PathInRange(0, Opening, live, null, Item(Day1, T1, 3, 1)).Should().BeFalse();
    }

    [Fact]
    public void The_same_write_after_the_offsetting_line_is_in_range()
    {
        var live = new[] { Item(Day2, T2, 1, Max), Item(new LocalDate(2026, 12, 4), T3, 2, -Max) };

        BalanceImpact.PathInRange(0, Opening, live, null, Item(new LocalDate(2026, 12, 5), T1, 3, 1)).Should().BeTrue();
    }

    [Fact]
    public void Removing_a_line_can_bring_a_path_back_into_range()
    {
        var live = new[] { Item(Day1, T1, 1, Max), Item(Day2, T2, 2, 5) };

        BalanceImpact.PathInRange(0, Opening, live, null, null).Should().BeFalse("the stored path already leaves the range");
        BalanceImpact.PathInRange(0, Opening, live, Id(2), null).Should().BeTrue();
    }

    [Fact]
    public void An_edit_is_a_removal_and_an_addition_of_the_same_id()
    {
        var live = new[] { Item(Day1, T1, 1, 100) };

        BalanceImpact.PathInRange(0, Opening, live, Id(1), Item(Day1, T1, 1, Max)).Should().BeTrue();
        BalanceImpact.PathInRange(1, Opening, live, Id(1), Item(Day1, T1, 1, Max)).Should().BeFalse();
    }

    [Fact]
    public void A_history_line_dated_before_the_anchor_is_reconstructed_backward_and_checked_too()
    {
        // Anchor 0. The balance after a history line is the anchor minus the history lines that follow it, so the oldest line
        // of two later +Max lines would show -2 * Max: out of range. With one later +Max line it shows -Max: in range.
        var oneLater = new[] { Item(new LocalDate(2026, 11, 28), T1, 1, Max) };
        var twoLater = new[] { Item(new LocalDate(2026, 11, 28), T1, 1, Max), Item(new LocalDate(2026, 11, 29), T1, 2, Max) };
        var oldest = Item(new LocalDate(2026, 11, 27), T1, 3, 1);

        BalanceImpact.PathInRange(0, Opening, oneLater, null, oldest).Should().BeTrue();
        BalanceImpact.PathInRange(0, Opening, twoLater, null, oldest).Should().BeFalse();
    }

    [Fact]
    public void An_anchor_out_of_range_is_never_in_range()
    {
        BalanceImpact.PathInRange(Max + 1, Opening, [], null, null).Should().BeFalse();
        BalanceImpact.PathInRange(-Max - 1, Opening, [], null, null).Should().BeFalse();
    }

    [Fact]
    public void An_overflowing_path_is_out_of_range_not_an_exception()
    {
        var live = new[] { Item(Day1, T1, 1, long.MaxValue) };

        BalanceImpact.PathInRange(0, Opening, live, null, Item(Day2, T2, 2, long.MaxValue)).Should().BeFalse();
    }

    [Fact]
    public void A_missing_live_list_is_an_argument_error()
    {
        var act = () => BalanceImpact.PathInRange(0, Opening, null!, null, null);

        act.Should().Throw<ArgumentNullException>();
    }

    // ---- the stable order inside the exact path (date, creation instant, id) ----

    [Fact]
    public void Lines_on_one_date_are_ordered_by_creation_instant_whatever_order_they_are_given_in()
    {
        // +Max, -Max, +1: in creation order the path is Max, 0, 1 (fine); with the +1 between the two it would reach Max + 1.
        var plus = Item(Day1, T1, 1, Max);
        var one = Item(Day1, T2, 2, 1);
        var minus = Item(Day1, T3, 3, -Max);
        var oneAfter = Item(Day1, T3, 2, 1);
        var minusBefore = Item(Day1, T2, 3, -Max);

        BalanceImpact.PathInRange(0, Opening, [minus, one, plus], null, null).Should().BeFalse("created +Max, +1, -Max reaches Max + 1");
        BalanceImpact.PathInRange(0, Opening, [oneAfter, minusBefore, plus], null, null).Should().BeTrue("created +Max, -Max, +1 stays inside");
    }

    [Fact]
    public void Lines_with_the_same_date_and_instant_are_ordered_by_the_ids_canonical_text()
    {
        var plus = Item(Day1, T1, 1, Max);
        var minusLast = Item(Day1, T1, 3, -Max);
        var oneMiddle = Item(Day1, T1, 2, 1);
        var oneLast = Item(Day1, T1, 4, 1);

        BalanceImpact.PathInRange(0, Opening, [oneMiddle, minusLast, plus], null, null).Should().BeFalse("ids 1, 2, 3 reach Max + 1");
        BalanceImpact.PathInRange(0, Opening, [oneLast, minusLast, plus], null, null).Should().BeTrue("ids 1, 3, 4 stay inside");
    }

    [Fact]
    public void An_earlier_date_comes_first_whatever_the_creation_instant()
    {
        // Date order: -Max, then +Max, then +Max: -Max, 0, Max (all inside). Creation order alone would run +Max, +Max first: 2 * Max (outside).
        var earlier = Item(Day1, T3, 1, -Max);
        var laterFirst = Item(Day2, T1, 2, Max);
        var laterSecond = Item(Day2, T2, 3, Max);

        BalanceImpact.PathInRange(0, Opening, [laterSecond, laterFirst, earlier], null, null).Should().BeTrue();
    }
}
