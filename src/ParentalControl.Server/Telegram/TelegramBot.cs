using System.Globalization;
using System.Text.Json.Nodes;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Security;

namespace ParentalControl.Server.Telegram;

/// <summary>What <see cref="TelegramBot.PollOnceAsync"/> did, and how long the loop waits before the next poll.</summary>
public sealed record PollOutcome(string State, TimeSpan Wait)
{
    public static PollOutcome NoToken { get; } = new("noToken", TimeSpan.FromSeconds(5));
}

/// <summary>
/// The bot of the Policy Server (server-telegram, design D3, D4, D5, D9). It polls the Bot API with long polling and
/// handles each update in one transaction that also saves the offset, so a restart handles no update two times. It
/// acts only for the bound Parent Chat; another chat can only bind itself with a valid Chat Binding Code. The Telegram
/// calls run after the commit.
/// </summary>
public sealed class TelegramBot(
    ServerDatabase database,
    TelegramApi api,
    ServerSigningKey key,
    DeviceSignals signals,
    TimeProvider time,
    ILogger<TelegramBot> logger)
{
    /// <summary>At most this many wrong Chat Binding Codes in one hour, from all chats (design D3).</summary>
    public const int MaxWrongCodesPerHour = 20;

    public static readonly TimeSpan ConflictDelay = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan MaxConflictDelay = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan NetworkDelay = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaxNetworkDelay = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ReasonWindow = TimeSpan.FromMinutes(3);

    private int _conflicts;
    private int _networkErrors;

    // ── Polling (design D4) ──

    /// <summary>One <c>getUpdates</c> and the handling of each update in it. The test calls it directly.</summary>
    public async Task<PollOutcome> PollOnceAsync(int timeoutSeconds, CancellationToken ct)
    {
        var bot = database.Read(TelegramStore.Bot);
        var now = time.GetUtcNow();
        if (!bot.HasToken || bot.LastError == TelegramErrors.Unauthorized)
            return PollOutcome.NoToken;
        if (bot.RetryAfterUtc is { } retry && retry > now)
            return new PollOutcome("waiting", retry - now);

        var result = await api.GetUpdatesAsync(bot.Token!, bot.UpdateOffset + 1, timeoutSeconds, ct);
        now = time.GetUtcNow();
        switch (result.Failure)
        {
            case TelegramFailure.None:
                _conflicts = 0;
                _networkErrors = 0;
                break;
            case TelegramFailure.Conflict:
                // Another poller or a webhook uses the token. The server never takes the token over (no deleteWebhook).
                var conflictWait = Backoff(ConflictDelay, MaxConflictDelay, _conflicts++);
                database.Write(db => TelegramStore.RecordError(db, TelegramErrors.Conflict, now, now + conflictWait));
                logger.LogWarning("Telegram: another program polls this bot (409); next try in {Seconds} s", (int)conflictWait.TotalSeconds);
                return new PollOutcome(TelegramErrors.Conflict, conflictWait);
            case TelegramFailure.Unauthorized:
                database.Write(db => TelegramStore.RecordError(db, TelegramErrors.Unauthorized, now, null));
                logger.LogWarning("Telegram: the bot token is not valid; the poller waits for a new token");
                return PollOutcome.NoToken;
            default:
                var wait = Backoff(NetworkDelay, MaxNetworkDelay, _networkErrors++);
                if (result.RetryAfterSeconds is > 0 and var seconds)
                    wait = TimeSpan.FromSeconds(Math.Max(seconds, wait.TotalSeconds));
                var code = result.Failure == TelegramFailure.Network ? TelegramErrors.Network : TelegramErrors.Busy;
                database.Write(db => TelegramStore.RecordError(db, code, now, now + wait));
                return new PollOutcome(code, wait);
        }

        database.Write(db => TelegramStore.RecordOk(db, now));
        if (result.Result is not JsonArray updates)
        {
            await EnsureCommandsAsync(database.Read(TelegramStore.Bot), ct);
            return new PollOutcome("ok", TimeSpan.Zero);
        }
        foreach (var update in updates)
        {
            if (update?["update_id"]?.GetValue<long>() is not { } updateId)
                continue;
            await HandleUpdateAsync(bot.Token!, updateId, update, ct);
        }
        await EnsureCommandsAsync(database.Read(TelegramStore.Bot), ct);
        return new PollOutcome("ok", TimeSpan.Zero);
    }

    // ── The command list (telegram-menu, design D2) ──

    /// <summary>After a failed call of the command list, the bot waits this long before the next try.</summary>
    public static readonly TimeSpan CommandsRetryDelay = TimeSpan.FromMinutes(10);

    private (long BotId, long ChatId)? _commandsFor;
    private DateTimeOffset _commandsRetryUtc = DateTimeOffset.MinValue;

    /// <summary>
    /// Sets the command list and the menu button for the scope of the bound Parent Chat, one time for each pair of bot
    /// and chat in this process. A failure never stops the poll; the next try comes after <see cref="CommandsRetryDelay"/>.
    /// </summary>
    private async Task EnsureCommandsAsync(TelegramBotRow bot, CancellationToken ct)
    {
        if (!bot.HasToken || bot.BotId is not { } botId || bot.ChatId is not { } chatId)
            return;
        var now = time.GetUtcNow();
        if (_commandsFor == (botId, chatId) || now < _commandsRetryUtc)
            return;
        try
        {
            var set = await api.SetMyCommandsAsync(bot.Token!, Domain.ParentMenu.BotCommandList.Server, chatId, ct);
            if (set.Ok)
            {
                _commandsFor = (botId, chatId);
                // The menu button is extra: Telegram takes it only for a private chat (a positive id). A refusal does not
                // repeat the list.
                if (chatId > 0)
                {
                    var button = await api.SetChatMenuButtonAsync(bot.Token!, chatId, ct);
                    if (!button.Ok)
                        logger.LogWarning("Telegram: the menu button was not set ({Description})", button.Description);
                }
                return;
            }
            logger.LogWarning("Telegram: the command list was not set ({Description}); next try in {Minutes} min",
                set.Description, (int)CommandsRetryDelay.TotalMinutes);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Telegram: the command list was not set: {Error}", TelegramRedaction.Redact(ex.Message, bot.Token));
        }
        _commandsRetryUtc = now + CommandsRetryDelay;
    }

    private static TimeSpan Backoff(TimeSpan first, TimeSpan max, int streak) =>
        TimeSpan.FromTicks(Math.Min(max.Ticks, first.Ticks * (1L << Math.Min(streak, 16))));

    private async Task HandleUpdateAsync(string token, long updateId, JsonNode update, CancellationToken ct)
    {
        var context = new UpdateContext(time.GetUtcNow());
        database.Write(db =>
        {
            // A token that changed during the poll: the update belongs to the old bot; its offset is not of the new one.
            if (!string.Equals(TelegramStore.Bot(db).Token, token, StringComparison.Ordinal))
                return;
            // The offset commits even if the handler fails, so one bad update never repeats (design D4).
            TelegramStore.SetOffset(db, updateId);
            db.Execute("SAVEPOINT pcs_update");
            try
            {
                context.Db = db;
                context.Bot = TelegramStore.Bot(db);
                if (update["callback_query"] is { } callback)
                    HandleCallback(context, callback);
                else if (update["message"] is { } message)
                    HandleMessage(context, message);
                db.Execute("RELEASE pcs_update");
            }
            catch (Exception ex)
            {
                db.Execute("ROLLBACK TO pcs_update");
                db.Execute("RELEASE pcs_update");
                context.Actions.Clear();
                context.Wake.Clear();
                logger.LogError("Telegram: update {UpdateId} failed: {Error}", updateId, TelegramRedaction.Redact(ex.ToString(), token));
            }
        });
        signals.Wake(context.Wake);
        await ExecuteAsync(token, context.Actions, ct);
    }

    /// <summary>The state of one update: the transaction, the Telegram calls after the commit and the devices to wake.</summary>
    internal sealed class UpdateContext(DateTimeOffset now)
    {
        public DateTimeOffset Now { get; } = now;
        public DbSession Db { get; set; } = null!;
        public TelegramBotRow Bot { get; set; } = null!;
        public List<TelegramAction> Actions { get; } = [];
        public HashSet<string> Wake { get; } = new(StringComparer.Ordinal);
    }

    // ── Messages ──

    private void HandleMessage(UpdateContext c, JsonNode message)
    {
        if (message["chat"]?["id"]?.GetValue<long>() is not { } chatId)
            return;
        var chatType = message["chat"]?["type"]?.GetValue<string>();
        var text = (message["text"]?.GetValue<string>() ?? "").Trim();
        if (text.Length == 0)
            return;

        var (command, argument) = SplitCommand(text);
        if (command == "/start" && argument.Length > 0)
        {
            Bind(c, chatId, chatType, message["from"]?["first_name"]?.GetValue<string>(), argument);
            return;
        }
        // Each other message counts only from the Parent Chat (spec "Only the Parent Chat controls the bot").
        if (c.Bot.ChatId != chatId)
            return;

        switch (command)
        {
            case "/help":
                Reply(c, chatId, ServerTelegramTexts.Help);
                return;
            // telegram-menu (design D5): the Parent Menu and its direct commands.
            case "/start" or "/menu":
                MenuAnswers.SendHome(c, chatId);
                return;
            case "/zeit":
                MenuAnswers.SendFunction(c, chatId, Domain.ParentMenu.MenuCodes.Time);
                return;
            case "/schlafenszeit":
                MenuAnswers.SendFunction(c, chatId, Domain.ParentMenu.MenuCodes.Bedtime);
                return;
            case "/pausen":
                MenuAnswers.SendFunction(c, chatId, Domain.ParentMenu.MenuCodes.Breaks);
                return;
            case "/sperren":
                MenuAnswers.SendFunction(c, chatId, Domain.ParentMenu.MenuCodes.Lock);
                return;
            case "/capture" or "/ask":
                Reply(c, chatId, _ => ServerTelegramTexts.NotAvailable);
                return;
            case "/status":
                DeviceCommand(c, chatId, TelegramViews.CommandStatus);
                return;
            case "/break":
                DeviceCommand(c, chatId, TelegramViews.CommandBreak);
                return;
            case "/heute":
                DeviceCommand(c, chatId, TelegramViews.CommandToday);
                return;
        }
        if (command.Length > 0)
            return;

        // A text without a command: the custom decline reason, if a card waits for one (design D5).
        if (TelegramStore.AwaitingReason(c.Db, c.Now) is { } ticket)
            GraceAnswers.DeclineWithCustomReason(c, this, ticket, text);
    }

    /// <summary>Splits "/cmd@bot arg" into "/cmd" and "arg". A text without a leading slash gives an empty command.</summary>
    internal static (string Command, string Argument) SplitCommand(string text)
    {
        if (!text.StartsWith('/'))
            return ("", text);
        var space = text.IndexOfAny([' ', '\n']);
        var head = space < 0 ? text : text[..space];
        var at = head.IndexOf('@');
        if (at >= 0) head = head[..at];
        return (head.ToLowerInvariant(), space < 0 ? "" : text[(space + 1)..].Trim());
    }

    /// <summary>The binding of the Parent Chat with a Chat Binding Code (design D3).</summary>
    private void Bind(UpdateContext c, long chatId, string? chatType, string? firstName, string code)
    {
        var db = c.Db;
        if (TelegramStore.WrongCodesSince(db, c.Now - TimeSpan.FromHours(1)) >= MaxWrongCodesPerHour)
            return;
        if (chatType != "private")
        {
            // A group can contain the child; the code stays valid for the private chat.
            Reply(c, chatId, _ => ServerTelegramTexts.OnlyPrivateChat);
            return;
        }
        if (code.Length > 32 || !TelegramStore.IsValidCode(db, code, c.Now))
        {
            TelegramStore.RecordWrongCode(db, c.Now);
            Reply(c, chatId, _ => ServerTelegramTexts.CodeWrong);
            return;
        }

        TelegramStore.DeleteCode(db, code);
        var old = c.Bot.ChatId;
        var title = Domain.Messages.ParentTelegramTexts.Limit(firstName, 64);
        TelegramStore.BindChat(db, chatId, title, c.Now);
        AuditLog.Write(db, c.Now, "telegram", "telegram.chat_bound", null, "private chat");
        if (old is { } oldChat && oldChat != chatId)
        {
            Reply(c, oldChat, _ => ServerTelegramTexts.ChatUnbound);
            c.Actions.Add(new DeleteCommandsAction(oldChat));
        }
        Reply(c, chatId, _ => ServerTelegramTexts.ChatBound);
    }

    private static void DeviceCommand(UpdateContext c, long chatId, string command)
    {
        var devices = DeviceRepository.All(c.Db).Where(d => !d.IsRemoved).ToList();
        if (devices.Count == 0)
        {
            Reply(c, chatId, _ => ServerTelegramTexts.NoDevices);
            return;
        }
        if (devices.Count == 1)
        {
            TelegramViews.Run(c, chatId, command, devices);
            return;
        }
        // More than one device: the parent picks it first (spec "Device selection with more than one device").
        var options = devices.Select(d => d.DeviceId).ToList();
        if (command == TelegramViews.CommandStatus)
            options.Add(TelegramViews.AllDevices);
        var ticketId = TelegramStore.InsertTicket(c.Db, TelegramStore.TicketDevicePick, null, null, command, options, c.Now,
            c.Now + TimeSpan.FromHours(1));
        var rows = devices.Select((d, i) => new[] { (ParentTelegramTexts.Limit(d.Name, 64), i.ToString(CultureInfo.InvariantCulture)) })
            .ToList<IEnumerable<(string, string)>>();
        if (command == TelegramViews.CommandStatus)
            rows.Add([(ServerTelegramTexts.All, (options.Count - 1).ToString(CultureInfo.InvariantCulture))]);
        c.Actions.Add(new SendAction(chatId, _ => ServerTelegramTexts.PickDevice, Keyboard.Rows(ticketId, rows)));
    }

    internal static void Reply(UpdateContext c, long chatId, Func<TelegramMarkup, string> text) => c.Actions.Add(new SendAction(chatId, text));

    // ── Button taps (design D5) ──

    private void HandleCallback(UpdateContext c, JsonNode callback)
    {
        var callbackId = callback["id"]?.GetValue<string>() ?? "";
        var chatId = callback["message"]?["chat"]?["id"]?.GetValue<long>();
        var messageId = callback["message"]?["message_id"]?.GetValue<long>();
        if (chatId is null || chatId != c.Bot.ChatId || messageId is null)
        {
            c.Actions.Add(new AnswerAction(callbackId, ServerTelegramTexts.NotAllowed));
            return;
        }
        var data = callback["data"]?.GetValue<string>();
        // telegram-menu (design D3): a menu tap, also when its ticket is gone or expired.
        if (MenuKeyboard.TryParse(data, out var menuTicketId, out var menuCode))
        {
            MenuAnswers.Handle(c, this, menuTicketId, new Tap(callbackId, chatId.Value, messageId.Value, menuCode));
            return;
        }
        if (!Keyboard.TryParse(data, out var ticketId, out var option))
        {
            c.Actions.Add(new AnswerAction(callbackId, ServerTelegramTexts.UnknownButton));
            return;
        }
        var ticket = TelegramStore.Ticket(c.Db, ticketId);
        if (ticket is null || ticket.State == TelegramStore.StateExpired || ticket.ExpiresUtc <= c.Now)
        {
            c.Actions.Add(new AnswerAction(callbackId, ServerTelegramTexts.ButtonExpired));
            return;
        }
        var tap = new Tap(callbackId, chatId.Value, messageId.Value, option);
        switch (ticket.Kind)
        {
            case TelegramStore.TicketGrace:
                GraceAnswers.Handle(c, this, ticket, tap);
                break;
            case TelegramStore.TicketDevicePick:
                TelegramViews.Pick(c, ticket, tap);
                break;
            case TelegramStore.TicketBreak:
                DeviceActions.EndBreak(c, key, ticket, tap);
                break;
            case TelegramStore.TicketAdminVerify:
                DeviceActions.AdminVerify(c, key, ticket, tap);
                break;
            case TelegramStore.TicketCategoryBreak:
                DeviceActions.EndCategoryBreak(c, key, ticket, tap);
                break;
            case TelegramStore.TicketToday:
                TodayAnswers.Handle(c, this, ticket, tap);
                break;
            default:
                c.Actions.Add(new AnswerAction(callbackId, ServerTelegramTexts.UnknownButton));
                break;
        }
    }

    internal ServerSigningKey Key => key;

    // ── The Telegram calls after the commit ──

    /// <summary>
    /// Runs the calls in their order. A text that Telegram refuses (400) goes again once as plain text without a parse
    /// mode (design Risks). A send with a ticket writes the message id and the HTML of the card into the ticket.
    /// </summary>
    public async Task ExecuteAsync(string token, IEnumerable<TelegramAction> actions, CancellationToken ct)
    {
        foreach (var action in actions)
        {
            try
            {
                switch (action)
                {
                    case DeleteCommandsAction delete:
                        await api.DeleteMyCommandsAsync(token, delete.ChatId, ct);
                        break;
                    case AnswerAction answer:
                        await api.AnswerCallbackQueryAsync(token, answer.CallbackId, answer.Text, ct);
                        break;
                    case SendAction send:
                        var sent = await SendAsync(token, send.ChatId, send.Text, send.Keyboard, ct);
                        if (send.TicketId is { } ticketId && sent.Result?["message_id"]?.GetValue<long>() is { } messageId)
                        {
                            var html = send.Text(TelegramMarkup.Html);
                            database.Write(db => TelegramStore.SetTicketMessage(db, ticketId, send.ChatId, messageId, html));
                        }
                        break;
                    case EditAction edit:
                        var edited = await api.EditMessageTextAsync(token, edit.ChatId, edit.MessageId, edit.Text(TelegramMarkup.Html),
                            TelegramMarkup.Html.ParseMode, edit.Keyboard, ct);
                        // An edit with the same content is not an error (telegram-menu, design D10): no plain-text copy.
                        if (edited.Failure == TelegramFailure.BadRequest
                            && edited.Description?.Contains("message is not modified", StringComparison.OrdinalIgnoreCase) != true)
                            await api.EditMessageTextAsync(token, edit.ChatId, edit.MessageId, edit.Text(TelegramMarkup.Plain), null, edit.Keyboard, ct);
                        break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Telegram: a call failed: {Error}", TelegramRedaction.Redact(ex.Message, token));
            }
        }
    }

    /// <summary>Sends a text in HTML, and once more as plain text if Telegram refuses the HTML.</summary>
    public async Task<TelegramResult> SendAsync(string token, long chatId, Func<TelegramMarkup, string> text, JsonNode? keyboard, CancellationToken ct)
    {
        var result = await api.SendMessageAsync(token, chatId, text(TelegramMarkup.Html), TelegramMarkup.Html.ParseMode, keyboard, ct);
        if (result.Failure != TelegramFailure.BadRequest)
            return result;
        logger.LogWarning("Telegram refused an HTML text ({Description}); sent again as plain text", result.Description);
        return await api.SendMessageAsync(token, chatId, text(TelegramMarkup.Plain), null, keyboard, ct);
    }
}

/// <summary>One button tap: the callback, the card and the option of the button.</summary>
internal sealed record Tap(string CallbackId, long ChatId, long MessageId, string Option);
