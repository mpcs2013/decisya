using System.Reflection;
using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #413, G1 "Limits confirmed" and G2 R-413-15: the transaction limits are product rules held in one place as
/// constants (amount 1 to 2^53 - 1 minor units, dates 1990-01-01 to the server's UTC date + 365 days, payee 1 to 80, note 0
/// to 500, request body at most 8 KB, a 60-second undo window), and the range of an amount is the wire's range
/// (ADR-0027). No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class TransactionLimitsTests
{
    private const BindingFlags AllStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly;

    // ---- R-413-15: the values, by reflection ----

    [Fact]
    public void TransactionLimits_holds_exactly_the_decided_values()
    {
        typeof(TransactionLimits).GetFields(AllStatic).Select(f => f.Name).Should().BeEquivalentTo(
            "MaxAmountMinor", "MinDate", "MaxDaysAhead", "UndoWindow", "MaxRequestBodyBytes");

        TransactionLimits.MaxAmountMinor.Should().Be(9_007_199_254_740_991L);
        TransactionLimits.MinDate.Should().Be(new LocalDate(1990, 1, 1));
        TransactionLimits.MaxDaysAhead.Should().Be(365);
        TransactionLimits.UndoWindow.Should().Be(Duration.FromSeconds(60));
        TransactionLimits.MaxRequestBodyBytes.Should().Be(8192);
        PayeeName.MaxLength.Should().Be(80);
        TransactionNote.MaxLength.Should().Be(500);
    }

    [Fact]
    public void The_largest_amount_equals_the_wires_largest_amount_and_2_pow_53_minus_1()
    {
        TransactionLimits.MaxAmountMinor.Should().Be(MoneyDto.MaxAmountMinor);
        TransactionLimits.MaxAmountMinor.Should().Be((1L << 53) - 1);
    }

    // ---- the dates ----

    [Theory]
    [InlineData(1990, 1, 1, true)]
    [InlineData(1989, 12, 31, false)]
    [InlineData(1, 1, 1, false)]
    [InlineData(2026, 12, 12, true)]
    [InlineData(2026, 12, 13, true)]
    [InlineData(2027, 12, 12, true)]
    [InlineData(2027, 12, 13, false)]
    [InlineData(9999, 12, 31, false)]
    public void A_date_is_allowed_from_1990_01_01_up_to_today_plus_365_days(int year, int month, int day, bool allowed)
    {
        TransactionLimits.DateAllowed(new LocalDate(year, month, day), new LocalDate(2026, 12, 12)).Should().Be(allowed);
    }

    [Theory]
    [InlineData(2026, 12, 12)]
    [InlineData(2027, 12, 12)]
    [InlineData(2028, 2, 29)]
    [InlineData(2027, 3, 1)]
    public void The_last_allowed_date_is_exactly_365_days_after_the_servers_date_leap_years_included(int year, int month, int day)
    {
        var today = new LocalDate(year, month, day);
        var last = today.PlusDays(365);

        TransactionLimits.DateAllowed(last, today).Should().BeTrue();
        TransactionLimits.DateAllowed(last.PlusDays(1), today).Should().BeFalse();
        TransactionLimits.DateAllowed(today, today).Should().BeTrue();
    }

    [Fact]
    public void The_earliest_date_is_fixed_whatever_today_is()
    {
        var today = new LocalDate(2040, 6, 1);

        TransactionLimits.DateAllowed(TransactionLimits.MinDate, today).Should().BeTrue();
        TransactionLimits.DateAllowed(TransactionLimits.MinDate.PlusDays(-1), today).Should().BeFalse();
    }

    [Fact]
    public void The_boundary_follows_the_UTC_date_of_the_instant_at_midnight()
    {
        var beforeMidnight = LedgerToday.From(Instant.FromUtc(2026, 12, 12, 23, 59, 59));
        var atMidnight = LedgerToday.From(Instant.FromUtc(2026, 12, 13, 0, 0, 0));
        var edge = new LocalDate(2027, 12, 12);
        var beyond = new LocalDate(2027, 12, 13);

        TransactionLimits.DateAllowed(beyond, beforeMidnight).Should().BeFalse();
        TransactionLimits.DateAllowed(edge, beforeMidnight).Should().BeTrue();
        TransactionLimits.DateAllowed(beyond, atMidnight).Should().BeTrue("at 00:00:00 UTC the server's date is 2026-12-13");
    }

    // ---- the direction ----

    [Theory]
    [InlineData("income", true)]
    [InlineData("spending", false)]
    public void The_direction_is_exactly_income_or_spending(string text, bool isIncome)
    {
        TransactionDirectionText.TryParse(text, out var direction).Should().BeTrue();

        direction.Should().Be(isIncome ? TransactionDirection.Income : TransactionDirection.Spending);
    }

    [Theory]
    [InlineData("Income")]
    [InlineData("SPENDING")]
    [InlineData(" income")]
    [InlineData("spending ")]
    [InlineData("expense")]
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_direction_text_is_refused(string? text)
    {
        TransactionDirectionText.TryParse(text, out var direction).Should().BeFalse();

        direction.Should().Be(default(TransactionDirection));
    }

    [Theory]
    [InlineData(true, 1250L, 1250L)]
    [InlineData(false, 1250L, -1250L)]
    public void Income_is_stored_positive_and_spending_negative(bool isIncome, long absolute, long signedAmount)
    {
        var direction = isIncome ? TransactionDirection.Income : TransactionDirection.Spending;

        TransactionDirectionText.Signed(direction, absolute).Should().Be(signedAmount);
    }

    [Theory]
    [InlineData(1L, "income")]
    [InlineData(-1L, "spending")]
    [InlineData(TransactionLimits.MaxAmountMinor, "income")]
    [InlineData(-TransactionLimits.MaxAmountMinor, "spending")]
    public void The_wire_direction_follows_the_sign_of_the_stored_amount(long signedAmount, string expected)
    {
        TransactionDirectionText.ToWire(signedAmount).Should().Be(expected);
        TransactionDirections.Income.Should().Be("income");
        TransactionDirections.Spending.Should().Be("spending");
    }
}
