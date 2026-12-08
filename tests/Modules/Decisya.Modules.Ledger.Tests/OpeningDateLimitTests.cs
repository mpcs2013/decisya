using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Domain;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G1 Story 1 (NFR-90) and G2 D2 / D9 at the domain level: the opening-date limit is a pure rule. "Today" is
/// the UTC date of the instant it is given, the day count is a whole number of calendar days, the limit allows a date up to
/// and including today plus the limit and refuses one day more, and a restated date that equals the stored one (or is
/// absent) is never refused. Test names follow the Gherkin scenario titles. No database, no host, no clock.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OpeningDateLimitTests
{
    // The G1 examples fix the server's date at 2026-12-07.
    private static readonly LocalDate Today = new(2026, 12, 7);

    private static OpeningDateLimit Limit(int days = 180) => OpeningDateLimit.Create(days);

    // ---- the setting's bounds and constants (R-393-4) ----

    [Fact]
    public void The_default_is_180_days_and_the_bounds_are_1_to_366()
    {
        OpeningDateLimit.DefaultDays.Should().Be(180);
        OpeningDateLimit.MinDays.Should().Be(1);
        OpeningDateLimit.MaxDays.Should().Be(366);
        LedgerModule.OpeningDateMaxDaysAheadDefault.Should().Be(OpeningDateLimit.DefaultDays);
        LedgerModule.OpeningDateMaxDaysAheadMin.Should().Be(OpeningDateLimit.MinDays);
        LedgerModule.OpeningDateMaxDaysAheadMax.Should().Be(OpeningDateLimit.MaxDays);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(180)]
    [InlineData(366)]
    public void A_limit_inside_the_bounds_is_kept(int days)
    {
        Limit(days).MaxDaysAhead.Should().Be(days);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(367)]
    [InlineData(100000)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void A_limit_outside_the_bounds_throws_with_a_fixed_message_that_never_holds_the_value(int days)
    {
        var act = () => OpeningDateLimit.Create(days);

        var failure = act.Should().Throw<ArgumentOutOfRangeException>().Which;
        failure.Message.Should().NotContain(days.ToString(System.Globalization.CultureInfo.InvariantCulture));
        failure.ActualValue.Should().BeNull("the exception carries no value either");
    }

    // ---- the day count ----

    [Theory]
    [InlineData(2026, 12, 8, 1)]
    [InlineData(2027, 1, 6, 30)]
    [InlineData(2027, 6, 5, 180)]
    [InlineData(2026, 12, 19, 12)]
    public void A_future_opening_date_inside_the_limit_is_accepted_with_a_day_count(int year, int month, int day, int days)
    {
        var date = new LocalDate(year, month, day);

        OpeningDateLimit.DaysAhead(date, Today).Should().Be(days);
        Limit().Allows(date, Today).Should().BeTrue();
    }

    [Theory]
    [InlineData(2026, 12, 7)]
    [InlineData(2026, 12, 1)]
    [InlineData(2020, 1, 31)]
    [InlineData(1, 1, 1)]
    public void A_date_of_today_or_earlier_carries_no_warning(int year, int month, int day)
    {
        var date = new LocalDate(year, month, day);

        OpeningDateLimit.DaysAhead(date, Today).Should().BeNull();
        Limit().Allows(date, Today).Should().BeTrue();
    }

    [Fact]
    public void No_date_means_no_day_count()
    {
        OpeningDateLimit.DaysAhead(null, Today).Should().BeNull();
    }

    // ---- the limit ----

    [Theory]
    [InlineData(2027, 6, 6)]
    [InlineData(2027, 12, 7)]
    [InlineData(2037, 1, 1)]
    public void A_date_beyond_the_limit_is_refused(int year, int month, int day)
    {
        Limit().Allows(new LocalDate(year, month, day), Today).Should().BeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(180)]
    [InlineData(366)]
    public void A_date_up_to_and_including_today_plus_the_limit_is_accepted_and_one_day_more_is_refused(int limit)
    {
        var last = Today.PlusDays(limit);

        Limit(limit).Allows(last, Today).Should().BeTrue();
        Limit(limit).Allows(last.PlusDays(1), Today).Should().BeFalse();
        OpeningDateLimit.DaysAhead(last, Today).Should().Be(limit);
    }

    [Fact]
    public void The_limit_set_to_30_names_30_in_its_boundary()
    {
        var limit = Limit(30);

        limit.MaxDaysAhead.Should().Be(30);
        limit.Allows(new LocalDate(2027, 1, 6), Today).Should().BeTrue("30 days ahead");
        limit.Allows(new LocalDate(2027, 1, 7), Today).Should().BeFalse("31 days ahead");
    }

    // ---- today is the UTC date of the instant (G1 decision 2) ----

    [Fact]
    public void The_boundary_follows_the_servers_date_at_midnight()
    {
        var beforeMidnight = LedgerToday.From(Instant.FromUtc(2026, 12, 7, 23, 59, 59));
        var atMidnight = LedgerToday.From(Instant.FromUtc(2026, 12, 8, 0, 0, 0));

        beforeMidnight.Should().Be(new LocalDate(2026, 12, 7));
        atMidnight.Should().Be(new LocalDate(2026, 12, 8));

        var edge = new LocalDate(2027, 6, 5);
        var beyond = new LocalDate(2027, 6, 6);
        Limit().Allows(edge, beforeMidnight).Should().BeTrue();
        Limit().Allows(beyond, beforeMidnight).Should().BeFalse();
        Limit().Allows(beyond, atMidnight).Should().BeTrue("at 00:00:00 UTC the server's date is 2026-12-08");
    }

    [Fact]
    public void Today_is_the_UTC_date_whatever_the_instants_offset_in_another_zone_would_say()
    {
        // 2026-12-07 23:30 UTC is already 2026-12-08 in Tokyo; the rule uses the UTC date only.
        LedgerToday.From(Instant.FromUtc(2026, 12, 7, 23, 30)).Should().Be(new LocalDate(2026, 12, 7));
    }

    // ---- D9 (Q2 A): a restated date ----

    [Fact]
    public void A_restated_date_beyond_the_limit_that_differs_from_the_stored_one_is_refused()
    {
        var stored = new LocalDate(2026, 12, 1);
        var restated = new LocalDate(2027, 6, 6);

        Limit().AllowsRestated(restated, stored, Today).Should().BeFalse();
    }

    [Fact]
    public void A_restated_date_equal_to_the_stored_one_is_accepted_even_beyond_the_limit()
    {
        var stored = new LocalDate(2028, 1, 1);

        Limit().AllowsRestated(stored, stored, Today).Should().BeTrue();
        Limit().Allows(stored, Today).Should().BeFalse("the same date is refused on a create");
    }

    [Fact]
    public void A_restated_date_that_differs_but_lies_inside_the_limit_is_accepted()
    {
        Limit().AllowsRestated(new LocalDate(2027, 1, 6), new LocalDate(2026, 12, 1), Today).Should().BeTrue();
    }

    [Fact]
    public void A_restated_null_date_is_never_refused_whatever_is_stored()
    {
        Limit().AllowsRestated(null, new LocalDate(2037, 1, 1), Today).Should().BeTrue();
        Limit().AllowsRestated(null, null, Today).Should().BeTrue();
    }

    [Fact]
    public void A_restated_date_on_an_account_with_no_stored_date_follows_the_limit()
    {
        Limit().AllowsRestated(new LocalDate(2027, 6, 5), null, Today).Should().BeTrue();
        Limit().AllowsRestated(new LocalDate(2027, 6, 6), null, Today).Should().BeFalse();
    }

    // ---- S393-03: extreme stored dates never break the computation ----

    [Fact]
    public void The_largest_and_smallest_dates_give_a_day_count_or_none_and_never_throw()
    {
        var farFuture = new LocalDate(9999, 12, 31);
        var farPast = new LocalDate(1, 1, 1);

        var ahead = OpeningDateLimit.DaysAhead(farFuture, Today);
        ahead.Should().Be(Period.Between(Today, farFuture, PeriodUnits.Days).Days);
        ahead.Should().BeGreaterThan(366);
        OpeningDateLimit.DaysAhead(farPast, Today).Should().BeNull();
        Limit().Allows(farFuture, Today).Should().BeFalse();
        Limit().Allows(farPast, Today).Should().BeTrue();
        Limit().AllowsRestated(farFuture, farFuture, Today).Should().BeTrue();
    }
}
