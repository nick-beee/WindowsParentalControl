namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The German texts of Server Mode (central-policy-server, design D12; server-telegram) for the local web admin and the Telegram
/// bot. The web admin has a copy of <see cref="Managed"/> in <c>de.ts</c>. The Admin app is English: its texts are in
/// <c>ServerLinkStatus</c> (Core).
/// </summary>
public static class ServerModeTexts
{
    /// <summary>The text of the local web admin in Server Mode, with the server address.</summary>
    public static string Managed(string serverUrl) => $"Dieser PC wird vom Server {serverUrl} verwaltet.";

    /// <summary>
    /// The answer of the bot of the PC if a button of an older card is tapped while the PC is in Server Mode
    /// (server-telegram, design D1): the bot runs on the server.
    /// </summary>
    public const string BotOnServer = "Dieser PC wird vom Server verwaltet. Beantworte die Anfrage im Chat des Server-Bots.";
}
