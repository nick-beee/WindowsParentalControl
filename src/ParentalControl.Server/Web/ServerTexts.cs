namespace ParentalControl.Server.Web;

/// <summary>
/// The German texts of the server for the parent (the web admin is German). The texts of the sign-in that the PC
/// and the server share are in <c>AdminAccessTexts</c> of the Domain.
/// </summary>
public static class ServerTexts
{
    public const string HttpsOnly = "Dieser Server antwortet nur über HTTPS.";
    public const string InvalidSetupToken = "Das Setup-Token ist falsch, schon benutzt oder älter als 24 Stunden. Ein neues Setup-Token zeigt das Protokoll des Containers nach einem Neustart oder nach \"pcserver reset-admin\".";
    public const string AlreadySetUp = "Die Anmeldung ist schon eingerichtet. Melde dich mit deiner Authenticator-App an.";
    public const string NotSetUp = "Die Anmeldung ist noch nicht eingerichtet. Öffne die Web-Verwaltung und gib das Setup-Token aus dem Protokoll des Containers ein.";
    public const string SetupRestart = "Die Einrichtung ist abgelaufen. Bitte beginne noch einmal.";
    public const string DeviceAuthMissing = "Diese Geräte-Anfrage ist nicht signiert.";
    public const string DeviceAuthInvalid = "Die Signatur dieser Geräte-Anfrage ist nicht gültig.";
    public const string DeviceRemoved = "Dieser PC wurde vom Server entfernt.";
    public const string DeviceBodyTooLarge = "Diese Geräte-Anfrage ist zu groß.";
    public const string InvalidBody = "Die Anfrage ist nicht gültig.";

    // Pairing (design D7).
    public const string PairingCodeRefused = "Der Pairing-Code ist falsch, abgelaufen oder schon benutzt. Erzeuge in der Web-Verwaltung des Servers einen neuen Pairing-Code.";
    public const string PairingTooManyTries = "Zu viele falsche Pairing-Codes. Versuche es in einer Stunde noch einmal.";
    public const string PairingInvalidPolicy = "Die Richtlinie dieses PCs ist nicht gültig: ";
    public const string PairingOtherDevice = "Diese Kopplung gehört zu einem anderen PC.";

    // Admin routes of a device.
    public const string DeviceNotFound = "Diesen PC gibt es auf dem Server nicht.";
    public const string DeviceIsRemoved = "Dieser PC ist entfernt. Er bekommt keine Änderungen mehr.";
    public const string UserNotFound = "Diesen Benutzer gibt es auf diesem PC nicht.";
    public const string RuleNotFound = "Diese Regel gibt es für diesen PC nicht.";
    public const string RuleExists = "Eine Regel mit diesem Typ und diesem Muster gibt es schon.";
    public const string ExceptionNotFound = "Diese Ausnahme gibt es nicht.";
    public const string CommandNotFound = "Diesen Befehl gibt es nicht.";
    public const string DecisionNotFound = "Diese Entscheidung gibt es nicht.";
    public const string InvalidPolicy = "Die Änderung ergibt keine gültige Richtlinie für den PC: ";
    public const string InvalidDate = "Das Datum ist nicht gültig (Format JJJJ-MM-TT).";
    public const string InvalidTimes = "Die Uhrzeiten sind nicht gültig (Format HH:mm, der Beginn muss vor dem Ende liegen).";
    public const string InvalidDailyMinutes = "Die Minuten pro Tag müssen zwischen 1 und 1440 liegen.";
    public const string InvalidGrantMinutes = "Die Bonusminuten müssen zwischen 1 und 1440 liegen.";
    public const string InvalidLockSeconds = "Der Countdown muss zwischen 5 und 60 Sekunden liegen.";
    public const string InvalidCommandKind = "Unbekannter Befehl. Erlaubt sind lock, sign_out und end_break.";
    public const string InvalidResult = "Unbekanntes Ergebnis eines Befehls.";
    public const string InvalidUserId = "Die Benutzer-ID ist nicht gültig.";
    public const string InvalidId = "Die ID ist nicht gültig.";
    public const string UnknownCategory = "Diese Kategorie gibt es nicht.";
    public const string InvalidCategoryLimit = "Ein Limit muss eine ganze Zahl von 0 bis 1440 sein, oder leer für kein Limit.";
    public const string SystemNoLimit = "Die Kategorie System kann kein Limit haben.";
    public const string InvalidMatchType = "Der Regeltyp muss \"file\", \"folder\" oder \"package\" sein.";
    public const string InvalidAppLimit = "Ein App-Limit muss eine ganze Zahl von 0 bis 1440 sein, oder leer.";
    // ── category-allow-deny (design D10, D12) ──

    public const string InvalidException = "Die Ausnahme muss \"inherit\", \"allow\" oder \"block\" sein.";

    /// <summary>The 400 for a body with the old field <c>blocked</c> and without <c>exception</c>: an open page of the old version.</summary>
    public const string ReloadPage = "Bitte lade die Seite neu.";

    public const string InvalidMode = "Der Modus muss \"allowed\" oder \"blocked\" sein.";
    public const string ModeNotAllowed = "Diese Kategorie kann nicht gesperrt werden.";

    /// <summary>The 409 of a change that a PC without the feature category_modes cannot enforce.</summary>
    public static string CategoryModesUnsupported(IEnumerable<string> names) =>
        $"Diese Einstellung kennen diese PCs noch nicht: {string.Join(", ", names)}. Aktualisiere zuerst Parental Control auf diesen PCs.";

    /// <summary>The warning of the device list for a device without category_modes whose policy has no exact Legacy Shape.</summary>
    public const string CategoryModesNotKnown =
        "Dieser PC kennt die Modi der Kategorien (erlaubt oder gesperrt) nicht. Er lehnt neue Regeln ab, bis Parental Control auf ihm aktualisiert ist.";

    public const string InvalidRule = "Die Regel ist nicht gültig: ";
    public const string BreakFieldsRequired = "Die Felder enabled (true oder false), useMinutes und breakMinutes (ganze Zahlen) sind nötig.";
    public const string NoRestrictedUser = "Diesen eingeschränkten Benutzer gibt es auf diesem PC nicht.";

    // ── category-breaks (design D10, D11) ──

    /// <summary>The 409 of a Category Break Rule that is on for a device without the feature category_breaks.</summary>
    public const string CategoryBreaksUnsupported =
        "Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC.";

    public const string CategoryBreakSystem = "System kann keine Pause haben.";

    /// <summary>The warning of the device list for a device without category_breaks that has a Category Break Rule that is on.</summary>
    public const string CategoryBreaksNotKnown =
        "Dieser PC kennt seine Kategorie-Pausen nicht. Er lehnt neue Regeln ab, bis Parental Control auf ihm aktualisiert ist oder die Kategorie-Pausen aus sind.";

    /// <summary>The 400 of the settings route for the guard key policy_requires (ADR 0017).</summary>
    public const string RequiresKeyRefused = "policy_requires ist keine Einstellung. Der Server setzt diesen Schlüssel selbst.";
    public const string CategoryBreakUnknownCategory = "Diese Kategorie gibt es nicht.";

    public static string InvalidCategoryBreakRule(int minUse, int maxUse, int minBreak, int maxBreak) =>
        $"Die Spielzeit muss {minUse} bis {maxUse} Minuten haben, die Pause {minBreak} bis {maxBreak} Minuten.";
    public const string ScheduleSaved = "Der Zeitplan ist gespeichert.";

    public static string InvalidBreakRule(int minUse, int maxUse, int minBreak, int maxBreak) =>
        $"Die Nutzungszeit muss {minUse} bis {maxUse} Minuten haben, die Pause {minBreak} bis {maxBreak} Minuten.";

    public const string TimeZoneMissing = "Der PC hat noch keine Kontroll-Zeitzone gemeldet. Der Server rechnet die Tage in UTC.";

    // bedtime-extension (design D6).
    public const string BedtimeFieldsRequired = "Nötig ist addMinutes (30 oder 60) oder noEnd (true).";
    public const string BreaksOffFieldRequired = "Das Feld off (true oder false) ist nötig.";
}
