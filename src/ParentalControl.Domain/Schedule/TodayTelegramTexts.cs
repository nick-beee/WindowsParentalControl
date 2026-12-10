using System.Globalization;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Schedule;

/// <summary>
/// The German Telegram and admin texts of change <c>bedtime-extension</c>: the approval buttons with an end and the card
/// line (change <c>bonus-moves-today-end</c>), the command <c>/heute</c> and the answers of the today commands. The bot of
/// the PC (Markdown) and of the server (HTML) use the same words.
/// </summary>
public static class TodayTelegramTexts
{
    public const string Command = "/heute";

    public const string Plus30Button = "🌙 +30 Min.";
    public const string Plus60Button = "🌙 +60 Min.";
    public const string NoEndButton = "🌙 Kein Ende heute";
    public const string BreaksOffButton = "☕ Pausen heute aus";
    public const string BreaksOnButton = "☕ Pausen wieder an";

    /// <summary>The refusal for an end that is already 23:59.</summary>
    public const string AlreadyNoEnd = "Heute gibt es schon kein Ende (23:59 Uhr).";

    /// <summary>The refusal for a user without a schedule today.</summary>
    public const string NoSchedule = "Für diesen Benutzer gibt es heute keinen Zeitplan.";

    /// <summary>The refusal of the day off for a PC without the feature <c>breaks_off_today</c>.</summary>
    public const string FeatureMissing = "Dieser PC kennt „Pausen heute aus“ noch nicht. Bitte aktualisiere Parental Control auf dem PC.";

    public const string NoUsers = "Kein eingeschränkter Benutzer.";

    /// <summary>
    /// The label of an approval button (change <c>bonus-moves-today-end</c>, design D3): "✅ +30 Min. erlauben" if the time
    /// fits before today's end, else "✅ +30 Min. (bis 20:30)" with the Fitting End at the time of the card.
    /// </summary>
    public static string ApproveButton(int minutes, TimeOnly? fittingEnd) => fittingEnd is { } end
        ? $"✅ +{minutes.ToString(CultureInfo.InvariantCulture)} Min. (bis {TodayEnd.Text(end)})"
        : ParentTelegramTexts.ApproveMinutesButton(minutes);

    /// <summary>
    /// The rows of the buttons of a card for minutes (design D3): with a label that names an end, each approval is its own
    /// row and the decline is the last row; else all buttons are one row with at most three buttons, or rows of two.
    /// </summary>
    public static List<List<T>> CardRows<T>(IReadOnlyList<T> approvals, T decline, bool withEnds)
    {
        if (withEnds)
            return approvals.Select(a => new List<T> { a }).Append([decline]).ToList();
        var buttons = approvals.Append(decline).ToList();
        return buttons.Count <= 3
            ? [buttons]
            : buttons.Select((b, i) => (b, i)).GroupBy(x => x.i / 2).Select(g => g.Select(x => x.b).ToList()).ToList();
    }

    /// <summary>The line of a card with at least one button that moves today's end (design D3).</summary>
    public static string CardLine(TimeOnly todayEnd) =>
        $"⏰ Heute ist um {TodayEnd.Text(todayEnd)} Uhr Schluss. Eine Zustimmung verschiebt das Ende, damit die Zeit reicht.";

    /// <summary>The line below a card after an approval that moved today's end.</summary>
    public static string ApprovedUntil(int minutes, TimeOnly end, DateTime answeredLocal) =>
        $"✅ Erlaubt: +{minutes.ToString(CultureInfo.InvariantCulture)} Min. und heute bis {TodayEnd.Text(end)} Uhr " +
        $"(beantwortet um {answeredLocal.ToString("HH:mm:ss", CultureInfo.InvariantCulture)})";

    /// <summary>The short answer of an approval that moved today's end.</summary>
    public static string ApprovedUntilShort(int minutes, TimeOnly end) =>
        $"+{minutes.ToString(CultureInfo.InvariantCulture)} Min. und bis {TodayEnd.Text(end)} Uhr erlaubt!";

    /// <summary>The header of <c>/heute</c>.</summary>
    public static string Header(TelegramMarkup m) => "🌙 " + m.Bold("Heute");

    /// <summary>"Heute bis 20:30 Uhr", also the answer of a bedtime button.</summary>
    public static string EndText(TimeOnly end) => $"Heute bis {TodayEnd.Text(end)} Uhr";

    /// <summary>The line of one user in <c>/heute</c>.</summary>
    public static string UserLine(TelegramMarkup m, string name, TimeOnly? end, bool extended, bool breaksOff)
    {
        var endText = end is { } e ? EndText(e) + (extended ? " (verlängert)" : "") : "kein Zeitplan";
        return $"• {m.Bold(m.Escape(ParentTelegramTexts.Limit(name, 64)))}: {endText} · Pausen: {(breaksOff ? "heute aus" : "an")}";
    }

    public const string BreaksOffDone = "Pausen heute aus. Morgen gelten sie wieder.";
    public const string BreaksOnDone = "Die Pausen gelten heute wieder.";

    /// <summary>The line of <c>/help</c>.</summary>
    public static string HelpLine(TelegramMarkup m) =>
        "• " + m.Code(Command) + " — Heute länger aufbleiben (Schlafenszeit) oder die Pausen für heute ausschalten";
}
