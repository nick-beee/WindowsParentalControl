using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.ParentMenu;

namespace ParentalControl.Core.Services;

/// <summary>
/// The Parent Menu and the command list of the PC bot in Local Mode (change <c>telegram-menu</c>, design D2, D6, D7, D8).
/// The callback data is <see cref="MenuCallback"/>; <see cref="MenuStamps"/> makes the buttons of an earlier render and
/// of an old menu invalid. The actions are the existing ones: the grant of <c>OnGrantBonusMinutesRequested</c>,
/// <see cref="TodayCommands"/>, the lock of the parent through <see cref="OnParentLockRequested"/>, and the end buttons of
/// <c>/break</c>.
/// </summary>
public sealed partial class TelegramBotService
{
    /// <summary>
    /// The lock of the parent with the countdown of <see cref="MenuScreens.LockSeconds"/> seconds for each session of a
    /// user (design D7). Returns the number of sessions. It is not the security lock of <see cref="OnLockSessionRequested"/>.
    /// </summary>
    public static Func<int, Task<int>>? OnParentLockRequested { get; set; }

    /// <summary>After a failed call of the command list, the bot waits this long before the next try.</summary>
    private static readonly TimeSpan CommandsRetryDelay = TimeSpan.FromMinutes(10);

    private readonly MenuStamps _menuStamps = new();
    private string? _commandsKey;
    private DateTime _commandsRetryUtc = DateTime.MinValue;

    private static TelegramMarkup Md => TelegramMarkup.Markdown;

    // ── The command list (design D2) ──

    /// <summary>
    /// Sets the command list and the menu button for the scope of the configured chat, one time for each pair of token
    /// and chat in this process. The caller runs it only in Local Mode. A failure never stops the poll.
    /// </summary>
    private async Task EnsureCommandsAsync(string token, string chatId)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..16] + "|" + chatId;
        if (key == _commandsKey || DateTime.UtcNow < _commandsRetryUtc)
            return;
        object chat = long.TryParse(chatId, out var numeric) ? numeric : chatId;
        try
        {
            var commands = BotCommandList.Local.Select(c => new { command = c.Command, description = c.Description }).ToArray();
            if (await PostBotApiAsync(token, "setMyCommands", new { commands, scope = new { type = "chat", chat_id = chat } }))
            {
                _commandsKey = key;
                // The menu button is extra: Telegram takes it only for a private chat (a positive number). A refusal
                // does not repeat the list.
                if (numeric > 0 && !await PostBotApiAsync(token, "setChatMenuButton", new { chat_id = numeric, menu_button = new { type = "commands" } }))
                    _logger.Warning("Telegram did not accept the menu button");
                return;
            }
            _logger.Warning("Telegram did not accept the command list; next try in {Minutes} min", (int)CommandsRetryDelay.TotalMinutes);
        }
        catch (Exception ex)
        {
            // The message of an HTTP error can name the URL with the token: only the type goes into the log.
            _logger.Warning("The command list was not set ({Error})", ex.GetType().Name);
        }
        _commandsRetryUtc = DateTime.UtcNow + CommandsRetryDelay;
    }

    private static async Task<bool> PostBotApiAsync(string token, string method, object payload)
    {
        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await HttpClient.PostAsync($"https://api.telegram.org/bot{token}/{method}", content);
        return response.IsSuccessStatusCode;
    }

    // ── Commands ──

    /// <summary>The command of a text without "@bot" and in lower case, or "" for a text without a leading "/".</summary>
    internal static string CommandOf(string text)
    {
        if (!text.StartsWith('/')) return "";
        var end = text.IndexOfAny([' ', '\n']);
        var head = end < 0 ? text : text[..end];
        var at = head.IndexOf('@');
        return (at >= 0 ? head[..at] : head).ToLowerInvariant();
    }

    /// <summary>
    /// <c>/menu</c>, <c>/start</c>, <c>/zeit</c>, <c>/schlafenszeit</c>, <c>/pausen</c>, <c>/sperren</c> (design D5 for the
    /// PC bot). Returns false for each other text. The chat check ran before.
    /// </summary>
    private async Task<bool> TryMenuCommandAsync(string botToken, string chatId, string text)
    {
        var function = CommandOf(text) switch
        {
            "/menu" or "/start" => MenuCodes.Home,
            "/zeit" => MenuCodes.Time,
            "/schlafenszeit" => MenuCodes.Bedtime,
            "/pausen" => MenuCodes.Breaks,
            "/sperren" => MenuCodes.Lock,
            _ => null,
        };
        if (function is null)
            return false;
        await OpenMenuAsync(botToken, chatId, null, _menuStamps.Next(DateTimeOffset.UtcNow), function, null);
        return true;
    }

    // ── Taps ──

    /// <summary>A tap with the data <c>mn:…</c>. The chat check ran before (spec "Only the Parent Chat uses the menu").</summary>
    private async Task HandleMenuCallbackAsync(string botToken, string chatId, string callbackId, long messageId, string data)
    {
        var now = DateTimeOffset.UtcNow;
        if (!MenuCallback.TryParse(data, out var stamp, out var code, out var userId) || !_menuStamps.IsCurrent(messageId, stamp, now))
        {
            // Spec "Old menus expire": no action, a short note and a fresh main menu in the same message.
            await AnswerCallbackQueryAsync(botToken, callbackId, MenuTexts.Stale);
            var fresh = _menuStamps.Next(now);
            _menuStamps.Set(messageId, fresh, now);
            await OpenMenuAsync(botToken, chatId, messageId, fresh, MenuCodes.Home, null);
            return;
        }
        // The new stamp is stored before the action, so a second delivery of the same tap is stale (design D8).
        var next = _menuStamps.Next(now);
        _menuStamps.Set(messageId, next, now);

        if (MenuCodes.IsAction(code))
        {
            if (userId is not { } id || UserRepository.GetById(id) is not { IsRestricted: true } user)
            {
                await AnswerCallbackQueryAsync(botToken, callbackId, "Diesen Benutzer gibt es nicht mehr.");
                await OpenMenuAsync(botToken, chatId, messageId, next, MenuCodes.Home, null);
                return;
            }
            await MenuActionAsync(botToken, chatId, callbackId, messageId, next, code, user);
            return;
        }
        await AnswerCallbackQueryAsync(botToken, callbackId, "");
        await OpenMenuAsync(botToken, chatId, messageId, next, code, userId);
    }

    // ── Screens ──

    /// <summary>
    /// Shows a function: the main menu, the status, the end of a Break, or the choice of the child and then the screen of
    /// the function. A null <paramref name="messageId"/> sends a new message, else the bot edits it.
    /// </summary>
    private async Task OpenMenuAsync(string botToken, string chatId, long? messageId, long stamp, string function, int? userId)
    {
        switch (function)
        {
            case MenuCodes.Home:
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.Home(Md), Rows(MenuScreens.Home(await BreakRunsAsync()), stamp, null));
                return;
            case MenuCodes.Status:
            {
                var text = OnStatusRequested is { } status ? await status() : MenuTexts.NoChildren;
                await RenderMenuAsync(botToken, chatId, messageId, stamp, text, Rows(MenuScreens.BackOnly(), stamp, null));
                return;
            }
            case MenuCodes.EndBreak:
            {
                var (text, buttons) = await BreakListAsync();
                await RenderMenuAsync(botToken, chatId, messageId, stamp, text, [.. buttons, .. Rows(MenuScreens.BackOnly(), stamp, null)]);
                return;
            }
        }
        if (!MenuCodes.NeedsChild(function))
            return;

        User? user = null;
        if (userId is { } id)
            user = UserRepository.GetById(id) is { IsRestricted: true } u ? u : null;
        if (user is null)
        {
            var users = UserRepository.GetAll().Where(u => u.IsRestricted).OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase).ToList();
            if (users.Count == 0)
            {
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.NoChildren, Rows(MenuScreens.BackOnly(), stamp, null));
                return;
            }
            if (users.Count > 1)
            {
                object[][] choice =
                [
                    .. users.Take(MenuCodes.MaxChoices).Select(u => new object[]
                        { Button(ParentTelegramTexts.Limit(u.Username, 64), MenuCallback.Format(stamp, function, u.Id)) }),
                    .. Rows(MenuScreens.BackOnly(), stamp, null),
                ];
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.PickChild, choice);
                return;
            }
            user = users[0];
        }

        var name = user.Username;
        switch (function)
        {
            case MenuCodes.Time:
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.TimeScreen(Md, name), Rows(MenuScreens.Time(), stamp, user.Id));
                break;
            case MenuCodes.Bedtime:
            {
                var item = TodayCommands.Item(user);
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.BedtimeScreen(Md, name, item.End, item.Extended),
                    Rows(item.End is null ? MenuScreens.BackOnly() : MenuScreens.Bedtime(), stamp, user.Id));
                break;
            }
            case MenuCodes.Breaks:
            {
                var item = TodayCommands.Item(user);
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.BreaksScreen(Md, name, item.BreaksOff, true),
                    Rows(MenuScreens.Breaks(item.BreaksOff, true), stamp, user.Id));
                break;
            }
            case MenuCodes.Lock:
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.LockQuestion(Md, name), Rows(MenuScreens.LockConfirm(), stamp, user.Id));
                break;
        }
    }

    // ── Actions (design D7) ──

    private async Task MenuActionAsync(string botToken, string chatId, string callbackId, long messageId, long stamp, string code, User user)
    {
        var name = user.Username;
        string screen;
        string result;
        switch (code)
        {
            case MenuCodes.NoEnd:
                await AnswerCallbackQueryAsync(botToken, callbackId, "");
                await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.NoEndQuestion(Md, name), Rows(MenuScreens.NoEndConfirm(), stamp, user.Id));
                return;
            case MenuCodes.Grant15 or MenuCodes.Grant30 or MenuCodes.Grant60:
            {
                var minutes = MenuCodes.GrantMinutes(code)!.Value;
                var (granted, movedEnd) = OnGrantBonusMinutesRequested is { } grant ? await grant(user.Username, minutes) : (false, null);
                screen = MenuTexts.TimeScreen(Md, name);
                // bonus-moves-today-end, design D6: the result names today's end if the grant moved it.
                result = granted ? MenuTexts.Granted(minutes, movedEnd) : "⚠️ Es wurde keine Zeit gegeben.";
                _logger.Information("Telegram menu: +{Minutes} min for user {UserId}: {Granted}", minutes, user.Id, granted);
                break;
            }
            case MenuCodes.Bedtime30 or MenuCodes.Bedtime60 or MenuCodes.NoEndConfirm:
            {
                int? add = code switch { MenuCodes.Bedtime30 => 30, MenuCodes.Bedtime60 => 60, _ => null };
                var (item, refusal) = TodayCommands.Bedtime(user, add);
                var current = item ?? TodayCommands.Item(user);
                screen = MenuTexts.BedtimeScreen(Md, name, current.End, current.Extended);
                result = item?.End is { } end ? "✅ " + Domain.Schedule.TodayTelegramTexts.EndText(end) : TodayCommands.Text(refusal);
                _logger.Information("Telegram menu: bedtime {Code} for user {UserId}: {End}", code, user.Id, item?.End?.ToString("HH:mm"));
                break;
            }
            case MenuCodes.BreaksOff or MenuCodes.BreaksOn:
            {
                var item = TodayCommands.SetBreaksOff(user, code == MenuCodes.BreaksOff);
                screen = MenuTexts.BreaksScreen(Md, name, item.BreaksOff, true);
                result = "✅ " + (item.BreaksOff ? Domain.Schedule.TodayTelegramTexts.BreaksOffDone : Domain.Schedule.TodayTelegramTexts.BreaksOnDone);
                _logger.Information("Telegram menu: Breaks Off Today of user {UserId} is {Off}", user.Id, item.BreaksOff);
                break;
            }
            case MenuCodes.LockConfirm:
            {
                var sessions = OnParentLockRequested is { } lockUser ? await lockUser(user.Id) : 0;
                screen = MenuTexts.LockButton + ": " + Md.Escape(ParentTelegramTexts.Limit(name, 64));
                result = sessions > 0 ? MenuTexts.LockStarted(Md, name) : MenuTexts.NotSignedIn(Md, name);
                _logger.Information("Telegram menu: lock of the parent for user {UserId}, {Sessions} sessions", user.Id, sessions);
                break;
            }
            default:
                await AnswerCallbackQueryAsync(botToken, callbackId, "Ungültiger Befehl.");
                return;
        }
        // The callback answer is plain text: without the Markdown escapes of the name.
        await AnswerCallbackQueryAsync(botToken, callbackId, ParentTelegramTexts.Limit(UnescapeMarkdown(result).Split('\n')[0], 190));
        await RenderMenuAsync(botToken, chatId, messageId, stamp, MenuTexts.WithResult(screen, result), Rows(MenuScreens.BackOnly(), stamp, null));
    }

    // ── Helpers ──

    /// <summary>True while a Break or a Category Break runs (the button "⏹ Pause beenden").</summary>
    private static async Task<bool> BreakRunsAsync()
    {
        var now = DateTime.UtcNow;
        var breaks = OnBreakStatusRequested is { } read ? await read() : [];
        if (breaks.Any(b => b.BreakStartedUtc is not null && b.BreakEndsUtc is { } end && now < end))
            return true;
        var categoryBreaks = OnCategoryBreakStatusRequested is { } readCategories ? await readCategories() : [];
        return categoryBreaks.Any(b => now < b.EndsUtc);
    }

    /// <summary>The list of the running Breaks with the end buttons of <c>/break</c> (their handlers do not change).</summary>
    private static async Task<(string Text, List<object[]> Buttons)> BreakListAsync()
    {
        var now = DateTime.UtcNow;
        var lines = new List<string>();
        var buttons = new List<object[]>();
        foreach (var s in (OnBreakStatusRequested is { } read ? await read() : []).Where(s => s.BreakStartedUtc is not null && s.BreakEndsUtc is { } end && now < end))
        {
            lines.Add(BreakTelegramTexts.Line(s, Md.Escape(s.Username), now, ControlTime.Zone));
            buttons.Add([Button(BreakTelegramTexts.EndButton(s.Username), BreakCallback.Format(s.UserId, s.BreakStartedUtc!.Value))]);
        }
        foreach (var b in (OnCategoryBreakStatusRequested is { } readCategories ? await readCategories() : []).Where(b => now < b.EndsUtc))
        {
            lines.Add(CategoryBreakTelegramTexts.Line(Md.Escape(b.Username), b.Category, b.EndsUtc, ControlTime.Zone));
            buttons.Add([Button(CategoryBreakTelegramTexts.EndButton(b.Username, b.Category), CategoryBreakCallback.Format(b.UserId, b.Category, b.StartUtc))]);
        }
        return lines.Count == 0 ? (MenuTexts.NoBreaks, buttons) : (BreakTelegramTexts.Header() + "\n" + string.Join("\n", lines), buttons);
    }

    private static object Button(string text, string data) => new { text, callback_data = data };

    /// <summary>
    /// The rows of a screen with the stamp. An action carries the user id; "Zurück" carries none (design D6).
    /// </summary>
    private static List<object[]> Rows(IReadOnlyList<IReadOnlyList<MenuButton>> rows, long stamp, int? userId) =>
        rows.Select(row => row.Select(b => Button(b.Label, MenuCallback.Format(stamp, b.Code, b.Code == MenuCodes.Home ? null : userId))).ToArray())
            .ToList();

    private async Task RenderMenuAsync(string botToken, string chatId, long? messageId, long stamp, string text, IEnumerable<object[]> rows)
    {
        var keyboard = new { inline_keyboard = rows.ToArray() };
        if (messageId is { } id)
            await EditMessageTextAndKeyboardAsync(botToken, chatId, id, text, keyboard);
        else
            await SendTextMessageWithKeyboardAsync(chatId, text, keyboard);
    }
}
