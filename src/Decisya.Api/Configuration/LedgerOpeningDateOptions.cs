using System.Globalization;
using Decisya.Modules.Ledger;
using Microsoft.Extensions.Options;

namespace Decisya.Api.Configuration;

/// <summary>
/// <c>Ledger:OpeningDateMaxDaysAhead</c> (issue #393, G2 "The setting"): the largest number of whole days an opening
/// date may lie after the server's UTC date. Default 180 when the key is absent, bounds 1 to 366, digits only. It is
/// read once at start-up and not a secret. A bad value stops the host through <c>ValidateOnStart</c>; the message
/// names the key and never the value (M393-05). The Ledger module reads no configuration: the Api passes the value in.
/// </summary>
internal sealed class LedgerOpeningDateOptions
{
    /// <summary>The configuration key, as named in the validation message (never its value).</summary>
    internal const string MaxDaysAheadKey = "Ledger:OpeningDateMaxDaysAhead";

    public int MaxDaysAhead { get; set; } = LedgerModule.OpeningDateMaxDaysAheadDefault;

    /// <summary>
    /// True when the key is present but is not a whole number within the bounds. <see cref="MaxDaysAhead"/> is then 0,
    /// so a path that skipped validation would throw in the Ledger limit factory rather than run on a default.
    /// </summary>
    public bool ValueIsInvalid { get; set; }
}

/// <summary>Reads the key by hand (never a binder, whose exception would quote the value).</summary>
internal sealed class LedgerOpeningDateOptionsSetup(IConfiguration configuration) : IConfigureOptions<LedgerOpeningDateOptions>
{
    public void Configure(LedgerOpeningDateOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var raw = configuration[LedgerOpeningDateOptions.MaxDaysAheadKey];
        if (raw is null)
        {
            options.MaxDaysAhead = LedgerModule.OpeningDateMaxDaysAheadDefault;
            options.ValueIsInvalid = false;
            return;
        }

        // ASCII digits only: no sign, space, fraction, grouping or letters. Leading zeros are accepted.
        if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var days)
            && days is >= LedgerModule.OpeningDateMaxDaysAheadMin and <= LedgerModule.OpeningDateMaxDaysAheadMax)
        {
            options.MaxDaysAhead = days;
            options.ValueIsInvalid = false;
            return;
        }

        options.MaxDaysAhead = 0;
        options.ValueIsInvalid = true;
    }
}

/// <summary>Fails start-up when the value is not a whole number from 1 to 366. Names the key only.</summary>
internal sealed class LedgerOpeningDateOptionsValidator : IValidateOptions<LedgerOpeningDateOptions>
{
    public ValidateOptionsResult Validate(string? name, LedgerOpeningDateOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.ValueIsInvalid
            || options.MaxDaysAhead < LedgerModule.OpeningDateMaxDaysAheadMin
            || options.MaxDaysAhead > LedgerModule.OpeningDateMaxDaysAheadMax)
        {
            return ValidateOptionsResult.Fail(
                $"{LedgerOpeningDateOptions.MaxDaysAheadKey} must be a whole number of days from "
                + $"{LedgerModule.OpeningDateMaxDaysAheadMin} to {LedgerModule.OpeningDateMaxDaysAheadMax}.");
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>Registration of the opening-date setting.</summary>
public static class LedgerOpeningDateOptionsExtensions
{
    /// <summary>Registers the options, their setup and validator, and <c>ValidateOnStart</c>.</summary>
    public static IServiceCollection AddLedgerOpeningDateOptions(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<LedgerOpeningDateOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<LedgerOpeningDateOptions>, LedgerOpeningDateOptionsSetup>();
        services.AddSingleton<IValidateOptions<LedgerOpeningDateOptions>, LedgerOpeningDateOptionsValidator>();
        return services;
    }

    /// <summary>The value <c>AddLedgerModule</c> receives, resolved at first use (after the start-up validation).</summary>
    internal static int MaxDaysAheadFrom(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<IOptions<LedgerOpeningDateOptions>>().Value.MaxDaysAhead;
    }
}
