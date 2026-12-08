using System.Globalization;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Domain.Schedule;

/// <summary>
/// The German Telegram and admin texts of change <c>bedtime-extension</c>: the extra approval choice, the card line, the
/// command <c>/heute</c> and the answers of the today commands. The bot of the PC (Markdown) and of the server (HTML) use
/// the same words.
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

    /// <summary>The answer of the extra choice for a request whose day is over.</summary>
    public const string DayOver = "Der Tag der Anfrage ist schon vorbei. Die spätere Zeit gilt nur für heute.";

    public const string NoUsers = "Kein eingeschränkter Benutzer.";

    /// <summary>The extra choice of an approval, for example "⏰ +30 Min. und bis 20:15 Uhr".</summary>
    public static string ExtendButton(int minutes, TimeOnly end) =>
        $"⏰ +{minutes.ToString(CultureInfo.InvariantCulture)} Min. und bis {TodayEnd.Text(end)} Uhr";

    /// <summary>The line of a card with the extra choice (design D2).</summary>
    public static string CardLine(TimeOnly todayEnd, TimeOnly fittingEnd) =>
        $"⏰ Heute ist um {TodayEnd.Text(todayEnd)} Uhr Schluss. Damit die Zeit reicht, braucht es bis {TodayEnd.Text(fittingEnd)} Uhr.";

    /// <summary>The line below a card after the extra choice.</summary>
    public static string ApprovedUntil(int minutes, TimeOnly end, DateTime answeredLocal) =>
        $"✅ Erlaubt: +{minutes.ToString(CultureInfo.InvariantCulture)} Min. und heute bis {TodayEnd.Text(end)} Uhr " +
        $"(beantwortet um {answeredLocal.ToString("HH:mm:ss", CultureInfo.InvariantCulture)})";

    /// <summary>The short answer of a tap on the extra choice.</summary>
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
