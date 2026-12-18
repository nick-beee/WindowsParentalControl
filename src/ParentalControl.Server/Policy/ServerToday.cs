using System.Globalization;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.Schedule;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;

namespace ParentalControl.Server.Policy;

/// <summary>The state of today of one Restricted User of a device (change <c>bedtime-extension</c>, design D6).</summary>
/// <param name="NormalEnd">The end of the day schedule or the base limit, without the exception of today.</param>
/// <param name="BreaksFeature">True if the PC reports the Policy Feature <c>breaks_off_today</c>.</param>
public sealed record ServerTodayItem(long UserId, string Username, DateOnly Date, TimeOnly? Start, TimeOnly? End, TimeOnly? NormalEnd,
    bool Extended, bool BreaksOff, bool BreaksFeature);

/// <summary>Why a today command of the server changed nothing.</summary>
public enum ServerTodayRefusal
{
    None,
    NoSchedule,
    AlreadyNoEnd,
    FeatureMissing,
}

/// <summary>
/// The parent commands for today on the Policy Server (change <c>bedtime-extension</c>, design D3, D4). Each write runs
/// inside the work of <see cref="PolicyService.Change{T}"/>, so the change and the new revision commit together. Today is
/// the day of the Control Time Zone of the device.
/// </summary>
public static class ServerToday
{
    /// <summary>The German text of a refusal.</summary>
    public static string Text(ServerTodayRefusal refusal) => refusal switch
    {
        ServerTodayRefusal.NoSchedule => TodayTelegramTexts.NoSchedule,
        ServerTodayRefusal.AlreadyNoEnd => TodayTelegramTexts.AlreadyNoEnd,
        ServerTodayRefusal.FeatureMissing => TodayTelegramTexts.FeatureMissing,
        _ => "",
    };

    /// <summary>The local time of day of the device.</summary>
    public static TimeOnly TimeOfDay(DeviceRow device, DateTimeOffset utcNow) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, DeviceClock.ZoneOf(device.ControlTimeZone).Zone).DateTime);

    /// <summary>The exception of today, or null.</summary>
    private static TodaySchedule? Exception(DbSession db, long userId, DateOnly today) =>
        PolicyRepository.ScheduleExceptions(db, userId, today).FirstOrDefault(e => e.Date == today) is { } e
            && Time(e.ScheduleStart) is { } start && Time(e.ScheduleEnd) is { } end
            ? new TodaySchedule(e.DailyMinutes, start, end)
            : null;

    /// <summary>The day schedule of the weekday, else the base limit, else null (as the PC reads them).</summary>
    private static TodaySchedule? Regular(DbSession db, long userId, DateOnly today)
    {
        if (PolicyRepository.ScheduleDays(db, userId).FirstOrDefault(d => d.DayOfWeek == (int)today.DayOfWeek) is { } day)
            return Time(day.ScheduleStart) is { } s && Time(day.ScheduleEnd) is { } e ? new TodaySchedule(day.DailyMinutes, s, e) : null;
        return PolicyRepository.GetLimit(db, userId) is { } limit && Time(limit.ScheduleStart) is { } start && Time(limit.ScheduleEnd) is { } end
            ? new TodaySchedule(limit.DailyMinutes, start, end)
            : null;
    }

    /// <summary>The limit of today: the exception, else the regular limit.</summary>
    public static TodaySchedule? Current(DbSession db, long userId, DateOnly today) => Exception(db, userId, today) ?? Regular(db, userId, today);

    /// <summary>True on a day with Breaks Off Today.</summary>
    public static bool IsBreaksOff(DbSession db, long userId, DateOnly today) => PolicyRepository.GetBreaksOffDate(db, userId) == today;

    /// <summary>The state of today of the user.</summary>
    public static ServerTodayItem Item(DbSession db, string deviceId, PolicyUserRow user, DateOnly today)
    {
        var current = Current(db, user.Id, today);
        var regular = Regular(db, user.Id, today);
        var normalEnd = regular?.End ?? current?.End;
        return new ServerTodayItem(user.Id, user.DisplayName, today, current?.Start, current?.End, normalEnd,
            current is not null && normalEnd is { } normal && current.End > normal,
            IsBreaksOff(db, user.Id, today),
            DeviceRepository.HasPolicyFeature(db, deviceId, PolicyFeatures.BreaksOffToday));
    }

    /// <summary>
    /// The Bedtime Extension: today's end + <paramref name="addMinutes"/> (30 or 60), or 23:59 with null (design D3).
    /// The caller makes the revision.
    /// </summary>
    public static ServerTodayRefusal Bedtime(DbSession db, PolicyUserRow user, DateOnly today, int? addMinutes, DateTimeOffset nowUtc)
    {
        if (addMinutes is { } add && !TodayEnd.IsValidAddMinutes(add))
            throw new ArgumentOutOfRangeException(nameof(addMinutes));
        if (Current(db, user.Id, today) is not { } current)
            return ServerTodayRefusal.NoSchedule;
        if (TodayEnd.Extend(current.End, addMinutes) is not { } newEnd)
            return ServerTodayRefusal.AlreadyNoEnd;
        return MoveEnd(db, user.Id, today, newEnd, nowUtc) ? ServerTodayRefusal.None : ServerTodayRefusal.NoSchedule;
    }

    /// <summary>
    /// Moves today's end to <paramref name="end"/> if it is later (an approval with a later end, design D2). Returns true if
    /// the end moved; an end that is already the same or later stays.
    /// </summary>
    public static bool ExtendTo(DbSession db, PolicyUserRow user, DateOnly today, TimeOnly end, DateTimeOffset nowUtc) =>
        Current(db, user.Id, today) is { } current && end > current.End && MoveEnd(db, user.Id, today, end, nowUtc);

    /// <summary>
    /// A Bonus Grant (change <c>bonus-moves-today-end</c>, design D1): for a grant of today, the Fitting End of the grant
    /// first (it reads today's grants and adds <paramref name="minutes"/>), then the grant, then today's end moves to the
    /// Fitting End if it is later. A grant of another day only adds the grant. The caller makes the revision in the same
    /// transaction. Returns the id of the grant and the moved end, or null if the end did not move.
    /// </summary>
    public static (string GrantId, TimeOnly? MovedEnd) Grant(DbSession db, DeviceRow device, PolicyUserRow user, DateOnly date, int minutes,
        DateTimeOffset nowUtc)
    {
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(nowUtc);
        var fit = date == today ? FitEnd(db, device.DeviceId, user, today, TimeOfDay(device, nowUtc), minutes) : null;
        var grantId = ServerCommandCheck.NewCommandId();
        PolicyRepository.InsertGrant(db, grantId, device.DeviceId, user.Id, date, minutes, nowUtc);
        return (grantId, fit is { } end && ExtendTo(db, user, today, end, nowUtc) ? end : null);
    }

    private static bool MoveEnd(DbSession db, long userId, DateOnly today, TimeOnly newEnd, DateTimeOffset nowUtc)
    {
        var existing = Exception(db, userId, today);
        var regular = Regular(db, userId, today);
        if ((regular ?? existing) is not { } basis || TodayEnd.ExceptionFor(basis, existing, newEnd) is not { } exception)
            return false;
        PolicyRepository.UpsertScheduleException(db, userId,
            new PolicyScheduleException(today, exception.DailyMinutes, TodayEnd.Text(exception.Start), TodayEnd.Text(exception.End)), nowUtc);
        return true;
    }

    /// <summary>
    /// Breaks Off Today on or off (design D4). On needs a PC with the feature <c>breaks_off_today</c>; off is always
    /// accepted. The caller makes the revision.
    /// </summary>
    public static ServerTodayRefusal SetBreaksOff(DbSession db, string deviceId, PolicyUserRow user, DateOnly today, bool off)
    {
        if (off && !DeviceRepository.HasPolicyFeature(db, deviceId, PolicyFeatures.BreaksOffToday))
            return ServerTodayRefusal.FeatureMissing;
        PolicyRepository.SetBreaksOffDate(db, user.Id, off ? today : null);
        return ServerTodayRefusal.None;
    }

    /// <summary>
    /// The Fitting End of an approval of <paramref name="minutes"/> for today (design D2): the remaining Allowance Time
    /// before the grant (today's daily minutes, plus today's Bonus Minutes, minus the used minutes of the last usage day of
    /// the PC; none without a daily allowance below 1440 minutes) and the approved minutes (change
    /// <c>grant-moves-end-by-grant</c>). Null if the time fits or without a schedule.
    /// </summary>
    public static TimeOnly? FitEnd(DbSession db, string deviceId, PolicyUserRow user, DateOnly today, TimeOnly now, int minutes)
    {
        if (minutes <= 0 || Current(db, user.Id, today) is not { } current)
            return null;
        var bonus = TodayBreakPlans.TodayBonus(db, deviceId, user.Sid, user.Id, today);
        // Null without a daily allowance below 1440 minutes: then only the end of the grant applies (grant-moves-end-by-grant D3).
        int? remainingBefore = null;
        if (BreakPacing.AllowanceCap(current.DailyMinutes, bonus) is not null)
        {
            var used = UsageRepository.Range(db, deviceId, today, today)
                .FirstOrDefault(r => string.Equals(r.Sid, user.Sid, StringComparison.OrdinalIgnoreCase))?.MinutesUsed ?? 0;
            remainingBefore = Math.Max(0, current.DailyMinutes + bonus - used);
        }
        BreakRule? rule = null;
        if (!IsBreaksOff(db, user.Id, today))
        {
            var stored = PolicyRepository.EffectiveBreakRule(db, user.Id);
            rule = new BreakRule(stored.Enabled, stored.UseMinutes, stored.BreakMinutes);
        }
        return TodayEnd.FittingEnd(now, current.Start, current.End, remainingBefore, minutes, rule);
    }

    private static TimeOnly? Time(string text) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}
