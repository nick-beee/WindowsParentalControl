using System.Globalization;

namespace ParentalControl.Domain.Messages;

/// <summary>
/// The fixed session messages of the service per Language Preset. The parent cannot edit them.
/// </summary>
public static class SessionTexts
{
    private static readonly (string Key, string De, string En)[] Rows =
    {
        ("logon_title", "Parental Control — Hallo!", "Parental Control — Session Started"),
        ("logon_body",
            "Hallo, {username}!\n\n• Deine Bildschirmzeit heute: {time}\n• Computerzeit: {start} – {end} Uhr\n\nDu bekommst eine Warnung, bevor deine Zeit um ist.",
            "Hello, {username}!\n\n• Screen time today: {time}\n• Allowed hours: {start} – {end}\n\nYou get a warning before your time ends."),
        ("duration_hours", "{hours} {hours|Stunde|Stunden}", "{hours} {hours|hour|hours}"),
        ("duration_hours_minutes",
            "{hours} {hours|Stunde|Stunden} {minutes} {minutes|Minute|Minuten}",
            "{hours} {hours|hour|hours} {minutes} {minutes|minute|minutes}"),
        ("duration_minutes", "{minutes} {minutes|Minute|Minuten}", "{minutes} {minutes|minute|minutes}"),
        ("warn_title", "Parental Control — Bildschirmzeit", "Parental Control — Screen Time Warning"),
        ("curfew_warn_title", "Parental Control — Computerzeit", "Parental Control — Curfew Warning"),
        ("break_title", "Parental Control — Pause", "Parental Control — Break"),
        ("cbreak_warn",
            "In {minutes} {minutes|Minute|Minuten} beginnt die Pause für {name}. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen.",
            "The break for {name} starts in {minutes} {minutes|minute|minutes}. Please save your work. Your programs stay open."),
        ("cbreak_start",
            "Pause für {name}! Der Computer pausiert {name} jetzt für {minutes} {minutes|Minute|Minuten}, bis {break_end} Uhr. Nichts wird geschlossen. Andere Programme kannst du weiter benutzen.",
            "Break for {name}! The {name} programs pause now for {minutes} {minutes|minute|minutes}, until {break_end}. Nothing closes. You can use your other programs."),
        ("cbreak_running",
            "Die Pause für {name} dauert noch bis {break_end} Uhr ({minutes} {minutes|Minute|Minuten}). Das Programm bleibt offen und läuft danach weiter.",
            "The break for {name} lasts until {break_end} ({minutes} {minutes|minute|minutes} left). The program stays open and continues after the break."),
        ("cbreak_end",
            "Die Pause für {name} ist vorbei. Deine Programme laufen weiter.",
            "The break for {name} is over. Your programs continue."),
        ("lock_title", "Parental Control — Computer wird gesperrt", "Parental Control — Screen Lock"),
        ("lock_countdown",
            "(Der Computer wird in {seconds} {seconds|Sekunde|Sekunden} gesperrt.)",
            "(The computer locks in {seconds} {seconds|second|seconds}.)"),
        ("resume_lock_title", "Parental Control — Computer gesperrt", "Parental Control — Computer Locked"),
        ("resume_lock_body",
            "Du hast pausierte Programme immer wieder fortgesetzt. Darum bleibt der Computer heute gesperrt. Deine Eltern können die Sperre beenden.",
            "You resumed paused programs again and again. So the computer stays locked today. Your parent can end the lock."),
        // A Resume Lock that a Category Break ends (change category-break-messages, design D4).
        ("resume_lock_break_body",
            "Du hast pausierte Programme immer wieder fortgesetzt. Darum bleibt der Computer bis zum Ende der Pause für {name} um {break_end} Uhr gesperrt.",
            "You resumed paused programs again and again. So the computer stays locked until the break for {name} ends at {break_end}."),
        ("session_ended", "Deine Eltern beenden jetzt deine Sitzung.", "Administrator has terminated this session."),
        ("bonus_title", "Parental Control — Mehr Zeit!", "Parental Control — Extra Time Approved!"),
        ("bonus_body",
            "Super! Deine Eltern haben dir für heute +{minutes} {minutes|Minute|Minuten} Bildschirmzeit gegeben.",
            "Good news! Your parent approved +{minutes} {minutes|minute|minutes} of screen time for today."),
        // change bedtime-extension, design D7, D8
        ("bonus_until_body",
            "Super! Deine Eltern haben dir für heute +{minutes} {minutes|Minute|Minuten} Bildschirmzeit gegeben, und heute darfst du bis {end} Uhr.",
            "Good news! Your parent approved +{minutes} {minutes|minute|minutes} of screen time for today, and you may stay until {end} today."),
        ("bedtime_title", "Parental Control — Heute länger", "Parental Control — Later End Today"),
        ("bedtime_body", "Heute darfst du länger: bis {end} Uhr.", "You may stay longer today: until {end}."),
        ("breaks_off_title", "Parental Control — Pausen", "Parental Control — Breaks"),
        ("breaks_off_body",
            "Deine Eltern haben die Pausen für heute ausgeschaltet. Morgen gelten sie wieder.",
            "Your parent turned the breaks off for today. They apply again tomorrow."),
        ("breaks_on_body", "Die Pausen gelten heute wieder.", "The breaks apply again today."),
        ("exception_title", "Parental Control — Neuer Zeitplan", "Parental Control — Schedule Approved!"),
        ("exception_body",
            "Deine Eltern haben für den {date} einen besonderen Zeitplan erlaubt: {minutes} {minutes|Minute|Minuten}, von {start} bis {end} Uhr.",
            "Your parent approved a special schedule for {date} ({minutes} {minutes|minute|minutes}, {start}–{end})."),
        ("weekly_title", "Parental Control — Neuer Wochenplan", "Parental Control — Weekly Schedule Approved!"),
        ("weekly_body",
            "Deine Eltern haben deinen Plan für jeden {day} geändert: {minutes} {minutes|Minute|Minuten}, von {start} bis {end} Uhr.",
            "Your parent changed the weekly schedule for {day} ({minutes} {minutes|minute|minutes}, {start}–{end})."),
        ("declined_title", "Parental Control — Anfrage abgelehnt", "Parental Control — Request Declined"),
        ("declined_with_reason", "Deine Eltern haben deine Anfrage abgelehnt: „{reason}“", "Your request was declined: \"{reason}\""),
        ("declined",
            "Deine Eltern haben deine Anfrage abgelehnt.",
            "Your parent declined your request for more screen time."),
        ("message_title", "Parental Control — Nachricht von deinen Eltern", "Parental Control — Message"),
        ("message_urgent_title", "🚨 Parental Control — Wichtig", "🚨 Parental Control — Urgent"),
        ("decline_reason_1", "Mach zuerst deine Hausaufgaben.", "Finish your homework first."),
        ("decline_reason_2", "Es ist Zeit zum Schlafen oder Ausruhen.", "It is time to sleep or rest."),
        ("decline_reason_3", "Gleich gibt es Essen mit der Familie.", "It is time for a family meal."),
        ("decline_reason_4",
            "Heute gibt es weniger Spielzeit, weil du dich nicht an eine Regel gehalten hast.",
            "Play time is limited because a rule was broken."),
        ("decline_reason_default", "Deine Eltern haben die Anfrage abgelehnt.", "Your parent declined the request."),
        ("date_format", "dd.MM.yyyy", "yyyy-MM-dd"),
        ("day_monday", "Montag", "Monday"),
        ("day_tuesday", "Dienstag", "Tuesday"),
        ("day_wednesday", "Mittwoch", "Wednesday"),
        ("day_thursday", "Donnerstag", "Thursday"),
        ("day_friday", "Freitag", "Friday"),
        ("day_saturday", "Samstag", "Saturday"),
        ("day_sunday", "Sonntag", "Sunday"),
    };

    private static readonly IReadOnlyDictionary<string, TextSet> Sets = TextCatalog.Build(Rows);

    public static TextSet For(string? preset) => TextCatalog.For(Sets, preset);

    /// <summary>The key of a weekday name, for example "day_monday".</summary>
    public static string DayKey(DayOfWeek day) => "day_" + day.ToString().ToLowerInvariant();

    public static string DayName(TextSet texts, DayOfWeek day) => texts[DayKey(day)];

    public static string FormatDate(TextSet texts, DateOnly date) =>
        date.ToString(texts["date_format"], CultureInfo.InvariantCulture);

    /// <summary>
    /// A duration in words: "45 Minuten" below one hour, "2 Stunden" for whole hours, else "1 Stunde 30 Minuten".
    /// </summary>
    public static string Duration(TextSet texts, int totalMinutes)
    {
        var minutes = Math.Max(0, totalMinutes);
        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0) return texts.Format("duration_minutes", ("minutes", rest));
        if (rest == 0) return texts.Format("duration_hours", ("hours", hours));
        return texts.Format("duration_hours_minutes", ("hours", hours), ("minutes", rest));
    }
}
