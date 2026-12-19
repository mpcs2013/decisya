using Decisya.Modules.Ledger.Application;
using Decisya.Modules.Ledger.Contracts;
using Decisya.Modules.Ledger.Domain;
using Decisya.Modules.Ledger.Infrastructure;

namespace Decisya.Modules.Ledger.Tests;

/// <summary>
/// Issue #394, G2 D1 and D9: the stored text code of a transaction's kind (an explicit map, never the enum name or
/// number) and its wire text. Both round trip for every defined value, and an undefined value or an unknown stored code
/// fails with a fixed message that never echoes the value. No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerTransactionKindTests
{
    // ---- TransactionKindConverter ----

    [Theory]
    [InlineData(1, "ordinary")]
    [InlineData(2, "balance_adjustment")]
    public void The_converter_stores_each_kind_as_its_stable_text_code(int kindValue, string code)
    {
        var kind = (TransactionKind)kindValue;

        TransactionKindConverter.ToCode(kind).Should().Be(code);
        TransactionKindConverter.FromCode(code).Should().Be(kind);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_converter_round_trips_every_defined_kind_in_both_directions(int kindValue)
    {
        var kind = (TransactionKind)kindValue;
        TransactionKindConverter.FromCode(TransactionKindConverter.ToCode(kind)).Should().Be(kind);

        var converter = new TransactionKindConverter();
        var stored = converter.ConvertToProvider(kind);
        stored.Should().BeOfType<string>();
        converter.ConvertFromProvider(stored).Should().Be(kind);
    }

    [Fact]
    public void The_stored_codes_are_not_the_enum_names_or_numbers()
    {
        foreach (var kind in Enum.GetValues<TransactionKind>())
        {
            var code = TransactionKindConverter.ToCode(kind);

            code.Should().NotBe(kind.ToString());
            code.Should().NotBe(((int)kind).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(99)]
    [InlineData(-1)]
    public void An_undefined_kind_fails_in_the_converter_with_its_fixed_message_before_it_can_reach_the_database(int value)
    {
        var act = () => TransactionKindConverter.ToCode((TransactionKind)value);

        var failure = act.Should().Throw<ArgumentOutOfRangeException>().Which;
        failure.Message.Should().StartWith("The transaction kind is not defined.");
        failure.Message.Should().NotContain(value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var viaConverter = () => new TransactionKindConverter().ConvertToProvider((TransactionKind)value);
        viaConverter.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ordinary")]
    [InlineData("balanceAdjustment")]
    [InlineData("BALANCE_ADJUSTMENT")]
    [InlineData(" ordinary")]
    [InlineData("unknown-code-77")]
    public void An_unknown_stored_code_fails_with_a_fixed_message_that_never_holds_the_code(string code)
    {
        var act = () => TransactionKindConverter.FromCode(code);

        var failure = act.Should().Throw<InvalidOperationException>().Which;
        failure.Message.Should().Be("The stored transaction kind code is not recognised.");
    }

    // ---- TransactionKindText ----

    [Theory]
    [InlineData(1, "ordinary")]
    [InlineData(2, "balanceAdjustment")]
    public void The_wire_text_of_each_kind_is_the_contracts_value(int kindValue, string wire)
    {
        TransactionKindText.ToWire((TransactionKind)kindValue).Should().Be(wire);
    }

    [Fact]
    public void The_wire_text_comes_from_the_contracts_closed_set()
    {
        TransactionKindText.ToWire(TransactionKind.Ordinary).Should().Be(TransactionKinds.Ordinary);
        TransactionKindText.ToWire(TransactionKind.BalanceAdjustment).Should().Be(TransactionKinds.BalanceAdjustment);
        Enum.GetValues<TransactionKind>().Select(TransactionKindText.ToWire)
            .Should().BeEquivalentTo(TransactionKinds.Ordinary, TransactionKinds.BalanceAdjustment)
            .And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void An_undefined_kind_has_no_wire_text_and_fails_with_its_fixed_message()
    {
        var act = () => TransactionKindText.ToWire((TransactionKind)99);

        var failure = act.Should().Throw<ArgumentOutOfRangeException>().Which;
        failure.Message.Should().StartWith("The transaction kind is not defined.");
        failure.Message.Should().NotContain("99");
    }

    [Fact]
    public void The_stored_code_and_the_wire_text_of_the_adjustment_differ_by_design()
    {
        // snake_case in the table, camelCase on the wire: neither is derived from the other by accident.
        TransactionKindConverter.ToCode(TransactionKind.BalanceAdjustment)
            .Should().NotBe(TransactionKindText.ToWire(TransactionKind.BalanceAdjustment));
    }
}
