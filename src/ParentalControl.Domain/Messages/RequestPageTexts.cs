namespace ParentalControl.Domain.Messages;

/// <summary>
/// The texts of the child request page (<c>/request</c>) and of <c>/api/request</c> per Language Preset.
/// The parent cannot edit them.
/// A text is plain text: the page encodes it for HTML or JS.
/// </summary>
public static class RequestPageTexts
{
    private static readonly (string Key, string De, string En)[] Rows =
    {
        ("page_title", "Parental Control — Mehr Zeit & Zeitplan", "Parental Control — Time & Schedule Requests"),
        ("heading", "🎮 Bildschirmzeit", "🎮 Screen Time"),
        ("account", "Konto:", "Account:"),
        ("session_inactive", "⏹ Nicht angemeldet (Zeit läuft nicht)", "⏹ Session Inactive (Time Paused)"),
        ("session_locked", "⏸ Gesperrt (Zeit läuft nicht)", "⏸ Session Locked (Time Paused)"),
        ("session_active", "▶ Zeit läuft", "▶ Session Active"),
        ("timer_label", "Deine Restzeit heute", "Time Left Today"),
        ("timer_curfew", "Computerzeit:", "Allowed hours:"),
        ("timer_over", "(vorbei)", "(over)"),
        ("offline",
            "⚠️ Der Computer ist offline. Du kannst eine Anfrage nur mit Internet senden.",
            "⚠️ The computer is offline. You can send a request only with an internet connection."),
        ("status_pending", "Wartet auf Antwort", "Waiting for Approval"),
        ("status_approved", "Erlaubt", "Approved"),
        ("status_declined", "Abgelehnt", "Declined"),
        ("requests_disabled",
            "⚠️ Deine Eltern haben Anfragen für mehr Zeit ausgeschaltet.",
            "⚠️ Requests for extra time are turned off by the administrator."),
        ("request_pending",
            "ℹ️ Deine Anfrage wartet noch auf eine Antwort (Status: {status}). Warte bitte, bevor du eine neue sendest.",
            "ℹ️ You still have a request that waits for a decision (Status: {status}). Please wait for the decision before you send another one."),
        ("request_max_reached",
            "ℹ️ Du hast heute schon {max} {max|Anfrage|Anfragen} gesendet. Mehr geht heute nicht (letzter Status: {status}).",
            "ℹ️ You reached the maximum of {max} {max|request|requests} for today (Last status: {status})."),
        ("request_used",
            "ℹ️ Du hast heute {count} von {max} {max|Anfrage|Anfragen} benutzt (letzter Status: {status}).",
            "ℹ️ You used {count} of {max} {max|request|requests} today (Last status: {status})."),
        ("decline_title", "Deine Eltern haben abgelehnt{time}", "Decline Note from Your Parent{time}"),
        ("schedule_title", "📅 Dein Wochenplan", "📅 Weekly Play Schedule"),
        ("schedule_default",
            "Standard: {minutes} {minutes|Minute|Minuten} ({start}–{end} Uhr)",
            "Default: {minutes} {minutes|minute|minutes} ({start}–{end})"),
        ("dot_exception", "Besonderer Tag", "Special Exception"),
        ("dot_custom", "Eigener Plan", "Custom Schedule"),
        ("badge_standard", "Standard", "Default"),
        ("badge_custom", "Eigener Plan", "Custom"),
        ("badge_exception", "Ausnahme", "Exception"),
        ("today_suffix", "(heute)", "(Today)"),
        ("exception_today", "Ausnahme für heute", "Exception for today"),
        ("metric_quota", "Bildschirmzeit", "Screen Time"),
        ("metric_window", "Computerzeit", "Allowed Hours"),
        ("minutes_with_duration",
            "{minutes} {minutes|Minute|Minuten} ({duration})",
            "{minutes} {minutes|minute|minutes} ({duration})"),
        ("tab_extension", "⏱️ Mehr Zeit für heute", "⏱️ More Time Today"),
        ("tab_schedule", "📅 Plan für einen anderen Tag", "📅 Plan a Future Schedule"),
        ("ext_choose", "Wie viel mehr Zeit?", "Choose extra time:"),
        ("ext_reason_label", "Warum brauchst du mehr Zeit?", "Why do you need more time?"),
        ("ext_reason_placeholder",
            "Zum Beispiel: Ich mache gerade Hausaufgaben, ich spiele mit Freunden ...",
            "For example: I am finishing my homework, I play a game with friends..."),
        ("ext_submit", "Anfrage an meine Eltern senden", "Send Request to Parent"),
        ("ext_sending", "Anfrage wird gesendet ...", "Sending request..."),
        ("ext_failed", "Die Anfrage hat nicht geklappt.", "Could not send the request."),
        ("sched_date", "Für welchen Tag?", "Target date:"),
        ("sched_minutes", "Wie viel Bildschirmzeit?", "Total time wanted:"),
        ("sched_start", "Ab wann?", "Start time:"),
        ("sched_end", "Bis wann?", "End time (evening):"),
        ("sched_reason_label", "Warum brauchst du diesen Plan?", "Reason for the schedule change:"),
        ("sched_reason_placeholder",
            "Zum Beispiel: Feiertag, online mit Freunden lernen ...",
            "For example: a public holiday, an online study group..."),
        ("sched_submit", "Plan an meine Eltern senden", "Send Schedule Request to Parent"),
        ("sched_sending", "Plan wird gesendet ...", "Sending schedule..."),
        ("sched_failed", "Der Plan hat nicht geklappt.", "Could not send the schedule request."),
        ("connect_failed", "Keine Verbindung zu Parental Control.", "Could not connect to the parental control service."),
        ("api_invalid_schedule",
            "Die Minuten sind ungültig (1–480) oder der Grund fehlt.",
            "The number of minutes is not valid (1–480 minutes), or the reason is missing."),
        ("api_invalid_extension",
            "Die Minuten sind ungültig (1–120) oder der Grund fehlt.",
            "The number of minutes is not valid (1–120 minutes), or the reason is missing."),
        // request-identity-from-launch, design D8: the answers of /request and /api/request without a valid Request Token.
        ("page_no_access",
            "Diese Seite geht nur über den Knopf „Mehr Zeit wünschen“ von Parental Control.",
            "This page opens only from the request button of Parental Control."),
        ("api_no_access",
            "Das Anfragefenster ist abgelaufen. Schließ es und öffne es wieder.",
            "The request window has expired. Close it and open it again."),
        ("api_disabled",
            "Deine Eltern haben Anfragen für mehr Zeit ausgeschaltet.",
            "Requests for extra time are turned off by the administrator."),
        ("api_pending",
            "Deine letzte Anfrage wartet noch auf eine Antwort.",
            "You still have a request that waits for a decision."),
        ("api_max_reached",
            "Du hast heute schon {max} {max|Anfrage|Anfragen} gesendet.",
            "You reached the maximum of {max} {max|request|requests} for today."),
        ("api_invalid_date", "Das Datum ist ungültig.", "The target date is not valid."),
        ("api_schedule_sent",
            "Dein Plan für den {date} ({minutes} {minutes|Minute|Minuten}) ist bei deinen Eltern.",
            "Your schedule request for {date} ({minutes} {minutes|minute|minutes}) was sent to your parent."),
        ("api_extension_sent",
            "Deine Anfrage für +{minutes} {minutes|Minute|Minuten} ist bei deinen Eltern.",
            "Your request for +{minutes} {minutes|minute|minutes} was sent to your parent."),
        ("api_invalid", "Die Anfrage ist ungültig.", "The request is not valid."),
        ("code_monday", "Mo", "Mon"),
        ("code_tuesday", "Di", "Tue"),
        ("code_wednesday", "Mi", "Wed"),
        ("code_thursday", "Do", "Thu"),
        ("code_friday", "Fr", "Fri"),
        ("code_saturday", "Sa", "Sat"),
        ("code_sunday", "So", "Sun"),
    };

    private static readonly IReadOnlyDictionary<string, TextSet> Sets = TextCatalog.Build(Rows);

    public static TextSet For(string? preset) => TextCatalog.For(Sets, preset);

    public static string DayCode(TextSet texts, DayOfWeek day) => texts["code_" + day.ToString().ToLowerInvariant()];

    /// <summary>
    /// The minutes of a day or an option: the duration alone below one hour ("45 Minuten"),
    /// else the minutes and the duration ("90 Minuten (1 Stunde 30 Minuten)").
    /// </summary>
    public static string MinutesText(TextSet pageTexts, TextSet sessionTexts, int minutes)
    {
        var duration = SessionTexts.Duration(sessionTexts, minutes);
        return minutes < 60
            ? duration
            : pageTexts.Format("minutes_with_duration", ("minutes", minutes), ("duration", duration));
    }
}
