using System.Globalization;
using System.Text.Json.Nodes;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// Sends what waits for the Parent Chat (server-telegram, design D6, D7, D9): the Parent Alerts in the order of their
/// event time, the Grace Request cards, and the results of the Server Commands of the buttons. Without a token, without
/// a Parent Chat or while Telegram is down, everything waits; nothing changes a limit (spec "Telegram never changes a
/// limit by itself").
/// </summary>
public sealed class TelegramSender(ServerDatabase database, TelegramBot bot, TimeProvider time, ILogger<TelegramSender> logger)
{
    public const int Batch = 20;

    /// <summary>The wait after the expiry of a command for a late result, before its card says that nothing happened.</summary>
    public static readonly TimeSpan ResultGrace = TimeSpan.FromSeconds(60);

    public const string SelfButton = "✅ Das bin ich";
    public const string LockButton = ParentTelegramTexts.AdminSignInLockButton;

    /// <summary>One round. The test calls it directly.</summary>
    public async Task SendPendingAsync(CancellationToken ct)
    {
        var state = database.Read(TelegramStore.Bot);
        if (!state.IsReady || state.LastError == TelegramErrors.Unauthorized)
            return;
        if (state.RetryAfterUtc is { } retry && retry > time.GetUtcNow() && state.LastError != TelegramErrors.Conflict)
            return;
        var token = state.Token!;
        var chatId = state.ChatId!.Value;

        if (await SendAlertsAsync(token, chatId, ct) && await SendCardsAsync(token, chatId, ct))
            await FollowCommandsAsync(token, ct);
        ExpireTickets();
    }

    /// <summary>False if Telegram did not answer: the round stops and the rest waits.</summary>
    private async Task<bool> SendAlertsAsync(string token, long chatId, CancellationToken ct)
    {
        foreach (var alert in database.Read(db => ParentAlerts.Unsent(db, Batch)))
        {
            var now = time.GetUtcNow();
            var prepared = database.Write(db => Prepare(db, alert, now));
            if (prepared is null)
            {
                database.Write(db => ParentAlerts.MarkSent(db, alert.DeviceId, alert.AlertId, now));
                continue;
            }
            var (text, keyboard, ticketId) = prepared.Value;
            var result = await bot.SendAsync(token, chatId, text, keyboard, ct);
            if (!Settle(result, () =>
                {
                    database.Write(db =>
                    {
                        ParentAlerts.MarkSent(db, alert.DeviceId, alert.AlertId, time.GetUtcNow());
                        if (ticketId is { } id && result.Result?["message_id"]?.GetValue<long>() is { } messageId)
                            TelegramStore.SetTicketMessage(db, id, chatId, messageId, text(TelegramMarkup.Html));
                    });
                },
                () => database.Write(db => ParentAlerts.CountAttempt(db, alert.DeviceId, alert.AlertId))))
                return false;
        }
        return true;
    }

    /// <summary>The text, the keyboard and the ticket of an alert; null for an alert of a device that is gone.</summary>
    private static (Func<TelegramMarkup, string> Text, JsonNode? Keyboard, long? TicketId)? Prepare(DbSession db, AlertRow alert, DateTimeOffset now)
    {
        if (DeviceRepository.Get(db, alert.DeviceId) is not { } device)
            return null;
        var zone = DeviceClock.ZoneOf(device.ControlTimeZone).Zone;
        if (alert.Kind == ParentAlerts.KindCapNotice)
            return (m => ParentTelegramTexts.DeviceHeader(device.Name, m) + "\n" + ServerTelegramTexts.CapNotice(m.Escape(ParentTelegramTexts.Limit(device.Name, 64))),
                null, null);

        var record = new ParentAlert(alert.AlertId, alert.Kind, alert.EventTime, alert.Payload);
        Func<TelegramMarkup, string> text = m => ParentAlertTexts.Render(record, device.Name, zone, now, m);
        var p = alert.Payload;
        switch (alert.Kind)
        {
            case ParentAlertKinds.AdminSignIn when p.SessionId is >= 1 && p.Sid is not null && !device.IsRemoved:
            {
                var ticketId = TelegramStore.InsertTicket(db, TelegramStore.TicketAdminVerify, device.DeviceId, p.Sid,
                    p.SessionId.Value.ToString(CultureInfo.InvariantCulture), [DeviceActions.SelfOption, DeviceActions.LockOption], now);
                return (text, Keyboard.Rows(ticketId, [[(SelfButton, DeviceActions.SelfOption)], [(LockButton, DeviceActions.LockOption)]]), ticketId);
            }
            case ParentAlertKinds.BreakStarted when p.Sid is not null && p.BreakStartedUtc is { } started && p.BreakEndsUtc > now && !device.IsRemoved:
            {
                var ticketId = TelegramStore.InsertTicket(db, TelegramStore.TicketBreak, device.DeviceId, p.Sid, DbSession.Time(started),
                    [DeviceActions.EndOption], now);
                return (text, Keyboard.Rows(ticketId, [[(BreakTelegramTexts.EndButton(ParentTelegramTexts.Limit(p.Username, 64)), DeviceActions.EndOption)]]),
                    ticketId);
            }
            case ParentAlertKinds.CategoryBreakStarted when p.Sid is not null && p.BreakStartedUtc is { } cbStart && p.BreakEndsUtc is { } cbEnd
                                                             && cbEnd > now && !device.IsRemoved
                                                             && Domain.Categories.AppCategories.TryParse(p.Category, out var category):
            {
                var ticketId = TelegramStore.InsertTicket(db, TelegramStore.TicketCategoryBreak, device.DeviceId, p.Sid,
                    DeviceActions.CategoryBreakRef(category, cbStart, cbEnd), [DeviceActions.EndOption], now);
                return (text, Keyboard.Rows(ticketId, [[(CategoryBreakTelegramTexts.NoticeButton(), DeviceActions.EndOption)]]), ticketId);
            }
            default:
                return (text, null, null);
        }
    }

    private async Task<bool> SendCardsAsync(string token, long chatId, CancellationToken ct)
    {
        foreach (var request in database.Read(db => GraceRequests.WithoutCard(db, Batch)))
        {
            var now = time.GetUtcNow();
            var prepared = database.Write(db =>
            {
                if (DeviceRepository.Get(db, request.DeviceId) is not { IsRemoved: false } device)
                    return ((DeviceRow, long, GraceAnswers.CardEnds?)?)null;
                // bonus-moves-today-end (design D3): the ends on the buttons are a preview, computed when the card is made.
                var ends = GraceAnswers.Ends(db, device, request, now);
                return (device, TelegramStore.InsertTicket(db, TelegramStore.TicketGrace, device.DeviceId, request.Sid,
                    request.Id.ToString(CultureInfo.InvariantCulture), GraceAnswers.Options(request, ends), now), ends);
            });
            if (prepared is not var (device, ticketId, ends))
            {
                database.Write(db => GraceRequests.MarkCardSent(db, request.Id, now));
                continue;
            }
            var result = await bot.SendAsync(token, chatId, m => GraceAnswers.Card(m, device, request, ends?.TodayEnd),
                GraceAnswers.CardKeyboard(ticketId, request, ends), ct);
            if (!Settle(result, () => database.Write(db =>
                {
                    GraceRequests.MarkCardSent(db, request.Id, time.GetUtcNow());
                    if (result.Result?["message_id"]?.GetValue<long>() is { } messageId)
                        TelegramStore.SetTicketMessage(db, ticketId, chatId, messageId);
                }),
                () => database.Write(db =>
                {
                    GraceRequests.CountCardAttempt(db, request.Id);
                    TelegramStore.SetTicketState(db, ticketId, TelegramStore.StateExpired);
                })))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Applies the result of a send: done on success; on a second refusal of Telegram (400 also as plain text) the item
    /// counts as done, so it does not block the queue. Returns false if Telegram did not answer.
    /// </summary>
    private bool Settle(TelegramResult result, Action done, Action failed)
    {
        switch (result.Failure)
        {
            case TelegramFailure.None:
                done();
                database.Write(db => TelegramStore.ClearError(db, TelegramErrors.ChatUnreachable));
                return true;
            case TelegramFailure.BadRequest:
                logger.LogWarning("Telegram refused a message also as plain text: {Description}", result.Description);
                done();
                return true;
            case TelegramFailure.Unauthorized:
                database.Write(db => TelegramStore.RecordError(db, TelegramErrors.Unauthorized, time.GetUtcNow(), null));
                failed();
                return false;
            case TelegramFailure.ChatUnreachable:
                // The token is valid: the poller keeps running, so the parent can unblock the bot or bind a chat again.
                database.Write(db => TelegramStore.RecordError(db, TelegramErrors.ChatUnreachable, time.GetUtcNow(), null));
                failed();
                return false;
            default:
                failed();
                return false;
        }
    }

    /// <summary>The cards of the buttons that sent a Server Command show its result, or that it expired (design D9).</summary>
    private async Task FollowCommandsAsync(string token, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var edits = database.Write(db =>
        {
            CommandService.ExpireDue(db, now);
            var actions = new List<TelegramAction>();
            foreach (var ticket in TelegramStore.AwaitingCommand(db))
            {
                var command = ticket.CommandId is null ? null : CommandService.Get(db, ticket.CommandId);
                if (command is null)
                {
                    TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, "missing");
                    continue;
                }
                if (command.State is CommandService.StateWaiting or CommandService.StateDelivered)
                    continue;
                // A command that expired without a result can still have run just before its expiry; its result can come
                // late. The card waits a little before it says that nothing happened.
                if (command.State == CommandService.StateExpired && command.Result is null && now < command.NotAfterUtc + ResultGrace)
                    continue;
                var line = ResultLine(db, ticket, command, now);
                TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, command.Result ?? command.State);
                // telegram-menu (design D4): the result of a lock from the menu gets "Zurück".
                var keyboard = ticket.Kind == TelegramStore.TicketMenu ? MenuAnswers.BackKeyboard(db, ticket, now) : Keyboard.None();
                if (ticket.ChatId is { } chat && ticket.ChatMessageId is { } message)
                    actions.Add(new EditAction(chat, message, DeviceActions.AppendToCard(ticket, line), keyboard));
            }
            return actions;
        });
        if (edits.Count > 0)
            await bot.ExecuteAsync(token, edits, ct);
    }

    private static string ResultLine(DbSession db, TicketRow ticket, CommandRow command, DateTimeOffset now)
    {
        if (command.State == CommandService.StateExpired)
            return ServerTelegramTexts.NotReachable;
        var device = ticket.DeviceId is null ? null : DeviceRepository.Get(db, ticket.DeviceId);
        var local = device is null ? now.UtcDateTime : TimeZoneInfo.ConvertTime(now, DeviceClock.ZoneOf(device.ControlTimeZone).Zone).DateTime;
        if (ticket.Kind == TelegramStore.TicketMenu)
            return MenuAnswers.LockResult(db, ticket, command.Result);
        if (ticket.Kind == TelegramStore.TicketAdminVerify)
        {
            return command.Result switch
            {
                ServerCommandResult.Done => ServerTelegramTexts.Locked(local),
                ServerCommandResult.NotSignedIn => ServerTelegramTexts.LockNotSignedIn,
                _ => ServerTelegramTexts.CommandFailed,
            };
        }
        if (ticket.Kind == TelegramStore.TicketCategoryBreak)
        {
            var name = ticket.DeviceId is not null && ticket.Sid is not null
                ? Policy.PolicyRepository.GetUserBySid(db, ticket.DeviceId, ticket.Sid)?.DisplayName ?? ""
                : "";
            var category = DeviceActions.ParseCategoryBreakRef(ticket.RefId)?.Category ?? Domain.Categories.AppCategory.Unknown;
            return command.Result switch
            {
                ServerCommandResult.Done => CategoryBreakTelegramTexts.Ended(TelegramMarkup.Html.Escape(ParentTelegramTexts.Limit(name, 64)), category),
                ServerCommandResult.NoBreak => BreakTelegramTexts.AlreadyEnded(),
                _ => ServerTelegramTexts.CommandFailed,
            };
        }
        var started = ticket.RefId is null ? (DateTimeOffset?)null : DbSession.ParseTime(ticket.RefId);
        var notice = started is { } s && ticket.DeviceId is not null && ticket.Sid is not null ? TelegramViews.Notice(db, ticket.DeviceId, ticket.Sid, s) : null;
        switch (command.Result)
        {
            case ServerCommandResult.Done:
                if (notice is not null)
                    db.Execute("UPDATE break_notices SET ends_utc = $now WHERE device_id = $device AND sid = $sid AND started_utc = $start",
                        ("$now", DbSession.Time(now)), ("$device", notice.DeviceId), ("$sid", notice.Sid), ("$start", DbSession.Time(notice.StartedUtc)));
                return BreakTelegramTexts.Ended(TelegramMarkup.Html.Escape(ParentTelegramTexts.Limit(notice?.Username ?? "", 64)));
            case ServerCommandResult.NoBreak:
                return BreakTelegramTexts.AlreadyEnded();
            default:
                return ServerTelegramTexts.CommandFailed;
        }
    }

    private void ExpireTickets()
    {
        var now = time.GetUtcNow();
        database.Write(db => db.Execute(
            "UPDATE telegram_tickets SET state = 'expired' WHERE state IN ('open', 'awaiting_reason') AND expires_at_utc <= $now",
            ("$now", DbSession.Time(now))));
    }
}

/// <summary>Turns the background loops of the bot off; a test runs one round at a time instead.</summary>
public sealed class TelegramLoopSettings
{
    public bool Enabled { get; init; } = true;
}

/// <summary>The long poll of the bot (design D4).</summary>
public sealed class TelegramPollerService(TelegramBot bot, TelegramLoopSettings settings, TimeProvider time, ILogger<TelegramPollerService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled)
            return;
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                wait = (await bot.PollOnceAsync(TelegramApi.PollTimeoutSeconds, stoppingToken)).Wait;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError("Telegram: the poll failed: {Error}", TelegramRedaction.Redact(ex.Message));
                wait = TelegramBot.NetworkDelay;
            }
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }
}

/// <summary>Sends the waiting alerts, cards and results every few seconds.</summary>
public sealed class TelegramSenderService(TelegramSender sender, TelegramLoopSettings settings, TimeProvider time, ILogger<TelegramSenderService> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled)
            return;
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await sender.SendPendingAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError("Telegram: the send round failed: {Error}", TelegramRedaction.Redact(ex.Message));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
