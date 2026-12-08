namespace ParentalControl.Domain.ParentMenu;

/// <summary>One entry of the command list of <c>setMyCommands</c>: the command without "/" and its German description.</summary>
public sealed record BotCommandItem(string Command, string Description);

/// <summary>
/// The command list of the bots for the Parent Chat (change <c>telegram-menu</c>, design D2). Telegram allows 1 to 32
/// characters of a-z, 0-9 and "_" for a command and 1 to 256 characters for a description.
/// </summary>
public static class BotCommandList
{
    /// <summary>The list of the bot of the Policy Server.</summary>
    public static IReadOnlyList<BotCommandItem> Server { get; } =
    [
        new("menu", "Hauptmenü mit Knöpfen"),
        new("status", "Stand heute: Bildschirmzeit, online, offene Anfragen"),
        new("zeit", "Zeit geben: +15, +30 oder +60 Minuten"),
        new("schlafenszeit", "Heute länger: +30, +60 Minuten oder kein Ende"),
        new("pausen", "Pausen heute aus oder wieder an"),
        new("sperren", "PC sperren (15 Sekunden Warnung)"),
        new("break", "Laufende Pause beenden"),
        new("help", "Hilfe und alle Befehle"),
    ];

    /// <summary>The list of the PC bot in Local Mode: the server list and the live functions of the PC.</summary>
    public static IReadOnlyList<BotCommandItem> Local { get; } =
    [
        .. Server,
        new("ask", "Dem Kind eine Nachricht mit Antwort senden"),
        new("capture", "Screenshot des Desktops machen"),
    ];
}
