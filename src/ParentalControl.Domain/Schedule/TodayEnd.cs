using ParentalControl.Domain.Breaks;

namespace ParentalControl.Domain.Schedule;

/// <summary>The schedule of one day: the daily minutes and the Schedule Window from <see cref="Start"/> to <see cref="End"/>.</summary>
public sealed record TodaySchedule(int DailyMinutes, TimeOnly Start, TimeOnly End);

/// <summary>
/// The pure rules of a Bedtime Extension and of the Fitting End (change <c>bedtime-extension</c>, design D1, D3).
/// The latest end of a day is 23:59: a Schedule Window never goes over midnight.
/// </summary>
public static class TodayEnd
{
    /// <summary>The latest end of a day, also the end of "Kein Ende heute".</summary>
    public static TimeOnly NoEnd { get; } = new(23, 59);

    /// <summary>The Fitting End is rounded up to a multiple of this many minutes.</summary>
    public const int RoundMinutes = 5;

    /// <summary>The minutes that a Bedtime Extension can add.</summary>
    public static bool IsValidAddMinutes(int minutes) => minutes is 30 or 60;

    /// <summary>
    /// The end after a Bedtime Extension: <paramref name="currentEnd"/> plus <paramref name="addMinutes"/>, or 23:59
    /// with <paramref name="addMinutes"/> null. At most 23:59. Null if the end is already 23:59 (nothing to extend).
    /// </summary>
    public static TimeOnly? Extend(TimeOnly currentEnd, int? addMinutes)
    {
        if (currentEnd >= NoEnd) return null;
        if (addMinutes is not { } add) return NoEnd;
        return AddCapped(currentEnd, add);
    }

    /// <summary>
    /// The Fitting End of an approval (design D1): from the later of <paramref name="now"/> and <paramref name="start"/>,
    /// plus <paramref name="remainingAfterGrant"/>, plus the Breaks of the Break Plan of that time under
    /// <paramref name="effectiveRule"/> and one more Break, rounded up to 5 minutes, at most 23:59. The extra Break
    /// covers the Continuous Use of the running cycle: a Break can come before the plan of the remaining time has one
    /// (VM 102, 2026-12-10). A later end costs no time, because the Allowance Time still ends the use. Null if there is no daily allowance
    /// (null), no time, an end of 23:59, or if the time fits before <paramref name="end"/>.
    /// </summary>
    public static TimeOnly? FittingEnd(TimeOnly now, TimeOnly start, TimeOnly end, int? remainingAfterGrant, BreakRule? effectiveRule)
    {
        if (remainingAfterGrant is not { } remaining || remaining <= 0 || end >= NoEnd) return null;
        var from = now > start ? now : start;
        var breakMinutes = 0;
        if (effectiveRule is { Enabled: true } rule)
        {
            var planned = BreakPacing.Plan(rule.UseMinutes, rule.BreakMinutes, remaining, null)?.Breaks ?? 0;
            breakMinutes = (planned + 1) * rule.BreakMinutes;
        }
        var needed = (int)from.ToTimeSpan().TotalMinutes + remaining + breakMinutes;
        var rounded = (needed + RoundMinutes - 1) / RoundMinutes * RoundMinutes;
        var noEnd = (int)NoEnd.ToTimeSpan().TotalMinutes;
        var fitting = rounded >= noEnd ? NoEnd : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(rounded));
        return fitting > end ? fitting : null;
    }

    /// <summary>
    /// The schedule exception of today with the end <paramref name="newEnd"/> (design D3): an existing exception keeps
    /// its minutes and start; else the minutes and the start of <paramref name="todayLimit"/>. Null if the new end is not
    /// after the start.
    /// </summary>
    public static TodaySchedule? ExceptionFor(TodaySchedule todayLimit, TodaySchedule? existingException, TimeOnly newEnd)
    {
        var basis = existingException ?? todayLimit;
        return newEnd > basis.Start ? basis with { End = newEnd } : null;
    }

    /// <summary>"HH:mm" of a time.</summary>
    public static string Text(TimeOnly time) => time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"HHmm" of a time, for a Telegram button.</summary>
    public static string Compact(TimeOnly time) => time.ToString("HHmm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A time of <see cref="Compact"/> or of <see cref="Text"/>; null if it is not valid.</summary>
    public static TimeOnly? Parse(string? value)
    {
        if (value is null) return null;
        var formats = new[] { "HHmm", "HH:mm" };
        return TimeOnly.TryParseExact(value, formats, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var time) ? time : null;
    }

    private static TimeOnly AddCapped(TimeOnly time, int minutes)
    {
        var total = (int)time.ToTimeSpan().TotalMinutes + Math.Max(0, minutes);
        return total >= (int)NoEnd.ToTimeSpan().TotalMinutes ? NoEnd : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(total));
    }
}
