using Decisya.Modules.Ledger.Domain;
using Decisya.SharedKernel;
using Decisya.SharedKernel.Tenancy;
using NodaTime;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #393, G1 Story 2 and G2 "API surface" at the domain level: an account's opening balance and date are corrected as
/// a pair, a correction that restates the stored pair is "unchanged" (so every success is one audit record), and an
/// account that holds a transaction is never changed. A currency mismatch or a broken pair is a programming error here,
/// because the endpoint and the handler have refused both before. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class AccountOpeningCorrectionDomainTests
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 7, 9, 0);
    private static readonly LocalDate Stored = new(2026, 12, 1);

    private static Money Minor(long minor, string code) => Money.FromMinorUnits(minor, Currency.FromCode(code));

    private static Account Open(string code = "EUR", long? minor = 125000)
    {
        AccountName.TryCreate("Everyday", out var name).Should().BeTrue();
        return Account.Open(
            Tenant, name, Currency.FromCode(code), minor is { } m ? Minor(m, code) : null, minor is null ? null : Stored, Now);
    }

    [Fact]
    public void The_owner_corrects_the_opening_balance_and_date()
    {
        var account = Open();

        var corrected = account.TryCorrectOpening(Minor(98000, "EUR"), new LocalDate(2026, 11, 15), holdsTransaction: false);

        corrected.Should().BeTrue();
        account.OpeningBalanceMinor.Should().Be(98000);
        account.OpeningDate.Should().Be(new LocalDate(2026, 11, 15));
        account.Currency.Code.Should().Be("EUR");
        account.Name.Should().Be("Everyday");
        account.BalanceWith(0).ToMinorUnits().Should().Be(98000);
    }

    [Fact]
    public void A_negative_opening_balance_is_allowed()
    {
        var account = Open();

        account.TryCorrectOpening(Minor(-4550, "EUR"), Stored, holdsTransaction: false).Should().BeTrue();

        account.OpeningBalanceMinor.Should().Be(-4550);
    }

    [Fact]
    public void Restating_neither_clears_the_opening_balance_to_zero_with_no_date()
    {
        var account = Open();

        account.TryCorrectOpening(null, null, holdsTransaction: false).Should().BeTrue();

        account.OpeningBalanceMinor.Should().Be(0);
        account.OpeningDate.Should().BeNull();
        account.OpeningBalance.Currency.Code.Should().Be("EUR");
    }

    [Fact]
    public void An_account_that_holds_a_transaction_cannot_be_corrected_and_nothing_changes()
    {
        var account = Open();

        var corrected = account.TryCorrectOpening(Minor(1, "EUR"), new LocalDate(2026, 11, 15), holdsTransaction: true);

        corrected.Should().BeFalse();
        account.OpeningBalanceMinor.Should().Be(125000);
        account.OpeningDate.Should().Be(Stored);
    }

    [Fact]
    public void A_correction_that_changes_nothing_is_recognised_as_unchanged()
    {
        var account = Open();

        account.OpeningEquals(Minor(125000, "EUR"), Stored).Should().BeTrue();
    }

    [Theory]
    [InlineData(125001L, 2026, 12, 1)]
    [InlineData(125000L, 2026, 12, 2)]
    [InlineData(98000L, 2026, 11, 15)]
    public void A_correction_that_restates_a_different_balance_or_date_is_not_unchanged(long minor, int year, int month, int day)
    {
        Open().OpeningEquals(Minor(minor, "EUR"), new LocalDate(year, month, day)).Should().BeFalse();
    }

    [Fact]
    public void Clearing_an_account_that_has_no_opening_balance_is_unchanged_and_clearing_one_that_has_is_not()
    {
        Open(minor: null).OpeningEquals(null, null).Should().BeTrue();
        Open().OpeningEquals(null, null).Should().BeFalse();
    }

    [Fact]
    public void An_opening_balance_in_another_currency_than_the_account_is_a_programming_error()
    {
        var account = Open();

        var correct = () => account.TryCorrectOpening(Minor(1, "USD"), Stored, holdsTransaction: false);
        var compare = () => account.OpeningEquals(Minor(1, "USD"), Stored);

        correct.Should().Throw<ArgumentException>();
        compare.Should().Throw<ArgumentException>();
        account.OpeningBalanceMinor.Should().Be(125000, "a refused correction changes nothing");
    }

    [Fact]
    public void A_balance_without_a_date_or_a_date_without_a_balance_is_a_programming_error()
    {
        var account = Open();

        var balanceOnly = () => account.TryCorrectOpening(Minor(1, "EUR"), null, holdsTransaction: false);
        var dateOnly = () => account.TryCorrectOpening(null, Stored, holdsTransaction: false);

        balanceOnly.Should().Throw<ArgumentException>();
        dateOnly.Should().Throw<ArgumentException>();
        account.OpeningBalanceMinor.Should().Be(125000);
        account.OpeningDate.Should().Be(Stored);
    }
}
