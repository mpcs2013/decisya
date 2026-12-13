using System.Globalization;
using Decisya.Modules.Ledger;
using Microsoft.Extensions.Options;

namespace Decisya.Api.Configuration;

/// <summary>
/// <c>Ledger:UndoMaxExtensions</c> (issue #413, G2 Q-4 A): how many times a pending deletion's undo window may be
/// extended by 60 s. Default 10 when the key is absent, bounds 10 to 20, digits only. It is read once at start-up and
/// not a secret; a change needs a restart. A bad value stops the host through <c>ValidateOnStart</c>; the message names
/// the key and the bounds, never the value (G3 M413-05 (e)). The Ledger module reads no configuration: the Api passes
/// the value in. The same shape as <see cref="LedgerOpeningDateOptions"/>.
/// </summary>
internal sealed class LedgerUndoOptions
{
    /// <summary>The configuration key, as named in the validation message (never its value).</summary>
    internal const string MaxExtensionsKey = "Ledger:UndoMaxExtensions";

    public int MaxExtensions { get; set; } = LedgerModule.UndoMaxExtensionsDefault;

    /// <summary>
    /// True when the key is present but is not a whole number within the bounds. <see cref="MaxExtensions"/> is then 0,
    /// so a path that skipped validation would throw in the Ledger limit factory rather than run on a default.
    /// </summary>
    public bool ValueIsInvalid { get; set; }
}

/// <summary>Reads the key by hand (never a binder, whose exception would quote the value).</summary>
internal sealed class LedgerUndoOptionsSetup(IConfiguration configuration) : IConfigureOptions<LedgerUndoOptions>
{
    public void Configure(LedgerUndoOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var raw = configuration[LedgerUndoOptions.MaxExtensionsKey];
        if (raw is null)
        {
            options.MaxExtensions = LedgerModule.UndoMaxExtensionsDefault;
            options.ValueIsInvalid = false;
            return;
        }

        // ASCII digits only: no sign, space, fraction, grouping or letters. Leading zeros are accepted.
        if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var extensions)
            && extensions is >= LedgerModule.UndoMaxExtensionsMin and <= LedgerModule.UndoMaxExtensionsMax)
        {
            options.MaxExtensions = extensions;
            options.ValueIsInvalid = false;
            return;
        }

        options.MaxExtensions = 0;
        options.ValueIsInvalid = true;
    }
}

/// <summary>Fails start-up when the value is not a whole number from 10 to 20. Names the key and the bounds only.</summary>
internal sealed class LedgerUndoOptionsValidator : IValidateOptions<LedgerUndoOptions>
{
    public ValidateOptionsResult Validate(string? name, LedgerUndoOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.ValueIsInvalid
            || options.MaxExtensions < LedgerModule.UndoMaxExtensionsMin
            || options.MaxExtensions > LedgerModule.UndoMaxExtensionsMax)
        {
            return ValidateOptionsResult.Fail(
                $"{LedgerUndoOptions.MaxExtensionsKey} must be a whole number of extensions from "
                + $"{LedgerModule.UndoMaxExtensionsMin} to {LedgerModule.UndoMaxExtensionsMax}.");
        }

        return ValidateOptionsResult.Success;
    }
}

/// <summary>Registration of the undo extension setting.</summary>
public static class LedgerUndoOptionsExtensions
{
    /// <summary>Registers the options, their setup and validator, and <c>ValidateOnStart</c>.</summary>
    public static IServiceCollection AddLedgerUndoOptions(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<LedgerUndoOptions>().ValidateOnStart();
        services.AddSingleton<IConfigureOptions<LedgerUndoOptions>, LedgerUndoOptionsSetup>();
        services.AddSingleton<IValidateOptions<LedgerUndoOptions>, LedgerUndoOptionsValidator>();
        return services;
    }

    /// <summary>The value <c>AddLedgerModule</c> receives, resolved at first use (after the start-up validation).</summary>
    internal static int MaxExtensionsFrom(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<IOptions<LedgerUndoOptions>>().Value.MaxExtensions;
    }
}
