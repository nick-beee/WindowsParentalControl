using System.Text.Json;
using System.Text.Json.Nodes;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.ParentMenu;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.Schedule;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// The Parent Menu of the server bot (change <c>telegram-menu</c>, design D3, D4, D5, D8). Each render of a screen makes
/// a new ticket of kind <c>menu</c> with the codes of its buttons; a tap marks its ticket done and edits the same message.
/// A tap on a ticket that is missing, not open, expired or of another message, or with a code that the ticket does not
/// allow, runs nothing and shows a fresh main menu. The actions use the code paths of the existing actions.
/// </summary>
internal static class MenuAnswers
{
    /// <summary>Where a screen goes: a new message, or an edit of the message of a tap.</summary>
    private readonly record struct Target(long ChatId, long? MessageId);

    /// <summary>The state of a menu ticket in ref_id: the function, and the ids behind the codes of a choice.</summary>
    private sealed record MenuState(string F, List<string>? C);

    private const string ActorTelegram = "telegram";

    // ── Entry points ──

    /// <summary><c>/menu</c> and <c>/start</c> of the bound chat.</summary>
    public static void SendHome(TelegramBot.UpdateContext c, long chatId) => Home(c, new Target(chatId, null));

    /// <summary><c>/zeit</c>, <c>/schlafenszeit</c>, <c>/pausen</c>, <c>/sperren</c>: the first step of the function.</summary>
    public static void SendFunction(TelegramBot.UpdateContext c, long chatId, string function) =>
        Open(c, new Target(chatId, null), function, null, null);

    /// <summary>A tap with the data <c>m:&lt;ticket&gt;:&lt;code&gt;</c>. The chat check ran before.</summary>
    public static void Handle(TelegramBot.UpdateContext c, TelegramBot bot, long ticketId, Tap tap)
    {
        var db = c.Db;
        var ticket = TelegramStore.Ticket(db, ticketId);
        if (ticket is null || ticket.Kind != TelegramStore.TicketMenu || ticket.State != TelegramStore.StateOpen || ticket.ExpiresUtc <= c.Now
            || ticket.ChatId is { } chat && chat != tap.ChatId
            || ticket.ChatMessageId is { } message && message != tap.MessageId
            || !ticket.Options.Contains(tap.Option))
        {
            // Spec "Old menus expire": no action, a short note and a fresh main menu in the same message.
            c.Actions.Add(new AnswerAction(tap.CallbackId, MenuTexts.Stale));
            Home(c, new Target(tap.ChatId, tap.MessageId));
            return;
        }
        // A second delivery of the same tap finds this ticket done (design D8).
        TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, tap.Option);
        var state = ParseState(ticket.RefId);
        var target = new Target(tap.ChatId, tap.MessageId);
        var code = tap.Option;

        if (code == MenuCodes.Home)
        {
            Answer(c, tap, "");
            Home(c, target);
        }
        else if (MenuCodes.IsFunction(code))
        {
            Answer(c, tap, "");
            Open(c, target, code, null, null);
        }
        else if (code == MenuCodes.AllDevices && state.F == MenuCodes.Status)
        {
            Answer(c, tap, "");
            StatusOf(c, target, LiveDevices(db));
        }
        else if (MenuCodes.ChoiceIndex(code, MenuCodes.DevicePrefix) is { } d && state.C is { } devices && d < devices.Count)
        {
            Answer(c, tap, "");
            Open(c, target, state.F, devices[d], null);
        }
        else if (MenuCodes.ChoiceIndex(code, MenuCodes.ChildPrefix) is { } k && state.C is { } children && k < children.Count && ticket.DeviceId is not null)
        {
            Answer(c, tap, "");
            Open(c, target, state.F, ticket.DeviceId, children[k]);
        }
        else if (MenuCodes.IsAction(code) && ticket.DeviceId is not null && ticket.Sid is not null)
        {
            Act(c, bot, tap, target, ticket.DeviceId, ticket.Sid, code);
        }
        else
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, MenuTexts.Stale));
            Home(c, target);
        }
    }

    private static void Answer(TelegramBot.UpdateContext c, Tap tap, string text) => c.Actions.Add(new AnswerAction(tap.CallbackId, text));

    // ── Screens ──

    private static void Home(TelegramBot.UpdateContext c, Target target)
    {
        var breakRunning = LiveDevices(c.Db).Any(d => TelegramViews.Running(c.Db, d.DeviceId, c.Now).Count > 0);
        Render(c, target, MenuCodes.Home, null, null, null, MenuTexts.Home, MenuScreens.Home(breakRunning));
    }

    private static List<DeviceRow> LiveDevices(DbSession db) =>
        DeviceRepository.All(db).Where(d => !d.IsRemoved).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();

    private static List<PolicyUserRow> Children(DbSession db, string deviceId) =>
        PolicyRepository.Users(db, deviceId).Where(u => u.IsRestricted && !u.Removed)
            .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The next step of a function: the choice of the PC, then the choice of the child (only for a function that needs a
    /// child), then the screen of the function (spec "The menu asks for the PC and for the child").
    /// </summary>
    private static void Open(TelegramBot.UpdateContext c, Target target, string function, string? deviceId, string? sid)
    {
        var db = c.Db;
        if (function == MenuCodes.Home)
        {
            Home(c, target);
            return;
        }
        DeviceRow? device;
        if (deviceId is null)
        {
            var devices = LiveDevices(db);
            if (devices.Count == 0)
            {
                Render(c, target, function, null, null, null, _ => MenuTexts.NoDevices, MenuScreens.BackOnly());
                return;
            }
            if (devices.Count > 1)
            {
                var labels = devices.Take(MenuCodes.MaxChoices).Select(d => ParentTelegramTexts.Limit(d.Name, 64)).ToList();
                Render(c, target, function, null, null, devices.Take(MenuCodes.MaxChoices).Select(d => d.DeviceId).ToList(),
                    _ => MenuTexts.PickDevice, MenuScreens.Choice(labels, MenuCodes.DevicePrefix, withAll: function == MenuCodes.Status));
                return;
            }
            device = devices[0];
        }
        else
        {
            device = DeviceRepository.Get(db, deviceId);
            if (device is not { IsRemoved: false })
            {
                Render(c, target, function, null, null, null, _ => ServerTelegramTexts.DeviceGone, MenuScreens.BackOnly());
                return;
            }
        }

        if (function == MenuCodes.Status)
        {
            StatusOf(c, target, [device]);
            return;
        }
        if (function == MenuCodes.EndBreak)
        {
            var (lines, rows) = TelegramViews.BreakButtons(c, [device]);
            Func<TelegramMarkup, string> text = lines.Count == 0 ? _ => MenuTexts.NoBreaks : TelegramViews.BreakList(lines);
            Render(c, target, function, device.DeviceId, null, null, text, MenuScreens.BackOnly(), rows);
            return;
        }

        PolicyUserRow? user;
        if (sid is null)
        {
            var children = Children(db, device.DeviceId);
            if (children.Count == 0)
            {
                Render(c, target, function, device.DeviceId, null, null, _ => MenuTexts.NoChildren, MenuScreens.BackOnly());
                return;
            }
            if (children.Count > 1)
            {
                var shown = children.Take(MenuCodes.MaxChoices).ToList();
                Render(c, target, function, device.DeviceId, null, shown.Select(u => u.Sid).ToList(),
                    m => ParentTelegramTexts.DeviceHeader(device.Name, m) + "\n" + MenuTexts.PickChild,
                    MenuScreens.Choice(shown.Select(u => ParentTelegramTexts.Limit(u.DisplayName, 64)).ToList(), MenuCodes.ChildPrefix));
                return;
            }
            user = children[0];
        }
        else
        {
            user = PolicyRepository.GetUserBySid(db, device.DeviceId, sid);
            if (user is not { IsRestricted: true, Removed: false })
            {
                Render(c, target, function, device.DeviceId, null, null, _ => ServerTelegramTexts.UserGone, MenuScreens.BackOnly());
                return;
            }
        }

        FunctionScreen(c, target, function, device, user);
    }

    private static void FunctionScreen(TelegramBot.UpdateContext c, Target target, string function, DeviceRow device, PolicyUserRow user)
    {
        var name = user.DisplayName;
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(c.Now);
        switch (function)
        {
            case MenuCodes.Time:
                Render(c, target, function, device.DeviceId, user.Sid, null, Header(device, m => MenuTexts.TimeScreen(m, name)), MenuScreens.Time());
                break;
            case MenuCodes.Bedtime:
            {
                var item = ServerToday.Item(c.Db, device.DeviceId, user, today);
                Render(c, target, function, device.DeviceId, user.Sid, null,
                    Header(device, m => MenuTexts.BedtimeScreen(m, name, item.End, item.Extended)),
                    item.End is null ? MenuScreens.BackOnly() : MenuScreens.Bedtime());
                break;
            }
            case MenuCodes.Breaks:
            {
                var item = ServerToday.Item(c.Db, device.DeviceId, user, today);
                Render(c, target, function, device.DeviceId, user.Sid, null,
                    Header(device, m => MenuTexts.BreaksScreen(m, name, item.BreaksOff, item.BreaksFeature)),
                    MenuScreens.Breaks(item.BreaksOff, item.BreaksFeature));
                break;
            }
            case MenuCodes.Lock:
                Render(c, target, function, device.DeviceId, user.Sid, null, Header(device, m => MenuTexts.LockQuestion(m, name)), MenuScreens.LockConfirm());
                break;
        }
    }

    /// <summary>The text of a screen with the name of the PC in the first line (spec "Each message names its device").</summary>
    private static Func<TelegramMarkup, string> Header(DeviceRow device, Func<TelegramMarkup, string> text) =>
        m => ParentTelegramTexts.DeviceHeader(device.Name, m) + "\n" + text(m);

    private static void StatusOf(TelegramBot.UpdateContext c, Target target, IReadOnlyList<DeviceRow> devices)
    {
        var texts = devices.Select(d => TelegramViews.Status(c.Db, d, c.Now)).ToList();
        Render(c, target, MenuCodes.Status, null, null, null, m => string.Join("\n\n", texts.Select(t => t(m))), MenuScreens.BackOnly());
    }

    // ── Actions (design D4) ──

    private static void Act(TelegramBot.UpdateContext c, TelegramBot bot, Tap tap, Target target, string deviceId, string sid, string code)
    {
        var db = c.Db;
        if (DeviceRepository.Get(db, deviceId) is not { IsRemoved: false } device)
        {
            Answer(c, tap, ServerTelegramTexts.DeviceGone);
            Render(c, target, MenuCodes.Home, null, null, null, _ => ServerTelegramTexts.DeviceGone, MenuScreens.BackOnly());
            return;
        }
        if (PolicyRepository.GetUserBySid(db, deviceId, sid) is not { IsRestricted: true, Removed: false } user)
        {
            Answer(c, tap, ServerTelegramTexts.UserGone);
            Render(c, target, MenuCodes.Home, null, null, null, _ => ServerTelegramTexts.UserGone, MenuScreens.BackOnly());
            return;
        }
        var function = MenuCodes.FunctionOf(code)!;
        var name = user.DisplayName;
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(c.Now);
        var offline = device.LastContactUtc is not { } last || c.Now - last > GraceAnswers.OnlineWindow;

        switch (code)
        {
            case MenuCodes.NoEnd:
                Answer(c, tap, "");
                Render(c, target, function, deviceId, sid, null, Header(device, m => MenuTexts.NoEndQuestion(m, name)), MenuScreens.NoEndConfirm());
                return;
            case MenuCodes.LockConfirm:
                Lock(c, bot, target, device, user);
                Answer(c, tap, ServerTelegramTexts.Sending);
                return;
        }

        string? refusal;
        TimeOnly? movedEnd = null;
        try
        {
            refusal = Change(c, bot, device, user, today, code, out movedEnd);
        }
        catch (PolicyRefusedException)
        {
            refusal = ServerTelegramTexts.ChangeRefused;
        }
        var item = ServerToday.Item(db, deviceId, user, today);
        string result;
        Func<TelegramMarkup, string> screen;
        if (MenuCodes.GrantMinutes(code) is { } minutes)
        {
            // bonus-moves-today-end, design D6: the result names today's end if the grant moved it.
            result = refusal ?? MenuTexts.Granted(minutes, movedEnd);
            screen = m => MenuTexts.TimeScreen(m, name);
        }
        else if (function == MenuCodes.Bedtime)
        {
            result = refusal ?? (item.End is { } end ? "✅ " + TodayTelegramTexts.EndText(end) : "");
            screen = m => MenuTexts.BedtimeScreen(m, name, item.End, item.Extended);
        }
        else
        {
            result = refusal ?? (item.BreaksOff ? "✅ " + TodayTelegramTexts.BreaksOffDone : "✅ " + TodayTelegramTexts.BreaksOnDone);
            screen = m => MenuTexts.BreaksScreen(m, name, item.BreaksOff, item.BreaksFeature);
        }
        if (refusal is null && offline)
            result += "\n" + ServerTelegramTexts.Offline;
        Answer(c, tap, refusal ?? result.Split('\n')[0]);
        Render(c, target, function, deviceId, sid, null, Header(device, m => MenuTexts.WithResult(screen(m), m.Escape(result))), MenuScreens.BackOnly());
    }

    /// <summary>
    /// The change of a grant, a bedtime or a breaks code with a new revision, in one savepoint. Returns the German
    /// refusal, or null after a change.
    /// </summary>
    private static string? Change(TelegramBot.UpdateContext c, TelegramBot bot, DeviceRow device, PolicyUserRow user, DateOnly today, string code,
        out TimeOnly? movedEnd)
    {
        var db = c.Db;
        movedEnd = null;
        db.Execute("SAVEPOINT pcs_menu");
        try
        {
            var refusal = code switch
            {
                MenuCodes.Bedtime30 => ServerToday.Bedtime(db, user, today, 30, c.Now),
                MenuCodes.Bedtime60 => ServerToday.Bedtime(db, user, today, 60, c.Now),
                MenuCodes.NoEndConfirm => ServerToday.Bedtime(db, user, today, null, c.Now),
                MenuCodes.BreaksOff => ServerToday.SetBreaksOff(db, device.DeviceId, user, today, true),
                MenuCodes.BreaksOn => ServerToday.SetBreaksOff(db, device.DeviceId, user, today, false),
                _ => ServerTodayRefusal.None,
            };
            if (refusal != ServerTodayRefusal.None)
            {
                db.Execute("ROLLBACK TO pcs_menu");
                db.Execute("RELEASE pcs_menu");
                return ServerToday.Text(refusal);
            }
            var detail = code;
            if (MenuCodes.GrantMinutes(code) is { } minutes)
            {
                // bonus-moves-today-end, design D1: the grant moves today's end in the same revision when its time does not fit.
                var (grantId, moved) = ServerToday.Grant(db, device, user, today, minutes, c.Now);
                movedEnd = moved;
                detail = $"+{minutes} min for {PolicyRepository.Date(today)} ({grantId})" + (moved is { } end ? $", end {TodayEnd.Text(end)}" : "");
            }
            var revision = RevisionBuilder.BuildAndStore(db, bot.Key, device.DeviceId, c.Now);
            AuditLog.Write(db, c.Now, ActorTelegram, "telegram.menu", device.DeviceId, $"user {user.Id}: {detail}, revision {revision}");
            db.Execute("RELEASE pcs_menu");
            c.Wake.Add(device.DeviceId);
            return null;
        }
        catch
        {
            db.Execute("ROLLBACK TO pcs_menu");
            db.Execute("RELEASE pcs_menu");
            throw;
        }
    }

    /// <summary>
    /// The lock of the parent (spec "The lock of the menu is the lock of the parent"): the Server Command <c>lock</c> with
    /// the countdown of 15 seconds and the default text. The screen waits without buttons; the sender edits it with the
    /// result of the PC and "Zurück" (<see cref="TelegramSender"/>).
    /// </summary>
    private static void Lock(TelegramBot.UpdateContext c, TelegramBot bot, Target target, DeviceRow device, PolicyUserRow user)
    {
        var db = c.Db;
        var command = CommandService.Insert(db, bot.Key, c.Now, device.DeviceId, ServerCommandKind.Lock, user.Sid,
            new ServerCommandParameters(MenuScreens.LockSeconds, null), ActorTelegram);
        c.Wake.Add(device.DeviceId);
        var name = user.DisplayName;
        Func<TelegramMarkup, string> header = m => ParentTelegramTexts.DeviceHeader(device.Name, m) + "\n" + MenuTexts.LockButton + ": "
                                                  + m.Escape(ParentTelegramTexts.Limit(name, 64));
        var ticketId = TelegramStore.InsertTicket(db, TelegramStore.TicketMenu, device.DeviceId, user.Sid, StateJson(MenuCodes.Lock, null), [],
            c.Now, c.Now + TelegramStore.MenuLifetime);
        TelegramStore.SetTicketMessage(db, ticketId, target.ChatId, target.MessageId!.Value, header(TelegramMarkup.Html));
        TelegramStore.SetTicketCommand(db, ticketId, command.CommandId);
        c.Actions.Add(new EditAction(target.ChatId, target.MessageId.Value, m => header(m) + "\n\n" + MenuTexts.Sending, Keyboard.None()));
    }

    /// <summary>The keyboard with "Zurück" for the result edit of a lock (a new menu ticket on the same message).</summary>
    public static JsonObject BackKeyboard(DbSession db, TicketRow ticket, DateTimeOffset now)
    {
        var rows = MenuScreens.BackOnly();
        var ticketId = TelegramStore.InsertTicket(db, TelegramStore.TicketMenu, null, null, StateJson(MenuCodes.Home, null), MenuScreens.Codes(rows),
            now, now + TelegramStore.MenuLifetime);
        if (ticket.ChatId is { } chat && ticket.ChatMessageId is { } message)
            TelegramStore.SetTicketMessage(db, ticketId, chat, message);
        return MenuKeyboard.Rows(ticketId, rows);
    }

    /// <summary>The result line of the lock of the menu.</summary>
    public static string LockResult(DbSession db, TicketRow ticket, string? result)
    {
        var name = ticket.DeviceId is not null && ticket.Sid is not null
            ? PolicyRepository.GetUserBySid(db, ticket.DeviceId, ticket.Sid)?.DisplayName ?? ""
            : "";
        return result switch
        {
            ServerCommandResult.Done => MenuTexts.Locked(TelegramMarkup.Html, name),
            ServerCommandResult.NotSignedIn => MenuTexts.NotSignedIn(TelegramMarkup.Html, name),
            _ => ServerTelegramTexts.CommandFailed,
        };
    }

    // ── Render ──

    /// <summary>
    /// Makes the ticket of a new screen and sends it as a new message or as an edit of the message of a tap. Each
    /// render makes a new ticket, so the buttons of an earlier state stay invalid (design D3).
    /// </summary>
    private static void Render(TelegramBot.UpdateContext c, Target target, string function, string? deviceId, string? sid, List<string>? choices,
        Func<TelegramMarkup, string> text, IReadOnlyList<IReadOnlyList<MenuButton>> rows, JsonArray? before = null)
    {
        var db = c.Db;
        var ticketId = TelegramStore.InsertTicket(db, TelegramStore.TicketMenu, deviceId, sid, StateJson(function, choices), MenuScreens.Codes(rows),
            c.Now, c.Now + TelegramStore.MenuLifetime);
        var keyboard = MenuKeyboard.Rows(ticketId, rows, before);
        if (target.MessageId is { } messageId)
        {
            TelegramStore.SetTicketMessage(db, ticketId, target.ChatId, messageId);
            c.Actions.Add(new EditAction(target.ChatId, messageId, text, keyboard));
        }
        else
        {
            c.Actions.Add(new SendAction(target.ChatId, text, keyboard, ticketId));
        }
    }

    private static string StateJson(string function, List<string>? choices) =>
        JsonSerializer.Serialize(new MenuState(function, choices));

    private static MenuState ParseState(string? json)
    {
        try
        {
            return json is null ? new MenuState(MenuCodes.Home, null) : JsonSerializer.Deserialize<MenuState>(json) ?? new MenuState(MenuCodes.Home, null);
        }
        catch (JsonException)
        {
            return new MenuState(MenuCodes.Home, null);
        }
    }
}
