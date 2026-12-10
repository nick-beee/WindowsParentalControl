using System.Globalization;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Schedule;

namespace ParentalControl.Domain.ParentMenu;

/// <summary>
/// The German texts of the Parent Menu (change <c>telegram-menu</c>, design D1). Both bots use them; the server bot
/// with HTML, the PC bot with legacy Markdown. A method that takes a name escapes it with the markup and cuts it to 64
/// characters.
/// </summary>
public static class MenuTexts
{
    public const string StatusButton = "📊 Status";
    public const string TimeButton = "➕ Zeit geben";
    public const string BedtimeButton = "🌙 Schlafenszeit";
    public const string BreaksButton = "⏸ Pausen heute aus";
    public const string LockButton = "🔒 PC sperren";
    public const string EndBreakButton = "⏹ Pause beenden";
    public const string BackButton = "⬅️ Zurück";
    public const string AllButton = "Alle";

    public const string Plus30Button = "+30 Min.";
    public const string Plus60Button = "+60 Min.";
    public const string NoEndButton = "Kein Ende heute";
    public const string NoEndConfirmButton = "✅ Ja, kein Ende heute";
    public const string BreaksOffButton = "Pausen heute aus";
    public const string BreaksOnButton = "Pausen wieder an";
    public const string LockConfirmButton = "🔒 Ja, jetzt sperren";

    /// <summary>The answer of a tap on an old or replaced menu (spec "Old menus expire").</summary>
    public const string Stale = "Das Menü war veraltet. Hier ist es neu.";

    public const string PickDevice = "🖥 Für welchen PC?";
    public const string PickChild = "👤 Für welches Kind?";
    public const string NoChildren = "ℹ️ Auf diesem PC gibt es kein eingeschränktes Kinderkonto.";
    public const string NoDevices = "Es ist noch kein PC mit dem Server gekoppelt.";
    public const string NoBreaks = "ℹ️ Gerade läuft keine Pause.";
    public const string Sending = "⏳ Wird an den PC gesendet …";

    /// <summary>The label of a button "+N Min." of the time screen.</summary>
    public static string GrantButton(int minutes) => "+" + minutes.ToString(CultureInfo.InvariantCulture) + " Min.";

    private static string Name(TelegramMarkup m, string name) => m.Escape(ParentTelegramTexts.Limit(name, 64));

    /// <summary>The text of the main menu.</summary>
    public static string Home(TelegramMarkup m) => "🛡️ " + m.Bold("Parental Control") + "\nWas möchtest du tun?";

    public static string TimeScreen(TelegramMarkup m, string name) =>
        "➕ " + m.Bold("Zeit geben") + " für " + Name(m, name) + "\nWie viel Zeit gibt es heute zusätzlich?";

    /// <summary>The result of a grant, for example "✅ +30 Min. für heute gegeben."</summary>
    /// <summary>The result of a grant; with <paramref name="movedEnd"/> it names today's new end (change <c>bonus-moves-today-end</c>).</summary>
    public static string Granted(int minutes, TimeOnly? movedEnd = null) =>
        "✅ +" + minutes.ToString(CultureInfo.InvariantCulture) + " Min. für heute gegeben."
        + (movedEnd is { } end ? " " + TodayTelegramTexts.EndText(end) + "." : "");

    public static string BedtimeScreen(TelegramMarkup m, string name, TimeOnly? end, bool extended) =>
        "🌙 " + m.Bold("Schlafenszeit") + " für " + Name(m, name) + "\n"
        + (end is { } e ? TodayTelegramTexts.EndText(e) + (extended ? " (verlängert)" : "") : TodayTelegramTexts.NoSchedule);

    public static string NoEndQuestion(TelegramMarkup m, string name) =>
        "🌙 Wirklich kein Ende heute für " + Name(m, name) + "?\nDann geht die Computerzeit heute bis "
        + TodayEnd.Text(TodayEnd.NoEnd) + " Uhr.";

    public static string BreaksScreen(TelegramMarkup m, string name, bool breaksOff, bool feature) =>
        "⏸ " + m.Bold("Pausen") + " für " + Name(m, name) + "\nPausen heute: " + (breaksOff ? "aus" : "an")
        + (feature ? "" : "\n" + TodayTelegramTexts.FeatureMissing);

    public static string LockQuestion(TelegramMarkup m, string name) =>
        "🔒 PC von " + Name(m, name) + " jetzt sperren?\n" + Name(m, name) + " sieht "
        + MenuScreens.LockSeconds.ToString(CultureInfo.InvariantCulture)
        + " Sekunden lang eine Warnung, dann sperrt der PC. Kein Programm wird geschlossen.";

    /// <summary>The result of the lock on the PC bot: the countdown runs.</summary>
    public static string LockStarted(TelegramMarkup m, string name) =>
        "🔒 Der PC von " + Name(m, name) + " sperrt in " + MenuScreens.LockSeconds.ToString(CultureInfo.InvariantCulture) + " Sekunden.";

    /// <summary>The result of the lock command of the server.</summary>
    public static string Locked(TelegramMarkup m, string name) => "🔒 Der PC von " + Name(m, name) + " ist gesperrt.";

    public static string NotSignedIn(TelegramMarkup m, string name) => "ℹ️ " + Name(m, name) + " ist nicht angemeldet. Es ist nichts passiert.";

    /// <summary>The lines of <c>/help</c> for the menu and its direct commands (one line each, with a line break after each).</summary>
    public static string HelpLines(TelegramMarkup m) =>
        "• " + m.Code("/menu") + " — Hauptmenü mit Knöpfen\n"
        + "• " + m.Code("/zeit") + " — Zeit geben (+15, +30 oder +60 Min.)\n"
        + "• " + m.Code("/schlafenszeit") + " — Heute länger (+30, +60 Min. oder kein Ende)\n"
        + "• " + m.Code("/pausen") + " — Pausen heute aus oder wieder an\n"
        + "• " + m.Code("/sperren") + " — PC sperren (15 Sekunden Warnung)\n";

    /// <summary>A result line below the text of a screen.</summary>
    public static string WithResult(string screen, string result) => screen + "\n\n" + result;
}
