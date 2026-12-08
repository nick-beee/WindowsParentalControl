using System.Text.Json.Nodes;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// A Bot API call that the bot makes after the commit of its database change (design D4: the offset and the state
/// change commit first, then the bot talks to Telegram). A text is a function of the markup, so the bot can send it
/// again as plain text after Telegram refused the HTML (design Risks).
/// </summary>
public abstract record TelegramAction;

/// <summary>A new message. If <see cref="TicketId"/> is set, the message id and the HTML text go into that ticket.</summary>
public sealed record SendAction(long ChatId, Func<TelegramMarkup, string> Text, JsonNode? Keyboard = null, long? TicketId = null) : TelegramAction;

/// <summary>A change of a sent message, for example a card with its answer.</summary>
public sealed record EditAction(long ChatId, long MessageId, Func<TelegramMarkup, string> Text, JsonNode? Keyboard = null) : TelegramAction;

/// <summary>The short answer to a button tap.</summary>
public sealed record AnswerAction(string CallbackId, string Text) : TelegramAction;

/// <summary>The inline keyboard of a message. The callback data of each button is <c>t:&lt;ticket&gt;:&lt;option&gt;</c>.</summary>
public static class Keyboard
{
    public const string Prefix = "t:";

    public static string Data(long ticketId, string option) =>
        Prefix + ticketId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + option;

    /// <summary>Parses <c>t:&lt;ticket&gt;:&lt;option&gt;</c>. The option is 1 to 8 ASCII letters or digits.</summary>
    public static bool TryParse(string? data, out long ticketId, out string option)
    {
        ticketId = 0;
        option = "";
        if (data is null || data.Length > 64 || !data.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        var parts = data.Split(':');
        if (parts.Length != 3 || !long.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ticketId))
            return false;
        option = parts[2];
        return option.Length is >= 1 and <= 8 && option.All(char.IsAsciiLetterOrDigit);
    }

    /// <summary>A keyboard with one row per item of <paramref name="rows"/>.</summary>
    public static JsonObject Rows(long ticketId, IEnumerable<IEnumerable<(string Label, string Option)>> rows) => new()
    {
        ["inline_keyboard"] = new JsonArray(rows.Select(row => (JsonNode)new JsonArray(row
            .Select(b => (JsonNode)new JsonObject { ["text"] = b.Label, ["callback_data"] = Data(ticketId, b.Option) }).ToArray())).ToArray()),
    };

    /// <summary>An empty keyboard: it removes the buttons of an edited message.</summary>
    public static JsonObject None() => new() { ["inline_keyboard"] = new JsonArray() };
}

/// <summary>Removes the command list of the scope of an old Parent Chat (telegram-menu, design D2). An error is ignored.</summary>
public sealed record DeleteCommandsAction(long ChatId) : TelegramAction;

/// <summary>
/// The inline keyboard of the Parent Menu (telegram-menu, design D3). The callback data of each button is
/// <c>m:&lt;ticket&gt;:&lt;code&gt;</c>; the prefix lets the bot know a menu tap also when its ticket is gone.
/// </summary>
public static class MenuKeyboard
{
    public const string Prefix = "m:";

    public static string Data(long ticketId, string code) =>
        Prefix + ticketId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + code;

    /// <summary>Parses <c>m:&lt;ticket&gt;:&lt;code&gt;</c>. The code is 1 to 8 ASCII letters or digits.</summary>
    public static bool TryParse(string? data, out long ticketId, out string code)
    {
        ticketId = 0;
        code = "";
        if (data is null || data.Length > 64 || !data.StartsWith(Prefix, StringComparison.Ordinal))
            return false;
        var parts = data.Split(':');
        if (parts.Length != 3 || !long.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out ticketId))
            return false;
        code = parts[2];
        return code.Length is >= 1 and <= 8 && code.All(char.IsAsciiLetterOrDigit);
    }

    /// <summary>The keyboard: <paramref name="before"/> (rows with their own data, for example end buttons of Breaks), then the menu rows.</summary>
    public static JsonObject Rows(long ticketId, IEnumerable<IEnumerable<Domain.ParentMenu.MenuButton>> rows, JsonArray? before = null)
    {
        var all = new JsonArray();
        foreach (var row in before ?? [])
            all.Add(row?.DeepClone());
        foreach (var row in rows)
            all.Add(new JsonArray(row.Select(b => (JsonNode)new JsonObject { ["text"] = b.Label, ["callback_data"] = Data(ticketId, b.Code) }).ToArray()));
        return new JsonObject { ["inline_keyboard"] = all };
    }
}
