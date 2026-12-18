using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Schedule;

namespace ParentalControl.Core.Services;

/// <summary>The state of today of one Restricted User for the web admin and <c>/heute</c> (change <c>bedtime-extension</c>, design D6).</summary>
/// <param name="Start">Today's start, or null without a schedule.</param>
/// <param name="End">Today's end, or null without a schedule.</param>
/// <param name="NormalEnd">The end of the day schedule or the base limit, without the exception of today.</param>
/// <param name="Extended">True if today's end is later than <paramref name="NormalEnd"/>.</param>
/// <param name="BreaksOff">True on a day with Breaks Off Today.</param>
public sealed record TodayItem(int UserId, string Username, DateOnly Date, TimeOnly? Start, TimeOnly? End, TimeOnly? NormalEnd,
    bool Extended, bool BreaksOff);

/// <summary>Why a today command changed nothing.</summary>
public enum TodayRefusal
{
    None,
    NoSchedule,
    AlreadyNoEnd,
}

/// <summary>
/// The parent commands for today on the PC in Local Mode (change <c>bedtime-extension</c>, design D3, D4): the web admin
/// and the Telegram bot of the PC use them. Today is the day of the Control Time Zone.
/// </summary>
public static class TodayCommands
{
    /// <summary>
    /// The used Allowance Time of a user and day with the Pending Usage. The service sets it (UsageLedger); without it
    /// the stored minutes count.
    /// </summary>
    public static Func<int, DateOnly, int>? AllowanceUsed { get; set; }

    /// <summary>
    /// The service applies a change of Breaks Off Today at once (the break enforcers, design D5). The argument is the
    /// user id. Without a handler the enforcers see it at their next tick.
    /// </summary>
    public static Action<int>? BreaksOffChanged { get; set; }

    /// <summary>The German text of a refusal.</summary>
    public static string Text(TodayRefusal refusal) => refusal switch
    {
        TodayRefusal.NoSchedule => TodayTelegramTexts.NoSchedule,
        TodayRefusal.AlreadyNoEnd => TodayTelegramTexts.AlreadyNoEnd,
        _ => "",
    };

    /// <summary>The state of today of the user.</summary>
    public static TodayItem Item(User user)
    {
        var moment = ControlTime.Current.Read();
        var limit = ScheduleRepository.GetEffectiveLimit(user.Id, moment.DayOfWeek, moment.Today);
        var regular = ScheduleRepository.GetRegularLimit(user.Id, moment.DayOfWeek);
        var normalEnd = regular?.ScheduleEnd ?? limit?.ScheduleEnd;
        return new TodayItem(user.Id, user.Username, moment.Today, limit?.ScheduleStart, limit?.ScheduleEnd, normalEnd,
            limit is not null && normalEnd is { } normal && limit.ScheduleEnd > normal,
            TodayOverrideRepository.GetBreaksOffDate(user.Id) == moment.Today);
    }

    /// <summary>
    /// The Bedtime Extension: today's end + <paramref name="addMinutes"/> (30 or 60), or 23:59 with null. It writes the
    /// schedule exception of today and changes only its end (design D3).
    /// </summary>
    public static (TodayItem? Item, TodayRefusal Refusal) Bedtime(User user, int? addMinutes)
    {
        if (addMinutes is { } add && !TodayEnd.IsValidAddMinutes(add))
            throw new ArgumentOutOfRangeException(nameof(addMinutes));
        var moment = ControlTime.Current.Read();
        var limit = ScheduleRepository.GetEffectiveLimit(user.Id, moment.DayOfWeek, moment.Today);
        if (limit is null) return (null, TodayRefusal.NoSchedule);
        if (TodayEnd.Extend(limit.ScheduleEnd, addMinutes) is not { } newEnd) return (null, TodayRefusal.AlreadyNoEnd);
        var refusal = MoveEnd(user.Id, moment.Today, moment.DayOfWeek, newEnd);
        return refusal == TodayRefusal.None ? (Item(user), refusal) : (null, refusal);
    }

    /// <summary>
    /// Moves today's end to <paramref name="end"/> if it is later than today's end (an approval with a later end, design
    /// D2). Returns true if the end moved; an end that is already later stays.
    /// </summary>
    public static bool ExtendTo(int userId, TimeOnly end)
    {
        var moment = ControlTime.Current.Read();
        var limit = ScheduleRepository.GetEffectiveLimit(userId, moment.DayOfWeek, moment.Today);
        if (limit is null || end <= limit.ScheduleEnd) return false;
        return MoveEnd(userId, moment.Today, moment.DayOfWeek, end) == TodayRefusal.None;
    }

    /// <summary>
    /// A grant of Bonus Minutes (change <c>bonus-moves-today-end</c>, design D1): for a grant of today, the Fitting End
    /// of the grant first (it reads the stored bonus and takes <paramref name="minutes"/> as the grant), then the bonus,
    /// then today's end moves to the Fitting End if it is later. A grant of another day only adds the bonus. In Server Mode the schedule
    /// belongs to the Policy Server, so a grant on the PC only adds the bonus (design D7). Returns the moved end, or null
    /// if the end did not move.
    /// </summary>
    public static TimeOnly? GrantToday(int userId, DateOnly date, int minutes)
    {
        // The bonus is always added. A request can already be APPROVED when this runs, so an error of the end move must
        // not cancel the bonus; the parent can still move the end with "Schlafenszeit".
        TimeOnly? fit = null;
        try
        {
            if (minutes > 0 && date == ControlTime.Current.Today && !ServerMode.IsServerModeNow())
                fit = FitEnd(userId, date, minutes);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Grant of {Minutes} min for user {UserId}: the Fitting End failed; only the bonus is added", minutes, userId);
        }
        UsageRepository.AddBonusMinutes(userId, date, minutes);
        if (fit is not { } end) return null;
        try
        {
            return ExtendTo(userId, end) ? end : null;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Grant of {Minutes} min for user {UserId}: today's end did not move to {End}", minutes, userId, end);
            return null;
        }
    }

    private static TodayRefusal MoveEnd(int userId, DateOnly today, DayOfWeek day, TimeOnly newEnd)
    {
        var existing = ScheduleExceptionRepository.GetForDate(userId, today);
        var regular = ScheduleRepository.GetRegularLimit(userId, day);
        if (existing is null && regular is null) return TodayRefusal.NoSchedule;
        var basis = regular is null ? null : new TodaySchedule(regular.DailyMinutes, regular.ScheduleStart, regular.ScheduleEnd);
        var current = existing is null ? null : new TodaySchedule(existing.DailyMinutes, existing.ScheduleStart, existing.ScheduleEnd);
        if (TodayEnd.ExceptionFor(basis ?? current!, current, newEnd) is not { } exception) return TodayRefusal.NoSchedule;
        ScheduleExceptionRepository.Upsert(new ScheduleException
        {
            UserId = userId,
            ExceptionDate = today,
            DailyMinutes = exception.DailyMinutes,
            ScheduleStart = exception.Start,
            ScheduleEnd = exception.End,
            CreatedAt = DateTime.Now,
        });
        return TodayRefusal.None;
    }

    /// <summary>Breaks Off Today on or off (design D4). Off clears the date. The service applies the change at once.</summary>
    public static TodayItem SetBreaksOff(User user, bool off)
    {
        var today = ControlTime.Current.Today;
        TodayOverrideRepository.SetBreaksOffDate(user.Id, off ? today : null);
        try { BreaksOffChanged?.Invoke(user.Id); }
        catch (Exception) { /* the tick of the enforcers applies it */ }
        return Item(user);
    }

    /// <summary>
    /// The Fitting End of a pending request for minutes of today (design D2), or null: another kind, another day, or the
    /// time fits before today's end.
    /// </summary>
    public static TimeOnly? FitEnd(GraceRequest request)
    {
        if (!string.Equals(request.RequestType, "extension", StringComparison.OrdinalIgnoreCase) || request.RequestedMinutes <= 0)
            return null;
        return FitEnd(request.UserId, request.Date, request.RequestedMinutes);
    }

    /// <summary>
    /// The Fitting End of an approval of <paramref name="minutes"/> for the user on <paramref name="date"/>: from the stored
    /// Bonus Minutes and the used Allowance Time before the grant, and the minutes of the grant (change
    /// <c>grant-moves-end-by-grant</c>). Null for another day, without a schedule, or if the time fits.
    /// </summary>
    public static TimeOnly? FitEnd(int userId, DateOnly date, int minutes)
    {
        var moment = ControlTime.Current.Read();
        if (date != moment.Today) return null;
        var limit = ScheduleRepository.GetEffectiveLimit(userId, moment.DayOfWeek, moment.Today);
        if (limit is null) return null;
        var bonus = UsageRepository.GetUsage(userId, moment.Today)?.BonusMinutes ?? 0;
        var used = AllowanceUsed?.Invoke(userId, moment.Today) ?? UsageRepository.GetUsage(userId, moment.Today)?.MinutesUsed ?? 0;
        // Null without a daily allowance below 1440 minutes: then only the end of the grant applies (grant-moves-end-by-grant D3).
        int? remainingBefore = BreakPacing.AllowanceCap(limit.DailyMinutes, bonus) is null
            ? null
            : Math.Max(0, limit.DailyMinutes + bonus - used);
        return TodayEnd.FittingEnd(moment.TimeOfDay, limit.ScheduleStart, limit.ScheduleEnd, remainingBefore, minutes,
            EffectiveBreakRule(userId, moment.Today));
    }

    /// <summary>The Break Rule that applies today: off on a day with Breaks Off Today (design D5).</summary>
    public static BreakRule EffectiveBreakRule(int userId, DateOnly today)
    {
        var rule = BreakRepository.GetRule(userId);
        return TodayOverrideRepository.GetBreaksOffDate(userId) == today ? rule with { Enabled = false } : rule;
    }
}
