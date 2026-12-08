using ParentalControl.Core.Data;
using ParentalControl.Core.Platform;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Schedule;

namespace ParentalControl.Core.Services;

/// <summary>
/// The child message of a later end of today (change <c>bedtime-extension</c>, design D7), shared by the tick of the
/// service, the approvals of the PC bot and the web admin, and the Request Decisions of Server Mode. One lock guards the
/// seen ends, so a later end is shown only once.
/// </summary>
public static class TodayNotices
{
    private static readonly object Gate = new();
    private static readonly TodayEndNotice Notice = new();

    /// <summary>Today's end of the user, or null without a schedule.</summary>
    public static TimeOnly? EndToday(int userId)
    {
        var moment = ControlTime.Current.Read();
        return ScheduleRepository.GetEffectiveLimit(userId, moment.DayOfWeek, moment.Today)?.ScheduleEnd;
    }

    /// <summary>The tick: the new end if today's end moved later since the last look; else null.</summary>
    public static TimeOnly? Observe(int userId)
    {
        if (EndToday(userId) is not { } end) return null;
        var today = ControlTime.Current.Today;
        lock (Gate) return Notice.Observe(userId, today, end);
    }

    /// <summary>
    /// A path that shows the end in its own message: the new end if it is later than the seen end (or than
    /// <paramref name="endBefore"/> without a seen end); else null. Each later end goes out once.
    /// </summary>
    public static TimeOnly? Take(int userId, TimeOnly? endBefore = null)
    {
        if (EndToday(userId) is not { } end) return null;
        var today = ControlTime.Current.Today;
        lock (Gate) return Notice.Take(userId, today, end, endBefore);
    }

    /// <summary>The message of an approval of minutes: with the end if it moved later (design D7).</summary>
    public static (string Title, string Body) BonusMessage(TextSet texts, int minutes, TimeOnly? laterEnd) =>
        laterEnd is { } end
            ? (texts["bonus_title"], texts.Format("bonus_until_body", ("minutes", minutes), ("end", TodayEnd.Text(end))))
            : (texts["bonus_title"], texts.Format("bonus_body", ("minutes", minutes)));

    /// <summary>The message of a later end.</summary>
    public static (string Title, string Body) BedtimeMessage(TextSet texts, TimeOnly end) =>
        (texts["bedtime_title"], texts.Format("bedtime_body", ("end", TodayEnd.Text(end))));

    /// <summary>The message of Breaks Off Today (design D8).</summary>
    public static (string Title, string Body) BreaksMessage(TextSet texts, bool off) =>
        (texts["breaks_off_title"], texts[off ? "breaks_off_body" : "breaks_on_body"]);

    /// <summary>
    /// Shows a message in each session of the user (the same path as the bonus message), also in a session that the lock
    /// of the service disconnected (change <c>child-overlay-notices</c>, design D10).
    /// </summary>
    public static void ShowInSessions(string sid, string title, string body, int timeoutSeconds = 20)
    {
        foreach (var session in SessionManager.GetSessionsForInfo(sid))
            NotificationManager.SendMessage(session.SessionId, title, body, isWarning: false, timeoutSeconds: timeoutSeconds);
    }
}
