using Decisya.Modules.Ledger.Domain;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 A1 and A1b (the opening anchor and the stable order) and G2 "Backward reconstruction": the balance after
/// each transaction is a pure function. The opening balance and date are a virtual anchor, the balance at the START of the
/// opening date. A transaction dated on or after the opening date counts; an earlier one is history that changes no
/// current balance and is reconstructed backward from the anchor. Test names follow the Gherkin scenario titles. No
/// database, no host, no clock.
/// </summary>
[Trait("Category", "Unit")]
public sealed class BalancePathTests
{
    private static readonly LocalDate Opening = new(2026, 12, 1);

    private static LocalDate D(int month, int day) => new(2026, month, day);

    // ---- G1 "The balance after follows the opening-anchor rule": the worked reconstruction ----

    [Fact]
    public void The_balance_after_follows_the_opening_anchor_rule_for_two_history_lines()
    {
        // Opening balance 100000 dated 2026-12-01, a spending of 4550 dated 2026-11-30, an income of 1000 dated 2026-11-29.
        var path = BalancePath.Compute(100000, Opening, [(D(11, 29), 1000L), (D(11, 30), -4550L)]);

        path.Should().Equal(104550L, 100000L);
    }

    [Fact]
    public void The_balance_at_the_start_of_a_history_date_is_the_anchor_minus_the_history_dated_that_day_or_later()
    {
        long[] expected = [103550L, 104550L, 100000L];

        var path = BalancePath.Compute(100000, Opening, [(D(11, 28), 50L), (D(11, 29), 1000L), (D(11, 30), -4550L)]);

        path.Should().Equal(expected);
        // The start of 2026-11-29 is the balance after the last line before it: 100000 - (1000 - 4550) = 103550.
        path[0].Should().Be(100000L - (1000L - 4550L));
    }

    [Fact]
    public void Each_line_carries_the_balance_after_it_and_the_last_counting_line_is_the_current_balance()
    {
        // Opening balance 100000 dated 2026-12-01, a spending of 4550 dated 2026-12-10, an income of 1000 dated 2026-12-12.
        var path = BalancePath.Compute(100000, Opening, [(D(12, 10), -4550L), (D(12, 12), 1000L)]);

        path.Should().Equal(95450L, 96450L);
    }

    // ---- the anchor table: before, on and after ----

    [Theory]
    [InlineData(2026, 11, 30, false)]
    [InlineData(2026, 12, 1, true)]
    [InlineData(2026, 12, 2, true)]
    [InlineData(2027, 12, 1, true)]
    [InlineData(1990, 1, 1, false)]
    public void A_transaction_counts_when_it_is_dated_on_or_after_the_opening_date(int year, int month, int day, bool counts)
    {
        BalancePath.Counts(Opening, new LocalDate(year, month, day)).Should().Be(counts);
    }

    [Fact]
    public void An_account_with_no_opening_date_counts_every_transaction()
    {
        BalancePath.Counts(null, new LocalDate(1990, 1, 1)).Should().BeTrue();
        BalancePath.Counts(null, new LocalDate(2027, 12, 12)).Should().BeTrue();
    }

    [Fact]
    public void A_transaction_before_on_and_after_the_anchor_changes_the_balance_only_from_the_anchor_on()
    {
        // before: history (-200), on the opening date (+500), after (-100).
        var path = BalancePath.Compute(100000, Opening, [(D(11, 30), -200L), (D(12, 1), 500L), (D(12, 2), -100L)]);

        path.Should().Equal(100000L, 100500L, 100400L);
        path[^1].Should().Be(100000L + 500L - 100L, "the current balance ignores the history line");
    }

    [Fact]
    public void An_account_with_no_opening_date_adds_every_line_forward_from_zero()
    {
        var path = BalancePath.Compute(0, null, [(D(1, 5), 100L), (D(2, 5), -30L)]);

        path.Should().Equal(100L, 70L);
    }

    [Fact]
    public void An_account_with_no_transaction_has_an_empty_path()
    {
        BalancePath.Compute(100000, Opening, []).Should().BeEmpty();
    }

    [Fact]
    public void Lines_on_the_same_date_follow_the_order_they_are_given_in()
    {
        // The stable order (date, created_at, id) is applied by the caller; the path follows it exactly.
        var counting = BalancePath.Compute(1000, Opening, [(D(12, 5), 10L), (D(12, 5), 20L), (D(12, 5), -5L)]);
        var history = BalancePath.Compute(1000, Opening, [(D(11, 30), 300L), (D(11, 30), -100L)]);

        counting.Should().Equal(1010L, 1030L, 1025L);
        history.Should().Equal(1100L, 1000L);
        history[^1].Should().Be(1000L, "the newest history line sits right before the anchor");
    }

    [Fact]
    public void The_balance_of_a_mixed_account_is_history_then_anchor_then_counting_in_one_path()
    {
        var path = BalancePath.Compute(
            50000,
            Opening,
            [(D(10, 1), 700L), (D(11, 15), -300L), (D(12, 1), 1000L), (D(12, 9), -250L)]);

        // After the 700 line the history that follows is -300, so 50000 - (-300) = 50300; after the -300 line nothing follows.
        path.Should().Equal(50300L, 50000L, 51000L, 50750L);
    }

    [Fact]
    public void An_overflowing_path_throws_instead_of_wrapping()
    {
        var act = () => BalancePath.Compute(long.MaxValue - 1, Opening, [(D(12, 2), 10L)]);

        act.Should().Throw<OverflowException>();
    }

    [Fact]
    public void An_overflowing_history_total_throws_instead_of_wrapping()
    {
        var act = () => BalancePath.Compute(0, Opening, [(D(11, 1), long.MaxValue), (D(11, 2), 1L)]);

        act.Should().Throw<OverflowException>();
    }

    [Fact]
    public void A_missing_list_is_an_argument_error()
    {
        var compute = () => BalancePath.Compute(0, Opening, null!);
        var page = () => BalancePath.ForPage(0, Opening, 0, 0, 0, null!);

        compute.Should().Throw<ArgumentNullException>();
        page.Should().Throw<ArgumentNullException>();
    }

    // ---- ForPage: every page value equals Compute over the whole account ----

    private static readonly (LocalDate OccurredOn, long AmountMinor)[] MixedAccount =
    [
        (new LocalDate(2026, 9, 3), 1500L),
        (new LocalDate(2026, 10, 20), -420L),
        (new LocalDate(2026, 11, 30), 77L),
        (new LocalDate(2026, 11, 30), -1000L),
        (new LocalDate(2026, 12, 1), 2500L),
        (new LocalDate(2026, 12, 1), -300L),
        (new LocalDate(2026, 12, 4), 10L),
        (new LocalDate(2026, 12, 4), 20L),
        (new LocalDate(2026, 12, 9), -5000L),
        (new LocalDate(2026, 12, 12), 125L),
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(10)]
    [InlineData(100)]
    public void Every_page_balance_equals_the_whole_path_whatever_the_page_size(int pageSize)
    {
        const long anchor = 100000;
        var whole = BalancePath.Compute(anchor, Opening, MixedAccount);
        var countingNet = MixedAccount.Where(i => BalancePath.Counts(Opening, i.OccurredOn)).Sum(i => i.AmountMinor);

        var newestFirst = MixedAccount.Select((item, index) => (item, index)).Reverse().ToList();
        var seen = 0;
        for (var offset = 0; offset < newestFirst.Count; offset += pageSize)
        {
            var newer = newestFirst.Take(offset).ToList();
            var page = newestFirst.Skip(offset).Take(pageSize).ToList();

            var values = BalancePath.ForPage(
                anchor,
                Opening,
                countingNet,
                newer.Where(n => BalancePath.Counts(Opening, n.item.OccurredOn)).Sum(n => n.item.AmountMinor),
                newer.Where(n => !BalancePath.Counts(Opening, n.item.OccurredOn)).Sum(n => n.item.AmountMinor),
                [.. page.Select(p => p.item)]);

            values.Should().Equal(page.Select(p => whole[p.index]));
            seen += page.Count;
        }

        seen.Should().Be(MixedAccount.Length, "every line is on exactly one page");
    }

    [Fact]
    public void The_first_page_of_a_counting_account_starts_at_the_current_balance()
    {
        // 100000 + 125 - 5000 + 30 + 2200 = 97355 is the current balance; the newest line shows it.
        const long anchor = 100000;
        var countingNet = MixedAccount.Where(i => BalancePath.Counts(Opening, i.OccurredOn)).Sum(i => i.AmountMinor);

        var values = BalancePath.ForPage(anchor, Opening, countingNet, 0, 0, [(new LocalDate(2026, 12, 12), 125L)]);

        values.Should().Equal(anchor + countingNet);
    }

    [Fact]
    public void A_page_of_history_lines_reconstructs_backward_from_the_anchor()
    {
        // Newest first: the two history lines of 2026-11-30 (the -1000 line was created after the +77 line).
        var values = BalancePath.ForPage(
            100000,
            Opening,
            0,
            0,
            0,
            [(new LocalDate(2026, 11, 30), -1000L), (new LocalDate(2026, 11, 30), 77L)]);

        values.Should().Equal(100000L, 101000L);
    }

    [Fact]
    public void An_overflowing_page_throws_instead_of_wrapping()
    {
        var act = () => BalancePath.ForPage(long.MaxValue, Opening, 10, 0, 0, [(new LocalDate(2026, 12, 2), 10L)]);

        act.Should().Throw<OverflowException>();
    }
}
