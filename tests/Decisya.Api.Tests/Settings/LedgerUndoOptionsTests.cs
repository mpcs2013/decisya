using Decisya.Api.Configuration;
using Decisya.Modules.Ledger;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Decisya.Api.Tests.Settings;

/// <summary>
/// Issue #413, G2 Q-4 A, R-413-17 and R-413-18 (unit half, G3 M413-05 (e)): the setting <c>Ledger:UndoMaxExtensions</c> is
/// ASCII digits only, a whole number from 10 to 20, 10 when absent. A present value that is not digits or is outside the
/// bounds stops start-up (<c>ValidateOnStart</c>, here its <c>IStartupValidator</c>) with an
/// <see cref="OptionsValidationException"/> whose one message names the key and the bounds and never the value. The setup
/// reads the key by hand, never through a binder whose exception would quote the value. The real Api host, the
/// <c>extensionsLeft</c> after a delete and the HTTP behaviour are the Integration half (pass B2). No database, no host.
/// </summary>
[Trait("Category", "Unit")]
public sealed class LedgerUndoOptionsTests
{
    private const string Key = "Ledger:UndoMaxExtensions";

    private const string ExpectedMessage = "Ledger:UndoMaxExtensions must be a whole number of extensions from 10 to 20.";

    private static ServiceProvider Provider(string? value)
    {
        var values = new List<KeyValuePair<string, string?>>();
        if (value is not null)
        {
            values.Add(new KeyValuePair<string, string?>(Key, value));
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLedgerUndoOptions();
        return services.BuildServiceProvider();
    }

    // ---- the key and the message ----

    [Fact]
    public void The_key_is_Ledger_UndoMaxExtensions_and_the_message_is_built_from_the_bounds()
    {
        LedgerUndoOptions.MaxExtensionsKey.Should().Be(Key);

        var built = $"{LedgerUndoOptions.MaxExtensionsKey} must be a whole number of extensions from "
            + $"{LedgerModule.UndoMaxExtensionsMin} to {LedgerModule.UndoMaxExtensionsMax}.";
        built.Should().Be(ExpectedMessage);
    }

    // ---- absent: 10 ----

    [Fact]
    public void An_absent_setting_gives_10_and_start_up_validation_passes()
    {
        using var provider = Provider(null);

        provider.GetRequiredService<IStartupValidator>().Validate();

        provider.GetRequiredService<IOptions<LedgerUndoOptions>>().Value.MaxExtensions.Should().Be(10);
        LedgerUndoOptionsExtensions.MaxExtensionsFrom(provider).Should().Be(LedgerModule.UndoMaxExtensionsDefault);
        LedgerModule.UndoMaxExtensionsDefault.Should().Be(10);
    }

    // ---- accepted: digits, 10 to 20 ----

    [Theory]
    [InlineData("10", 10)]
    [InlineData("11", 11)]
    [InlineData("15", 15)]
    [InlineData("20", 20)]
    [InlineData("010", 10)]
    [InlineData("0020", 20)]
    [InlineData("0000000012", 12)]
    public void A_whole_number_of_digits_from_10_to_20_is_accepted_leading_zeros_included(string raw, int expected)
    {
        using var provider = Provider(raw);

        provider.GetRequiredService<IStartupValidator>().Validate();

        LedgerUndoOptionsExtensions.MaxExtensionsFrom(provider).Should().Be(expected);
    }

    // ---- refused at start-up: malformed or out of range ----

    [Theory]
    [InlineData("9")]
    [InlineData("21")]
    [InlineData("0")]
    [InlineData("-10")]
    [InlineData("+10")]
    [InlineData("1e1")]
    [InlineData("ten")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 10")]
    [InlineData("10 ")]
    [InlineData("1.0")]
    [InlineData("10.0")]
    [InlineData("1,0")]
    [InlineData("1_0")]
    [InlineData("0x10")]
    [InlineData("１０")]
    [InlineData("2147483648")]
    [InlineData("99999999999999999999")]
    [InlineData("-2147483649")]
    public void A_malformed_or_out_of_range_value_stops_start_up_with_a_message_that_names_the_key_and_never_the_value(string raw)
    {
        using var provider = Provider(raw);

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        var failure = act.Should().Throw<OptionsValidationException>().Which;
        failure.Failures.Should().ContainSingle().Which.Should().Be(ExpectedMessage);
        failure.Message.Should().Be(ExpectedMessage);
        failure.Message.Should().Contain(Key).And.Contain("10").And.Contain("20");
        if (raw.Trim().Length > 3)
        {
            failure.Message.Should().NotContain(raw, "the value is never echoed");
        }
    }

    [Theory]
    [InlineData("9")]
    [InlineData("21")]
    [InlineData("ten")]
    public void The_same_refusal_comes_from_reading_the_options_so_no_path_runs_on_a_default(string raw)
    {
        using var provider = Provider(raw);

        var options = () => provider.GetRequiredService<IOptions<LedgerUndoOptions>>().Value;
        var factory = () => LedgerUndoOptionsExtensions.MaxExtensionsFrom(provider);

        options.Should().Throw<OptionsValidationException>();
        factory.Should().Throw<OptionsValidationException>();
    }

    // ---- the setup reads by hand and leaves a marker ----

    [Theory]
    [InlineData("9")]
    [InlineData("21")]
    [InlineData("ten")]
    [InlineData("")]
    public void The_setup_marks_an_invalid_value_and_sets_zero_so_the_module_factory_would_throw_rather_than_use_a_default(string raw)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new KeyValuePair<string, string?>(Key, raw)]).Build();
        var options = new LedgerUndoOptions();

        new LedgerUndoOptionsSetup(configuration).Configure(options);

        options.ValueIsInvalid.Should().BeTrue();
        options.MaxExtensions.Should().Be(0);
    }

    [Fact]
    public void The_setup_with_the_key_absent_keeps_the_default_and_no_marker()
    {
        var configuration = new ConfigurationBuilder().Build();
        var options = new LedgerUndoOptions { MaxExtensions = 0, ValueIsInvalid = true };

        new LedgerUndoOptionsSetup(configuration).Configure(options);

        options.ValueIsInvalid.Should().BeFalse();
        options.MaxExtensions.Should().Be(LedgerModule.UndoMaxExtensionsDefault);
    }

    // ---- the validator on its own ----

    [Theory]
    [InlineData(10, false, true)]
    [InlineData(15, false, true)]
    [InlineData(20, false, true)]
    [InlineData(9, false, false)]
    [InlineData(21, false, false)]
    [InlineData(0, false, false)]
    [InlineData(15, true, false)]
    [InlineData(0, true, false)]
    public void The_validator_accepts_10_to_20_without_the_marker_and_refuses_everything_else(int value, bool invalid, bool accepted)
    {
        var result = new LedgerUndoOptionsValidator().Validate(Options.DefaultName, new LedgerUndoOptions { MaxExtensions = value, ValueIsInvalid = invalid });

        result.Succeeded.Should().Be(accepted);
        if (!accepted)
        {
            result.Failures!.Should().ContainSingle().Which.Should().Be(ExpectedMessage);
        }
    }

    [Fact]
    public void Registering_the_options_with_no_service_collection_is_an_argument_error()
    {
        var act = () => LedgerUndoOptionsExtensions.AddLedgerUndoOptions(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
