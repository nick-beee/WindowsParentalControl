using System.Globalization;

namespace ParentalControl.Domain.Messages;

/// <summary>
/// The Telegram notifications for the parent. They are German for each Language Preset (remove-indonesian-texts,
/// design D3). Each method escapes the values that come from a user, an exe or the PC for Telegram Markdown.
/// </summary>
public static class ParentTelegramTexts
{
    private const string Rule = "━━━━━━━━━━━━━━━━━━━━";

    /// <summary>Escapes a value for the Markdown mode of Telegram.</summary>
    public static string Escape(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return text.Replace("_", "\\_").Replace("*", "\\*").Replace("[", "\\[").Replace("`", "\\`");
    }

    /// <summary>The time of an event. If the message is more than 60 seconds late, it also names the time of the send.</summary>
    public static string EventTime(DateTime eventTime, DateTime now)
    {
        var baseStr = eventTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if ((now - eventTime).TotalSeconds > 60)
            return $"`{baseStr}` _(verspätet gesendet: {now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)})_";
        return $"`{baseStr}`";
    }

    /// <summary>A number of minutes as hours and minutes: "1 Std. 5 Min." or "45 Min.".</summary>
    public static string Duration(int totalMinutes)
    {
        var minutes = Math.Max(0, totalMinutes);
        var hours = minutes / 60;
        var rest = minutes % 60;
        return hours > 0 ? $"{hours} Std. {rest} Min." : $"{rest} Min.";
    }

    public static string SignIn(string username, string machineName, string timeText, int remainingMinutes, TimeOnly? start, TimeOnly? end)
    {
        var window = start.HasValue && end.HasValue
            ? $"{start.Value.ToString("HH:mm", CultureInfo.InvariantCulture)} – {end.Value.ToString("HH:mm", CultureInfo.InvariantCulture)} Uhr"
            : "-";
        return "👤 *Anmeldung*\n"
             + Rule + "\n"
             + $"• *Benutzer:* `{Escape(username)}`\n"
             + $"• *Computer:* `{Escape(machineName)}`\n"
             + $"• *Zeit:* {timeText}\n"
             + $"• *Bildschirmzeit übrig:* {Duration(remainingMinutes)}\n"
             + $"• *Computerzeit:* {window}";
    }

    public static string SignOut(string username, string machineName, string timeText, int minutesUsedToday) =>
        "🚪 *Abmeldung*\n"
        + Rule + "\n"
        + $"• *Benutzer:* `{Escape(username)}`\n"
        + $"• *Computer:* `{Escape(machineName)}`\n"
        + $"• *Zeit:* {timeText}\n"
        + $"• *Bildschirmzeit heute:* {Duration(minutesUsedToday)}";

    public static string AdminSignIn(string username, string machineName, string timeText) =>
        "🚨 *SICHERHEITSWARNUNG: Anmeldung als Administrator*\n"
        + Rule + "\n"
        + $"• *Benutzer:* `{Escape(username)}` (Administrator, ohne Limits)\n"
        + $"• *Computer:* `{Escape(machineName)}`\n"
        + $"• *Zeit:* {timeText}\n\n"
        + "⚠️ *Warst du das?*\n"
        + "Wenn nicht, tippe sofort auf *Nicht ich – PC sperren!*. Dann sperrt der Dienst den PC.";

    public const string AdminSignInSelfButton = "✅ Das war ich";
    public const string AdminSignInLockButton = "🔒 Nicht ich – PC sperren!";

    /// <summary>The answer of the child to a prompt of the parent: "YES", "TIMEOUT" or another value for "no".</summary>
    public static string PromptAnswer(string username, string message, string? response, string? reason, int turnaroundSeconds, bool urgent)
    {
        var isYes = string.Equals(response, "YES", StringComparison.OrdinalIgnoreCase);
        var isTimeout = string.Equals(response, "TIMEOUT", StringComparison.OrdinalIgnoreCase);
        var icon = isYes ? "✅" : (isTimeout ? "⏳" : "❌");
        var answer = isYes ? "Ja / Okay" : (isTimeout ? "Keine Antwort (Zeit abgelaufen)" : "Nein");
        var text = "💬 *Antwort auf deine Nachricht*\n"
                 + Rule + "\n"
                 + $"• *Benutzer:* `{Escape(username)}`\n"
                 + $"• *Nachricht:* _{Escape(message)}_\n"
                 + $"• *Antwort:* {icon} *{answer}*\n";
        if (!isYes && !isTimeout && !string.IsNullOrWhiteSpace(reason))
            text += $"• *Grund:* _{Escape(reason)}_\n";
        var seconds = turnaroundSeconds == 1 ? "1 Sekunde" : $"{turnaroundSeconds} Sekunden";
        return text
             + $"• *Antwortzeit:* {seconds}\n"
             + $"• *Priorität:* {(urgent ? "🚨 Dringend" : "Normal")}";
    }

    /// <summary>The answer to <c>/help</c> and <c>/start</c>.</summary>
    public static string Help() =>
        "🛡️ *Parental Control Admin Bot*\n\n"
        + "Befehle:\n"
        + "• `/ask [Benutzer] [Nachricht]` — Dem Kind eine Nachricht mit Antwort senden\n"
        + "• `/capture [Benutzer]` — Unbemerkt einen Screenshot des Desktops machen\n"
        + "• `/status` — Restliche Bildschirmzeit und aktive Programme anzeigen\n"
        + Breaks.BreakTelegramTexts.HelpLine() + "\n"
        + "• `/help` — Diese Hilfe anzeigen";
}
