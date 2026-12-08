using System.Globalization;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// The German texts of the bot of the Policy Server (server-telegram, design D12). The bot has no language choice. A
/// method that takes a value from a device or from Telegram escapes it with the markup.
/// </summary>
public static class ServerTelegramTexts
{
    public const string NotAllowed = "Nicht erlaubt.";
    public const string ChatBound = "Dieser Chat ist jetzt mit dem Parental-Control-Server verbunden.";
    public const string ChatUnbound = "Dieser Chat ist nicht mehr verbunden.";
    public const string CodeWrong = "Der Code ist falsch, abgelaufen oder schon benutzt. Erzeuge in der Web-Verwaltung des Servers einen neuen Code.";
    public const string OnlyPrivateChat = "Nur ein privater Chat kann mit dem Server verbunden werden.";
    public const string NotAvailable = "Diese Funktion gibt es für einen PC im Server-Modus noch nicht. Sie kommt mit einer späteren Version.";
    public const string AlreadyAnswered = "Die Anfrage ist schon beantwortet.";
    public const string ButtonExpired = "Dieser Knopf ist abgelaufen.";
    public const string UnknownButton = "Ungültiger Befehl.";
    public const string DayPast = "Der Tag dieser Anfrage ist schon vorbei. Die Änderung gilt nicht.";
    public const string UserGone = "Diesen Benutzer gibt es in der Richtlinie des PCs nicht mehr. Die Änderung gilt nicht.";
    public const string DeviceGone = "Dieser PC ist vom Server entfernt.";
    public const string ChangeRefused = "Die Änderung ergibt keine gültige Richtlinie. Sie gilt nicht.";
    public const string Offline = "Der PC ist gerade offline. Die Änderung gilt, sobald er sich meldet.";
    public const string NotReachable = "Der PC war nicht erreichbar. Es ist nichts passiert.";
    public const string Sending = "Wird an den PC gesendet …";
    public const string NoDevices = "Es ist noch kein PC mit dem Server gekoppelt.";
    public const string PickDevice = "Für welchen PC?";
    public const string All = "Alle";
    public const string NoBreaks = "ℹ️ Gerade läuft keine Pause.";
    public const string ReasonTimeout = "Die Zeit für den Grund ist abgelaufen. Tippe noch einmal auf „Eigenen Grund schreiben“.";
    public const string TestMessage = "✅ Testnachricht vom Parental-Control-Server. Der Bot funktioniert.";
    public const string SelfConfirmed = "Anmeldung bestätigt.";
    public const string ChooseReason = "Grund wählen:";
    public const string WriteReason = "Grund schreiben …";
    public const string Declined = "Abgelehnt.";

    private static string Time(DateTime local) => local.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Help(TelegramMarkup m) =>
        "🛡️ " + m.Bold("Parental Control – Server") + "\n\n"
        + "Befehle:\n"
        + Domain.ParentMenu.MenuTexts.HelpLines(m)
        + "• " + m.Code("/status") + " — Stand jedes PCs: zuletzt gesehen, Richtlinie, Bildschirmzeit heute, offene Anfragen\n"
        + "• " + m.Code("/break") + " — Laufende Pausen anzeigen und eine Pause beenden\n"
        + Domain.Schedule.TodayTelegramTexts.HelpLine(m) + "\n"
        + "• " + m.Code("/capture") + " und " + m.Code("/ask") + " — Für einen PC im Server-Modus noch nicht verfügbar\n"
        + "• " + m.Code("/help") + " — Diese Hilfe anzeigen\n\n"
        + "Die Anfragen der Kinder und die Meldungen der PCs kommen von selbst in diesen Chat.";

    /// <summary>The text that a card gets below its old text when a request is answered.</summary>
    public static string ApprovedMinutes(int minutes, DateTime answeredLocal) =>
        $"✅ Erlaubt: +{minutes.ToString(CultureInfo.InvariantCulture)} Min. (beantwortet um {Time(answeredLocal)})";

    public static string ApprovedDay(DateOnly date, DateTime answeredLocal) =>
        $"✅ Erlaubt nur für den {date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)} (beantwortet um {Time(answeredLocal)})";

    public static string ApprovedWeekly(DayOfWeek day, DateTime answeredLocal) =>
        $"🌟 Erlaubt für jeden {SessionTexts.DayName(SessionTexts.For(LanguagePreset.De), day)} (beantwortet um {Time(answeredLocal)})";

    public static string DeclinedLine(string? reasonLabel, DateTime answeredLocal) =>
        reasonLabel is null
            ? $"❌ Abgelehnt (beantwortet um {Time(answeredLocal)})"
            : $"❌ Abgelehnt: {reasonLabel} (beantwortet um {Time(answeredLocal)})";

    public const string DeclineMenuTitle = "❌ Wähle den Grund für die Ablehnung:";
    public const string WriteReasonPrompt = "✍️ Schreibe den Grund für die Ablehnung als nächste Nachricht. Du hast 3 Minuten Zeit.";

    public static string LoginConfirmed(DateTime local) => $"✅ Anmeldung als Administrator bestätigt um {Time(local)}.";

    public static string Locked(DateTime local) => $"🔒 Der PC ist gesperrt (um {Time(local)}).";

    public const string LockNotSignedIn = "ℹ️ Diese Sitzung gibt es auf dem PC nicht mehr. Es ist nichts passiert.";
    public const string CommandFailed = "⚠️ Der PC konnte den Befehl nicht ausführen.";

    public static string BreakEnded(string escapedName) => Domain.Breaks.BreakTelegramTexts.Ended(escapedName);

    public static string CapNotice(string escapedDevice) =>
        $"⚠️ Zu viele Meldungen von {escapedDevice}. Weitere Meldungen in dieser Stunde werden verworfen.";

    /// <summary>The German text of an error code of <see cref="TelegramErrors"/> for the web admin.</summary>
    public static string? Error(string? code) => code switch
    {
        null => null,
        TelegramErrors.Conflict => "Ein anderes Programm fragt diesen Bot ab (Telegram 409). Ein PC im Local Mode oder ein zweiter Server nutzt vermutlich denselben Token.",
        TelegramErrors.Unauthorized => "Telegram lehnt den Bot-Token ab. Erzeuge bei BotFather einen neuen Token und trage ihn hier ein.",
        TelegramErrors.Network => "Telegram ist nicht erreichbar. Der Server versucht es weiter.",
        TelegramErrors.Busy => "Telegram ist gerade überlastet. Der Server versucht es weiter.",
        TelegramErrors.ChatUnreachable => "Der verbundene Chat hat den Bot blockiert oder gibt es nicht mehr. Entsperre den Bot in Telegram oder verbinde einen Chat neu.",
        _ => "Unbekannter Fehler von Telegram.",
    };

    public const string TokenRefused = "Telegram lehnt diesen Bot-Token ab. Prüfe den Token von BotFather.";
    public const string TokenShape = "Das ist kein Bot-Token. Ein Token hat die Form 123456789:ABC… (von BotFather).";
    public const string TelegramUnreachable = "Telegram ist nicht erreichbar. Versuche es später noch einmal.";
    public const string NoBot = "Es ist noch kein Bot eingerichtet.";
    public const string NoChat = "Es ist noch kein Chat verbunden. Erzeuge einen Verbindungscode und sende ihn an den Bot.";
    public const string NoOffer = "Es gibt kein offenes Angebot eines PCs.";
    public const string HasBot = "Der Server hat schon einen Bot. Entferne ihn zuerst.";
    public const string TestFailed = "Die Testnachricht konnte nicht gesendet werden.";
}
