using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Endpoints;
using Decisya.SharedKernel;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G2 D6 and D7: the shape checks the two new endpoints run after parsing and before any database access.
/// <c>BalanceAdjustmentInput.Read</c> checks, in this order, the new balance's currency, its amount range, the expected
/// balance's currency, its amount range, then the equality of the two currencies. <c>TransactionInput.ReadAdjustment</c>
/// is the #413 order without payee and note: account id, direction, currency, amount range, date shape. No database, no host.
/// The HTTP half (status, generic body, nothing stored) is the Api integration tests.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerBalanceAdjustmentInputTests
{
    private static readonly string AccountId = "0197c8a0-0000-7000-8000-000000000001";

    private static MoneyDto Eur(long minor) => new(minor, "EUR");

    // ---- BalanceAdjustmentInput.Read ----

    [Theory]
    [InlineData(125000L, 100000L)]
    [InlineData(0L, 0L)]
    [InlineData(-4500L, 700L)]
    [InlineData(MoneyDto.MaxAmountMinor, MoneyDto.MinAmountMinor)]
    [InlineData(MoneyDto.MinAmountMinor, MoneyDto.MaxAmountMinor)]
    public void Two_balances_in_range_in_one_currency_are_read_in_minor_units(long newMinor, long expectedMinor)
    {
        var error = BalanceAdjustmentInput.Read(Eur(newMinor), Eur(expectedMinor), out var newMoney, out var expectedMoney);

        error.Should().BeNull();
        newMoney.ToMinorUnits().Should().Be(newMinor);
        newMoney.Currency.Code.Should().Be("EUR");
        expectedMoney.ToMinorUnits().Should().Be(expectedMinor);
        expectedMoney.Currency.Code.Should().Be("EUR");
    }

    [Theory]
    [InlineData("JPY", 5000L, 4000L)]
    [InlineData("KWD", 1500000L, -2L)]
    public void Minor_units_follow_the_currencys_own_exponent(string code, long newMinor, long expectedMinor)
    {
        var error = BalanceAdjustmentInput.Read(new MoneyDto(newMinor, code), new MoneyDto(expectedMinor, code), out var newMoney, out var expectedMoney);

        error.Should().BeNull();
        newMoney.ToMinorUnits().Should().Be(newMinor);
        expectedMoney.ToMinorUnits().Should().Be(expectedMinor);
        newMoney.Currency.Code.Should().Be(code);
    }

    [Theory]
    [InlineData("eur")]
    [InlineData("EURO")]
    [InlineData("EU")]
    [InlineData("XXX")]
    [InlineData("")]
    [InlineData(" EUR")]
    public void An_invalid_new_balance_currency_is_refused_with_currency_invalid(string code)
    {
        var error = BalanceAdjustmentInput.Read(new MoneyDto(100, code), Eur(100), out var newMoney, out var expectedMoney);

        error.Should().Be(LedgerErrorCodes.CurrencyInvalid);
        newMoney.Should().Be(default(Money));
        expectedMoney.Should().Be(default(Money));
    }

    [Theory]
    [InlineData(MoneyDto.MaxAmountMinor + 1)]
    [InlineData(MoneyDto.MinAmountMinor - 1)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void A_new_balance_outside_the_wire_range_is_refused_with_amount_invalid(long minor)
    {
        var error = BalanceAdjustmentInput.Read(Eur(minor), Eur(100), out var newMoney, out var expectedMoney);

        error.Should().Be(LedgerErrorCodes.AmountInvalid);
        newMoney.Should().Be(default(Money));
        expectedMoney.Should().Be(default(Money));
    }

    [Theory]
    [InlineData("eur")]
    [InlineData("EURO")]
    [InlineData("XXX")]
    public void An_invalid_expected_balance_currency_is_refused_with_currency_invalid(string code)
    {
        var error = BalanceAdjustmentInput.Read(Eur(100), new MoneyDto(100, code), out _, out _);

        error.Should().Be(LedgerErrorCodes.CurrencyInvalid);
    }

    [Theory]
    [InlineData(MoneyDto.MaxAmountMinor + 1)]
    [InlineData(MoneyDto.MinAmountMinor - 1)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void An_expected_balance_outside_the_wire_range_is_refused_with_amount_invalid(long minor)
    {
        var error = BalanceAdjustmentInput.Read(Eur(100), Eur(minor), out var newMoney, out var expectedMoney);

        error.Should().Be(LedgerErrorCodes.AmountInvalid);
        newMoney.Should().Be(default(Money));
        expectedMoney.Should().Be(default(Money));
    }

    [Fact]
    public void Two_valid_balances_in_two_currencies_are_refused_with_currency_mismatch()
    {
        var error = BalanceAdjustmentInput.Read(Eur(100), new MoneyDto(100, "USD"), out var newMoney, out var expectedMoney);

        error.Should().Be(LedgerErrorCodes.CurrencyMismatch);
        newMoney.Should().Be(default(Money));
        expectedMoney.Should().Be(default(Money));
    }

    [Fact]
    public void The_new_balances_currency_is_checked_before_its_amount()
    {
        var error = BalanceAdjustmentInput.Read(new MoneyDto(long.MaxValue, "eur"), Eur(100), out _, out _);

        error.Should().Be(LedgerErrorCodes.CurrencyInvalid);
    }

    [Fact]
    public void The_new_balances_amount_is_checked_before_the_expected_balances_currency()
    {
        var error = BalanceAdjustmentInput.Read(Eur(long.MaxValue), new MoneyDto(100, "eur"), out _, out _);

        error.Should().Be(LedgerErrorCodes.AmountInvalid);
    }

    [Fact]
    public void The_expected_balances_currency_is_checked_before_its_amount()
    {
        var error = BalanceAdjustmentInput.Read(Eur(100), new MoneyDto(long.MaxValue, "eur"), out _, out _);

        error.Should().Be(LedgerErrorCodes.CurrencyInvalid);
    }

    [Fact]
    public void An_expected_balances_amount_is_checked_before_the_currencies_are_compared()
    {
        var error = BalanceAdjustmentInput.Read(Eur(100), new MoneyDto(long.MaxValue, "USD"), out _, out _);

        error.Should().Be(LedgerErrorCodes.AmountInvalid);
    }

    // ---- TransactionInput.ReadAdjustment ----

    [Theory]
    [InlineData("income", 1L)]
    [InlineData("spending", 2500L)]
    [InlineData("income", TransactionLimits.MaxAmountMinor)]
    public void A_valid_adjustment_edit_body_is_read_into_its_fields(string direction, long minor)
    {
        var error = TransactionInput.ReadAdjustment(AccountId, "2026-12-15", direction, Eur(minor), out var fields);

        error.Should().BeNull();
        fields.AccountId.Should().Be(Guid.Parse(AccountId));
        fields.Date.Should().Be(new LocalDate(2026, 12, 15));
        fields.Direction.Should().Be(direction == "income" ? TransactionDirection.Income : TransactionDirection.Spending);
        fields.Amount.ToMinorUnits().Should().Be(minor);
        fields.Amount.Currency.Code.Should().Be("EUR");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("0197C8A000007000800000000000000X")]
    [InlineData("{0197c8a0-0000-7000-8000-000000000001}")]
    [InlineData("0197c8a00000700080000000000000001")]
    public void An_account_id_that_is_not_a_non_empty_hyphenated_guid_is_refused_with_body_invalid(string accountId)
    {
        var error = TransactionInput.ReadAdjustment(accountId, "2026-12-15", "income", Eur(100), out var fields);

        error.Should().Be(LedgerErrorCodes.BodyInvalid);
        fields.Should().Be(default(TransactionInput.AdjustmentFields));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Income")]
    [InlineData("INCOME")]
    [InlineData(" income")]
    [InlineData("transfer")]
    public void A_direction_that_is_not_exactly_income_or_spending_is_refused_with_direction_invalid(string direction)
    {
        var error = TransactionInput.ReadAdjustment(AccountId, "2026-12-15", direction, Eur(100), out var fields);

        error.Should().Be(LedgerErrorCodes.DirectionInvalid);
        fields.Should().Be(default(TransactionInput.AdjustmentFields));
    }

    [Theory]
    [InlineData("eur")]
    [InlineData("EURO")]
    [InlineData("XXX")]
    public void An_invalid_currency_is_refused_with_currency_invalid(string code)
    {
        var error = TransactionInput.ReadAdjustment(AccountId, "2026-12-15", "income", new MoneyDto(100, code), out _);

        error.Should().Be(LedgerErrorCodes.CurrencyInvalid);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(TransactionLimits.MaxAmountMinor + 1)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void An_amount_outside_1_to_the_largest_is_refused_with_amount_invalid(long minor)
    {
        var error = TransactionInput.ReadAdjustment(AccountId, "2026-12-15", "income", Eur(minor), out _);

        error.Should().Be(LedgerErrorCodes.AmountInvalid);
    }

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("2026-02-30")]
    [InlineData("15/12/2026")]
    [InlineData("2026-1-1")]
    [InlineData("20261215")]
    [InlineData("2026-12-15T00:00:00Z")]
    [InlineData("not a date")]
    [InlineData("")]
    public void A_date_that_is_not_a_strict_ISO_calendar_date_is_refused_with_transaction_date_invalid(string date)
    {
        var error = TransactionInput.ReadAdjustment(AccountId, date, "income", Eur(100), out var fields);

        error.Should().Be(LedgerErrorCodes.TransactionDateInvalid);
        fields.Should().Be(default(TransactionInput.AdjustmentFields));
    }

    [Fact]
    public void The_adjustment_edit_order_is_account_id_then_direction_then_currency_then_amount_then_date()
    {
        // Each case is wrong in every field after the one under test, so only the first error can be the answer.
        TransactionInput.ReadAdjustment("bad", "bad", "bad", new MoneyDto(0, "bad"), out _)
            .Should().Be(LedgerErrorCodes.BodyInvalid);
        TransactionInput.ReadAdjustment(AccountId, "bad", "bad", new MoneyDto(0, "bad"), out _)
            .Should().Be(LedgerErrorCodes.DirectionInvalid);
        TransactionInput.ReadAdjustment(AccountId, "bad", "income", new MoneyDto(0, "bad"), out _)
            .Should().Be(LedgerErrorCodes.CurrencyInvalid);
        TransactionInput.ReadAdjustment(AccountId, "bad", "income", new MoneyDto(0, "EUR"), out _)
            .Should().Be(LedgerErrorCodes.AmountInvalid);
        TransactionInput.ReadAdjustment(AccountId, "bad", "income", new MoneyDto(1, "EUR"), out _)
            .Should().Be(LedgerErrorCodes.TransactionDateInvalid);
    }

    [Fact]
    public void The_adjustment_edit_reader_never_reports_a_payee_or_a_note_error()
    {
        // The body has neither member (A16); the reader has no parameter for them and so no code for them.
        var codes = new[]
        {
            TransactionInput.ReadAdjustment("bad", "bad", "bad", new MoneyDto(0, "bad"), out _),
            TransactionInput.ReadAdjustment(AccountId, "bad", "bad", new MoneyDto(0, "bad"), out _),
            TransactionInput.ReadAdjustment(AccountId, "bad", "income", new MoneyDto(0, "bad"), out _),
            TransactionInput.ReadAdjustment(AccountId, "bad", "income", new MoneyDto(0, "EUR"), out _),
            TransactionInput.ReadAdjustment(AccountId, "bad", "income", new MoneyDto(1, "EUR"), out _),
        };

        codes.Should().NotContain(LedgerErrorCodes.PayeeInvalid).And.NotContain(LedgerErrorCodes.NoteInvalid);
    }
}
