namespace ParentalControl.Domain.Messages;

/// <summary>
/// The texts of the Session Agent (widget, tray menu, prompt dialog, full-screen settings) per Language Preset.
/// The parent cannot edit them.
/// </summary>
public static class AgentTexts
{
    /// <summary>The limit of <c>NotifyIcon.Text</c>.</summary>
    public const int TrayTooltipMaxLength = 63;

    private static readonly (string Key, string De, string En)[] Rows =
    {
        ("tray_user", "Konto: {username}", "Account: {username}"),
        ("tray_toggle_widget", "⏱ Widget zeigen / verstecken", "⏱ Show / Hide Widget"),
        ("tray_fullscreen_settings", "⚙️ Einstellungen für Vollbild", "⚙️ Fullscreen Settings"),
        ("tray_request", "🎮 Mehr Bildschirmzeit wünschen...", "🎮 Ask for More Screen Time..."),
        ("tray_unrestricted", "Parental Control: Konto ohne Grenzen", "Parental Control: Unrestricted Account"),
        // The lock texts per Lock Reason (widget-shows-schedule-lock-after-break). Only the Break text says "Pause".
        ("tray_locked", "Parental Control: Gesperrt (Zeit läuft nicht)", "Parental Control: Locked (time stopped)"),
        ("tray_locked_schedule", "Parental Control: Gesperrt (keine Computerzeit)", "Parental Control: Locked (outside allowed hours)"),
        ("tray_locked_allowance", "Parental Control: Gesperrt (Zeit für heute um)", "Parental Control: Locked (no time left today)"),
        ("tray_locked_break", "Parental Control: Gesperrt (Pause)", "Parental Control: Locked (break)"),
        ("tray_remaining_hours",
            "Parental Control: noch {hours} Std. {minutes} Min.",
            "Parental Control: {hours}h {minutes}m left"),
        ("tray_remaining_minutes",
            "Parental Control: noch {minutes} {minutes|Minute|Minuten}",
            "Parental Control: {minutes} {minutes|minute|minutes} left"),
        // One line per running Category Break (category-breaks, design D7), in the widget and the tray tooltip.
        ("category_break_line", "{name}: Pause bis {break_end}", "{name}: break until {break_end}"),
        ("widget_remaining_label", "RESTZEIT HEUTE", "TIME LEFT TODAY"),
        // The Break Countdown and the remaining time of the Compact Counter (widget-break-countdown, design D6).
        ("widget_break_in", "Pause in {minutes} Min.", "Break in {minutes} min"),
        ("widget_break_now", "Pause gleich", "Break now"),
        ("widget_today_left", "Heute noch {time}", "{time} left today"),
        // The remaining time in whole minutes, rounded up (widget-minutes-only, design D2).
        ("widget_time_minutes", "{minutes} Min.", "{minutes} min"),
        ("widget_time_hours", "{hours} Std.", "{hours} h"),
        ("widget_time_hours_minutes", "{hours} Std. {minutes} Min.", "{hours} h {minutes} min"),
        ("widget_settings_tooltip", "Einstellungen für Vollbild", "Fullscreen Settings"),
        ("widget_collapse_tooltip", "Widget verkleinern", "Collapse Widget"),
        ("widget_expand_tooltip", "Widget vergrößern", "Expand Widget"),
        ("widget_curfew_tooltip",
            "Die Computerzeit endet vor deiner Bildschirmzeit.",
            "The allowed hours end before your daily time."),
        ("widget_curfew_empty", "Computerzeit: --:--", "Allowed hours: --:--"),
        ("widget_locked", "⏸ Gesperrt (Zeit läuft nicht)", "⏸ Locked (time stopped)"),
        ("widget_locked_schedule", "🌙 Gesperrt (keine Computerzeit)", "🌙 Locked (outside allowed hours)"),
        ("widget_locked_allowance", "⏸ Gesperrt (Zeit für heute um)", "⏸ Locked (no time left today)"),
        ("widget_locked_break", "⏸ Gesperrt (Pause)", "⏸ Locked (break)"),
        ("widget_request_button", "🎮 Mehr Zeit wünschen", "🎮 Ask for More Time"),
        ("request_window_title", "Mehr Zeit wünschen", "Ask for More Time"),
        ("request_window_unavailable",
            "Das Anfragefenster geht gerade nicht. Frag deine Eltern direkt.",
            "The request window does not work right now. Ask your parents directly."),
        ("widget_declined_title", "❌ Anfrage abgelehnt", "❌ Request Declined"),
        ("widget_declined_default", "Deine Eltern haben die Anfrage abgelehnt.", "Your parent declined the request."),
        ("status_unrestricted", "Konto ohne Grenzen", "Unrestricted account"),
        ("prompt_window_title", "Nachricht von deinen Eltern", "Message from Your Parent"),
        ("prompt_title", "Nachricht von deinen Eltern", "Message from Your Parent"),
        ("prompt_urgent_title", "🚨 WICHTIGE NACHRICHT VON DEINEN ELTERN", "🚨 URGENT MESSAGE FROM YOUR PARENT"),
        ("prompt_yes", "✅ Ja / Okay", "✅ Yes / OK"),
        ("prompt_no", "❌ Nein", "❌ No"),
        ("prompt_reason_label", "Warum nicht? Wähle einen Grund oder schreib selbst:", "Pick or type a reason:"),
        ("prompt_back", "Zurück", "Back"),
        ("prompt_send", "Grund senden 📤", "Send Reason 📤"),
        ("prompt_no_reason", "Ohne Grund abgelehnt", "Declined without a reason"),
        ("fs_window_title", "Einstellungen für Vollbild", "Fullscreen Display Settings"),
        ("fs_heading", "⚙️ Position bei Vollbild (Spiel / Video)", "⚙️ Position in Fullscreen (Game / Video)"),
        ("fs_corner_label", "Ecke:", "Corner:"),
        ("fs_corner_top_right", "Oben rechts", "Top right"),
        ("fs_corner_top_left", "Oben links", "Top left"),
        ("fs_corner_bottom_right", "Unten rechts", "Bottom right"),
        ("fs_corner_bottom_left", "Unten links", "Bottom left"),
        ("fs_monitor_label", "Bildschirm (bei mehreren):", "Target Screen (Multi-Monitor):"),
        ("fs_monitor_item", "Bildschirm {number} [{width}x{height}]", "Monitor {number} [{width}x{height}]"),
        ("fs_monitor_item_primary",
            "Bildschirm {number} (Hauptbildschirm) [{width}x{height}]",
            "Monitor {number} (Primary) [{width}x{height}]"),
        ("fs_opacity_label", "Durchsichtig im Spiel:", "Opacity in Games:"),
        ("fs_auto_collapse", "Bei nur einem Bildschirm klein anzeigen", "Collapse to a mini pill on a single screen"),
        ("fs_preview", "👁️ Position testen (8 Sekunden)", "👁️ Test Position (8 Seconds)"),
        ("fs_cancel", "Abbrechen", "Cancel"),
        ("fs_save", "Speichern", "Save"),
    };

    private static readonly IReadOnlyDictionary<string, TextSet> Sets = TextCatalog.Build(Rows);

    public static TextSet For(string? preset) => TextCatalog.For(Sets, preset);

    /// <summary>
    /// The line of a running Category Break in the widget and the tray tooltip, for example "Spiele: Pause bis 15:15".
    /// <paramref name="endsLocal"/> is the end in the Control Time Zone as "HH:mm", from the service.
    /// </summary>
    public static string CategoryBreakLine(TextSet texts, Categories.AppCategory category, string endsLocal) =>
        texts.Format("category_break_line", ("name", CategoryNames.For(category, texts.Preset)), ("break_end", endsLocal));

    /// <summary>
    /// The lines of the running Category Breaks of a status answer, in the order of the answer. An entry with an unknown
    /// category, with System or without a time is left out: the agent shows only what it can name.
    /// </summary>
    public static IReadOnlyList<string> CategoryBreakLines(TextSet texts, IEnumerable<(string? Category, string? EndsLocal)> breaks) =>
        breaks.Where(b => !string.IsNullOrWhiteSpace(b.EndsLocal)
                          && Categories.AppCategories.TryParse(b.Category, out var c) && c != Categories.AppCategory.System)
            .Select(b =>
            {
                Categories.AppCategories.TryParse(b.Category, out var category);
                return CategoryBreakLine(texts, category, b.EndsLocal!);
            })
            .ToList();

    /// <summary>
    /// The tray tooltip: the base text and one line per running Category Break, cut to <see cref="TrayTooltipMaxLength"/>
    /// characters (the limit of <c>NotifyIcon.Text</c>).
    /// </summary>
    public static string TrayTooltip(string baseText, IReadOnlyList<string> breakLines)
    {
        var text = breakLines.Count == 0 ? baseText : baseText + "\n" + string.Join("\n", breakLines);
        return text.Length > TrayTooltipMaxLength ? text[..TrayTooltipMaxLength] : text;
    }

    /// <summary>
    /// The text of the Break Countdown (widget-break-countdown, design D6): whole minutes, rounded up, for example
    /// "Pause in 12 Min."; 0 seconds or less gives "Pause gleich", because the Break starts at the next break tick.
    /// </summary>
    public static string BreakIn(TextSet texts, int seconds) =>
        seconds <= 0
            ? texts["widget_break_now"]
            : texts.Format("widget_break_in", ("minutes", (seconds + 59) / 60));

    /// <summary>
    /// The parts of the Break Countdown row (widget-minutes-only, design D3): the text before the number, the number and
    /// the text after it, so that the widget can show the number larger. The split is at the placeholder
    /// <c>{minutes}</c> of <c>widget_break_in</c>. For 0 seconds or less, or for a text without a plain
    /// <c>{minutes}</c>, <see cref="BreakInParts.Number"/> is null and <see cref="BreakInParts.Before"/> has the whole text.
    /// </summary>
    public static BreakInParts BreakInSplit(TextSet texts, int seconds)
    {
        if (seconds <= 0) return new BreakInParts(texts["widget_break_now"], null, string.Empty);
        var minutes = (seconds + 59) / 60;
        var template = texts["widget_break_in"];
        const string placeholder = "{minutes}";
        var at = template.IndexOf(placeholder, StringComparison.Ordinal);
        if (at < 0) return new BreakInParts(BreakIn(texts, seconds), null, string.Empty);
        return new BreakInParts(
            TextTemplate.Fill(template[..at], ("minutes", minutes)),
            minutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            TextTemplate.Fill(template[(at + placeholder.Length)..], ("minutes", minutes)));
    }

    /// <summary>The row of the remaining time of the Compact Counter, for example "Heute noch 1 Std. 6 Min.".</summary>
    public static string TodayLeft(TextSet texts, int seconds) =>
        texts.Format("widget_today_left", ("time", WidgetTime(texts, seconds)));

    /// <summary>
    /// The remaining time of the widget in whole minutes, rounded up (widget-minutes-only, design D1): "42 Min." under
    /// 60 minutes, "1 Std. 6 Min." from 60 minutes, "2 Std." for whole hours; 0 seconds or less gives "0 Min.".
    /// </summary>
    public static string WidgetTime(TextSet texts, int totalSeconds)
    {
        var totalMinutes = totalSeconds <= 0 ? 0 : (totalSeconds + 59) / 60;
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        if (hours == 0) return texts.Format("widget_time_minutes", ("minutes", minutes));
        return minutes == 0
            ? texts.Format("widget_time_hours", ("hours", hours))
            : texts.Format("widget_time_hours_minutes", ("hours", hours), ("minutes", minutes));
    }

    /// <summary>The tooltip of the tray icon for the remaining time.</summary>
    public static string RemainingTooltip(TextSet texts, int remainingSeconds)
    {
        var seconds = Math.Max(0, remainingSeconds);
        var hours = seconds / 3600;
        var minutes = seconds % 3600 / 60;
        return hours > 0
            ? texts.Format("tray_remaining_hours", ("hours", hours), ("minutes", minutes))
            : texts.Format("tray_remaining_minutes", ("minutes", minutes));
    }
}

/// <summary>
/// The Break Countdown row in three parts (widget-minutes-only, design D3). <see cref="Number"/> is null when the row
/// has no number, for example "Pause gleich".
/// </summary>
public sealed record BreakInParts(string Before, string? Number, string After);
