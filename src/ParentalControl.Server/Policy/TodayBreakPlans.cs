using System.Globalization;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;

namespace ParentalControl.Server.Policy;

/// <summary>
/// The Break Plans of today for the web admin of the Policy Server (change <c>even-break-pacing</c>, design D8). The
/// server has no live state of the PC: it uses the policy of the device for today in the Control Time Zone of the PC and
/// the Bonus Minutes of the usage day that the PC sent (or the Bonus Grants of today, if they are more).
/// </summary>
public static class TodayBreakPlans
{
    /// <summary>The limit of the user today: a schedule exception, else the day schedule of the weekday, else the base limit.</summary>
    public static (int DailyMinutes, TimeOnly? Start, TimeOnly? End) TodayLimit(DbSession db, long userId, DateOnly today)
    {
        if (PolicyRepository.ScheduleExceptions(db, userId, today).FirstOrDefault(e => e.Date == today) is { } exception)
            return (exception.DailyMinutes, Time(exception.ScheduleStart), Time(exception.ScheduleEnd));
        if (PolicyRepository.ScheduleDays(db, userId).FirstOrDefault(d => d.DayOfWeek == (int)today.DayOfWeek) is { } day)
            return (day.DailyMinutes, Time(day.ScheduleStart), Time(day.ScheduleEnd));
        var limit = PolicyRepository.GetLimit(db, userId);
        // The same defaults as the schedule page of the server.
        return (limit?.DailyMinutes ?? 120, Time(limit?.ScheduleStart ?? "08:00"), Time(limit?.ScheduleEnd ?? "22:00"));
    }

    /// <summary>Today's Bonus Minutes of the user: the value of the usage day of the PC, or the Bonus Grants of today if they are more.</summary>
    public static int TodayBonus(DbSession db, string deviceId, string sid, long userId, DateOnly today)
    {
        var reported = UsageRepository.Range(db, deviceId, today, today).FirstOrDefault(r => string.Equals(r.Sid, sid, StringComparison.OrdinalIgnoreCase))?.BonusMinutes ?? 0;
        var granted = PolicyRepository.Grants(db, deviceId, today, today).Where(g => g.UserId == userId).Sum(g => g.Minutes);
        return Math.Max(reported, granted);
    }

    /// <summary>The Break Plan of the session of the user today, or null. The Bonus Minutes add no block (bonus-into-current-block, design D5).</summary>
    public static BreakPace? Session(DbSession db, string deviceId, PolicyUserRow user, BreakRule rule, DateOnly today)
    {
        var (daily, start, end) = TodayLimit(db, user.Id, today);
        return BreakPacing.DayPlan(rule.Enabled, rule.UseMinutes, rule.BreakMinutes, daily,
            TodayBonus(db, deviceId, user.Sid, user.Id, today), start, end);
    }

    /// <summary>
    /// The Break Plan of a category of the user today, or null without a Category Limit today. The Bonus Minutes add no
    /// block (change <c>bonus-into-current-block</c>, design D5).
    /// </summary>
    public static BreakPace? Category(DailyLimit? limit, CategoryBreakRule? rule, int bonusMinutes, DateOnly today) =>
        rule is null || limit?.MinutesOn(today) is not { } minutes
            ? null
            : BreakPacing.CategoryDayPlan(rule.Enabled, rule.UseMinutes, rule.BreakMinutes, minutes, bonusMinutes);

    private static TimeOnly? Time(string text) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}
