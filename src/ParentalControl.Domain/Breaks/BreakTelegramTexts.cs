using System.Globalization;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Breaks;

/// <summary>The Break Rule and the break state of one Restricted User, for Telegram <c>/break</c> and the admin API.</summary>
/// <param name="BreakPointMinutes">The Break Point of the cycle (even-break-pacing), or null for N.</param>
/// <param name="TodayPlan">The Break Plan of the whole day for the web admin (design D8), or null.</param>
public sealed record BreakStatus(
    int UserId,
    string Username,
    BreakRule Rule,
    int ContinuousUseMinutes,
    DateTime? BreakStartedUtc,
    DateTime? BreakEndsUtc,
    int? BreakPointMinutes = null,
    BreakPace? TodayPlan = null,
    bool OffToday = false)
{
    /// <summary>The Continuous Use at which the next Break starts.</summary>
    public int BreakPoint => BreakPointMinutes ?? Rule.UseMinutes;
}

/// <summary>
/// The Telegram texts of the Breaks for the parent. They are German for each Language Preset (remove-indonesian-texts).
/// The caller escapes the user name for the markup (Markdown on the PC, HTML on the Policy Server).
/// </summary>
public static class BreakTelegramTexts
{
    private static string Time(DateTime utc, TimeZoneInfo zone) => BreakTexts.EndText(utc, zone);

    private static string Minutes(int value) => value == 1 ? "1 Minute" : $"{value.ToString(CultureInfo.InvariantCulture)} Minuten";

    public static string Header(TelegramMarkup? markup = null) => "⏸️ " + (markup ?? TelegramMarkup.Markdown).Bold("Pausen");

    public static string NoUsers() => "ℹ️ Es gibt noch kein eingeschränktes Kinderkonto.";

    /// <summary>One line per user: the rule is off, a Break runs until a time, or the minutes until the next Break.</summary>
    public static string Line(BreakStatus status, string name, DateTime nowUtc, TimeZoneInfo zone)
    {
        if (status.BreakEndsUtc is { } end && nowUtc < end)
            return $"• {name}: Pause bis {Time(end, zone)} Uhr";

        if (!status.Rule.Enabled)
            return $"• {name}: Pausen sind aus";

        // even-break-pacing, design D10: the Break Point of the plan, not N.
        var left = Math.Max(0, status.BreakPoint - status.ContinuousUseMinutes);
        var use = status.ContinuousUseMinutes.ToString(CultureInfo.InvariantCulture);
        var n = status.BreakPoint.ToString(CultureInfo.InvariantCulture);
        return $"• {name}: Pause in {Minutes(left)} ({use} von {n} Minuten Nutzung)";
    }

    public static string EndButton(string username) => $"▶️ Pause von {username} beenden";

    public static string Ended(string name) =>
        $"✅ Die Pause von {name} ist beendet. Das Kind kann den Computer jetzt entsperren.";

    public static string AlreadyEnded() => "ℹ️ Diese Pause ist schon vorbei.";

    public static string NotReady() => "⚠️ Die Pausen-Funktion ist noch nicht bereit.";

    /// <summary>The notice at a Break start (setting <c>telegram_notify_break</c>).</summary>
    public static string Notice(string name, DateTime startUtc, DateTime endUtc, TimeZoneInfo zone, TelegramMarkup? markup = null)
    {
        var minutes = BreakPlanner.MinutesLeft(startUtc, endUtc);
        return $"⏸️ {(markup ?? TelegramMarkup.Markdown).Bold("Pause gestartet")}\n{name} hat {Minutes(minutes)} Pause, bis {Time(endUtc, zone)} Uhr.";
    }

    public static string HelpLine() => "• `/break` — Pausen anzeigen und eine laufende Pause beenden";
}
