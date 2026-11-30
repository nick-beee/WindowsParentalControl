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
}
