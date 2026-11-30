namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The German texts of Server Mode (central-policy-server, design D12, D13) for the local web admin, the Admin app and
/// the Telegram bot. The Domain holds them, so the service and the Admin app show the same text.
/// </summary>
public static class ServerModeTexts
{
    /// <summary>The text of the local web admin and of the Admin app in Server Mode, with the server address.</summary>
    public static string Managed(string serverUrl) => $"Dieser PC wird vom Server {serverUrl} verwaltet.";

    /// <summary>The text of the read-only policy editors of the Admin app in Server Mode (design D12).</summary>
    public static string ReadOnlyEditors(string serverUrl) =>
        Managed(serverUrl) + " Limits, Zeitpläne, Ausnahmen, Pausen und Nachrichten ändern Sie in der Web-Verwaltung des Servers. "
        + "Bonusminuten, die Zeitzone, Telegram, die Anmeldung (TOTP) und der Datenordner bleiben hier änderbar.";

    /// <summary>The Telegram answer if a Device Policy Edit does not reach the server (design D13).</summary>
    public const string PolicyEditUnreachable = "Der Server ist nicht erreichbar. Die Änderung gilt nicht.";

    /// <summary>The Telegram answer if the server refuses a Device Policy Edit.</summary>
    public const string PolicyEditRefused = "Der Server hat die Änderung abgelehnt. Die Änderung gilt nicht.";

    /// <summary>The Telegram answer if the server accepted a Device Policy Edit. The PC applies it with the next revision.</summary>
    public static string PolicyEditAccepted(long? revision) =>
        revision is { } number
            ? $"Der Server hat die Änderung übernommen (Revision {number}). Der PC wendet sie in wenigen Sekunden an."
            : "Der Server hat die Änderung übernommen. Der PC wendet sie in wenigen Sekunden an.";
}
