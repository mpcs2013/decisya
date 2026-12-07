using NodaTime;

namespace Decisya.Modules.Ledger.Domain;

/// <summary>
/// How far ahead of the server's UTC date an opening date may lie (issue #393, G2 "The opening-date rule"). Pure:
/// no clock and no configuration; the caller passes today and the Api owns the setting.
/// </summary>
internal sealed class OpeningDateLimit
{
    internal const int DefaultDays = 180;
    internal const int MinDays = 1;
    internal const int MaxDays = 366;

    private OpeningDateLimit(int maxDaysAhead)
    {
        MaxDaysAhead = maxDaysAhead;
    }

    public int MaxDaysAhead { get; }

    /// <exception cref="ArgumentOutOfRangeException">Outside [<see cref="MinDays"/>, <see cref="MaxDays"/>]; fixed message, no value.</exception>
    public static OpeningDateLimit Create(int maxDaysAhead)
    {
        if (maxDaysAhead is < MinDays or > MaxDays)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDaysAhead), "The opening date limit is outside its bounds.");
        }

        return new OpeningDateLimit(maxDaysAhead);
    }

    /// <summary>Null when the date is null, today or earlier; else the whole days from today to the date (1 or more).</summary>
    public static int? DaysAhead(LocalDate? openingDate, LocalDate today)
    {
        if (openingDate is not { } date || date <= today)
        {
            return null;
        }

        return Period.Between(today, date, PeriodUnits.Days).Days;
    }

    /// <summary>True when the date is not in the future or lies at most <see cref="MaxDaysAhead"/> days ahead.</summary>
    public bool Allows(LocalDate openingDate, LocalDate today) =>
        DaysAhead(openingDate, today) is not { } ahead || ahead <= MaxDaysAhead;

    /// <summary>
    /// True when <paramref name="restated"/> is null, equals <paramref name="stored"/>, or is allowed (D9). Used by the
    /// correction and the currency change, which restate a date that may already be stored.
    /// </summary>
    public bool AllowsRestated(LocalDate? restated, LocalDate? stored, LocalDate today) =>
        restated is not { } date || restated == stored || Allows(date, today);
}
