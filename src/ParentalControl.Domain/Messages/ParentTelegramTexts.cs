using System.Globalization;

namespace ParentalControl.Domain.Messages;

/// <summary>
/// The Telegram notifications for the parent. They are German for each Language Preset (remove-indonesian-texts,
/// design D3). Each method escapes the values that come from a user, an exe or the PC with its markup. The markup is
/// Telegram Markdown by default (the bot of the PC); the Policy Server gives <see cref="TelegramMarkup.Html"/>
/// (server-telegram, design D6), so the PC and the server use the same words.
/// </summary>
public static class ParentTelegramTexts
{
    private const string Rule = "━━━━━━━━━━━━━━━━━━━━";

    /// <summary>The longest value from a device that a text shows (server-telegram, spec "Data from a device is shown only as text").</summary>
    public const int MaxValueLength = 200;

    /// <summary>The longest reason of a child that a Grace Request card shows (server-telegram, design D7).</summary>
    public const int MaxReasonLength = 500;

    /// <summary>Escapes a value for the Markdown mode of Telegram.</summary>
    public static string Escape(string? text) => TelegramMarkup.Markdown.Escape(text);

    /// <summary>A value from outside as a Markdown code span (see <see cref="TelegramMarkup.CodeText"/>).</summary>
    public static string CodeText(string? text) => TelegramMarkup.Markdown.CodeText(text);

    /// <summary>Escapes a value for the HTML mode of Telegram (<c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>).</summary>
    public static string Html(string? text) => TelegramMarkup.Html.Escape(text);

    /// <summary>Cuts a value from a device to <paramref name="max"/> characters and marks the cut with "…".</summary>
    public static string Limit(string? text, int max = MaxValueLength)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var clean = text.Replace("\r", " ").Replace("\0", "");
        return clean.Length <= max ? clean : clean[..max] + "…";
    }

    private static TelegramMarkup Of(TelegramMarkup? markup) => markup ?? TelegramMarkup.Markdown;

    /// <summary>The first line of each message of the Policy Server: the name of the device in the server web admin.</summary>
    public static string DeviceHeader(string deviceName, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        return "🖥 " + m.Bold(m.Escape(Limit(deviceName, 64)));
    }

    /// <summary>The time of an event. If the message is more than 60 seconds late, it also names the time of the send.</summary>
    public static string EventTime(DateTime eventTime, DateTime now, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        var baseStr = eventTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if ((now - eventTime).TotalSeconds > 60)
        {
            var late = (now.Date != eventTime.Date ? now.ToString("dd.MM. ", CultureInfo.InvariantCulture) : "")
                       + now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            var day = now.Date != eventTime.Date ? eventTime.ToString("dd.MM. ", CultureInfo.InvariantCulture) : "";
            return $"{m.Code(day + baseStr)} {m.Italic($"(verspätet gesendet: {late})")}";
        }
        return m.Code(baseStr);
    }

    /// <summary>A number of minutes as hours and minutes: "1 Std. 5 Min." or "45 Min.".</summary>
    public static string Duration(int totalMinutes)
    {
        var minutes = Math.Max(0, totalMinutes);
        var hours = minutes / 60;
        var rest = minutes % 60;
        return hours > 0 ? $"{hours} Std. {rest} Min." : $"{rest} Min.";
    }

    /// <summary>
    /// The line of the active program in the Telegram <c>/status</c> of the PC (app-identity, design D7): the App Name
    /// and the exe name, or the exe name only when there is no App Name. Both are untrusted text and are escaped.
    /// </summary>
    public static string ActiveProgram(string? appName, string processName, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        var exe = m.CodeText(Limit(processName));
        return string.IsNullOrWhiteSpace(appName)
            ? $"🎮 Aktives Programm: {exe}"
            : $"🎮 Aktives Programm: {m.Escape(Limit(appName))} ({exe})";
    }

    private static string Item(TelegramMarkup m, string label, string value) => $"• {m.Bold(label + ":")} {value}";

    public static string SignIn(string username, string machineName, string timeText, int remainingMinutes, TimeOnly? start, TimeOnly? end,
        TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        var window = start.HasValue && end.HasValue
            ? $"{start.Value.ToString("HH:mm", CultureInfo.InvariantCulture)} – {end.Value.ToString("HH:mm", CultureInfo.InvariantCulture)} Uhr"
            : "-";
        return "👤 " + m.Bold("Anmeldung") + "\n"
             + Rule + "\n"
             + Item(m, "Benutzer", m.CodeText(username)) + "\n"
             + Item(m, "Computer", m.CodeText(machineName)) + "\n"
             + Item(m, "Zeit", timeText) + "\n"
             + Item(m, "Bildschirmzeit übrig", Duration(remainingMinutes)) + "\n"
             + Item(m, "Computerzeit", window);
    }

    public static string SignOut(string username, string machineName, string timeText, int minutesUsedToday, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        return "🚪 " + m.Bold("Abmeldung") + "\n"
            + Rule + "\n"
            + Item(m, "Benutzer", m.CodeText(username)) + "\n"
            + Item(m, "Computer", m.CodeText(machineName)) + "\n"
            + Item(m, "Zeit", timeText) + "\n"
            + Item(m, "Bildschirmzeit heute", Duration(minutesUsedToday));
    }

    public static string AdminSignIn(string username, string machineName, string timeText, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        return "🚨 " + m.Bold("SICHERHEITSWARNUNG: Anmeldung als Administrator") + "\n"
            + Rule + "\n"
            + $"• {m.Bold("Benutzer:")} {m.CodeText(username)} (Administrator, ohne Limits)\n"
            + Item(m, "Computer", m.CodeText(machineName)) + "\n"
            + Item(m, "Zeit", timeText) + "\n\n"
            + "⚠️ " + m.Bold("Warst du das?") + "\n"
            + "Wenn nicht, tippe sofort auf " + m.Bold(AdminSignInLockLabel) + ". Dann sperrt der Dienst den PC.";
    }

    public const string AdminSignInSelfButton = "✅ Das war ich";

    /// <summary>
    /// The name of the lock button of the administrator sign-in alert, as the alert text names it (issue #144). The PC bot
    /// in Local Mode and the bot of the Policy Server use the same name. A callback never matches on the label.
    /// </summary>
    public const string AdminSignInLockLabel = "Nicht ich — PC sperren";

    /// <summary>The lock button of the administrator sign-in alert, in Local Mode and in Server Mode.</summary>
    public const string AdminSignInLockButton = "🔒 " + AdminSignInLockLabel;

    /// <summary>The notice of a start of a Blocked Program (setting <c>notify_blocked_telegram</c>).</summary>
    public static string BlockedStart(string username, string fileName, string exePath, bool closed, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        var action = closed ? "Das Programm ist gesperrt und wurde geschlossen." : "Das Programm ist gesperrt und wurde pausiert.";
        return "⛔ " + m.Bold("Gesperrtes Programm") + "\n"
            + Item(m, "Benutzer", m.CodeText(Limit(username, 64))) + "\n"
            + Item(m, "Programm", m.CodeText(Limit(fileName))) + "\n"
            + Item(m, "Pfad", m.CodeText(Limit(exePath, 260))) + "\n"
            + action;
    }

    // ── Grace Requests (the card of the PC bot, server-telegram design D7) ──

    public const string ApproveDayButton = "✅ Nur für diesen Tag erlauben";
    public const string ApproveWeeklyButton = "🌟 Für jede Woche erlauben";
    public const string DeclineButton = "❌ Ablehnen";
    public const string DeclineCustomButton = "✍️ Eigenen Grund schreiben";
    public const string DeclineWithoutReasonButton = "❌ Ohne Grund ablehnen";

    /// <summary>The label of the button that approves <paramref name="minutes"/> minutes.</summary>
    public static string ApproveMinutesButton(int minutes) => $"✅ +{minutes.ToString(CultureInfo.InvariantCulture)} Min. erlauben";

    /// <summary>The decline presets 1 to 4 and their German button labels. The child sees the text of its Language Preset.</summary>
    public static IReadOnlyList<(int Number, string Label)> DeclinePresets { get; } =
    [
        (1, "📚 Erst Hausaufgaben"),
        (2, "🌙 Schlafenszeit"),
        (3, "🍽️ Essenszeit"),
        (4, "⚠️ Regel nicht eingehalten"),
    ];

    /// <summary>
    /// The minutes of the approval buttons of a request for <paramref name="requested"/> minutes: the requested
    /// minutes, and 60, 30 and 15 if they are lower, from the most to the least.
    /// </summary>
    public static IReadOnlyList<int> ApproveMinuteOptions(int requested)
    {
        var set = new SortedSet<int>(Comparer<int>.Create((a, b) => b.CompareTo(a))) { requested };
        foreach (var option in new[] { 60, 30, 15 })
        {
            if (requested > option) set.Add(option);
        }
        return set.Where(v => v > 0).ToList();
    }

    /// <summary>The card of a request for more time.</summary>
    public static string GraceRequestExtension(string username, int minutes, string? reason, DateTime createdLocal, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        return "🎮 " + m.Bold("Anfrage: mehr Bildschirmzeit") + "\n"
             + $"{m.Bold("Benutzer:")} {m.CodeText(Limit(username, 64))}\n"
             + $"{m.Bold("Gewünscht:")} {minutes.ToString(CultureInfo.InvariantCulture)} Minuten\n"
             + $"{m.Bold("Grund:")} {m.Italic(m.Escape(Limit(reason, MaxReasonLength)))}\n"
             + $"{m.Bold("Gesendet:")} {createdLocal.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
    }

    /// <summary>The card of a request for a schedule change.</summary>
    public static string GraceRequestScheduleChange(string username, DateOnly targetDate, int minutes, string start, string end, string? reason,
        DateTime createdLocal, TelegramMarkup? markup = null)
    {
        var m = Of(markup);
        var dayName = SessionTexts.DayName(SessionTexts.For(LanguagePreset.De), targetDate.DayOfWeek);
        return "📅 " + m.Bold("Anfrage: Zeitplan ändern") + "\n"
             + $"{m.Bold("Benutzer:")} {m.CodeText(Limit(username, 64))}\n"
             + $"{m.Bold("Datum:")} {m.Code(targetDate.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture))} ({dayName})\n"
             + $"{m.Bold("Bildschirmzeit und Computerzeit:")} {minutes.ToString(CultureInfo.InvariantCulture)} Min. ({m.Escape(start)} – {m.Escape(end)} Uhr)\n"
             + $"{m.Bold("Grund:")} {m.Italic(m.Escape(Limit(reason, MaxReasonLength)))}\n"
             + $"{m.Bold("Gesendet:")} {createdLocal.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
    }

    /// <summary>The answer of the child to a prompt of the parent: "YES", "TIMEOUT" or another value for "no".</summary>
    public static string PromptAnswer(string username, string message, string? response, string? reason, int turnaroundSeconds, bool urgent)
    {
        var isYes = string.Equals(response, "YES", StringComparison.OrdinalIgnoreCase);
        var isTimeout = string.Equals(response, "TIMEOUT", StringComparison.OrdinalIgnoreCase);
        var icon = isYes ? "✅" : (isTimeout ? "⏳" : "❌");
        var answer = isYes ? "Ja / Okay" : (isTimeout ? "Keine Antwort (Zeit abgelaufen)" : "Nein");
        var text = "💬 *Antwort auf deine Nachricht*\n"
                 + Rule + "\n"
                 + $"• *Benutzer:* {CodeText(username)}\n"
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
        + ParentMenu.MenuTexts.HelpLines(TelegramMarkup.Markdown)
        + "• `/ask [Benutzer] [Nachricht]` — Dem Kind eine Nachricht mit Antwort senden\n"
        + "• `/capture [Benutzer]` — Unbemerkt einen Screenshot des Desktops machen\n"
        + "• `/status` — Restliche Bildschirmzeit und aktive Programme anzeigen\n"
        + Breaks.BreakTelegramTexts.HelpLine() + "\n"
        + Schedule.TodayTelegramTexts.HelpLine(TelegramMarkup.Markdown) + "\n"
        + "• `/help` — Diese Hilfe anzeigen";
}
