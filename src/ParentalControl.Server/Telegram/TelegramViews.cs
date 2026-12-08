using System.Globalization;
using System.Text.Json.Nodes;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// <c>/status</c>, <c>/break</c> and <c>/heute</c> from the data of the server, and the device selection (server-telegram, design D9).
/// No request goes to a device for them.
/// </summary>
internal static class TelegramViews
{
    public const string CommandStatus = "status";
    public const string CommandBreak = "break";
    public const string CommandToday = "today";
    public const string AllDevices = "all";

    public static void Pick(TelegramBot.UpdateContext c, TicketRow ticket, Tap tap)
    {
        if (!int.TryParse(tap.Option, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= ticket.Options.Count)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UnknownButton));
            return;
        }
        var choice = ticket.Options[index];
        var devices = DeviceRepository.All(c.Db).Where(d => !d.IsRemoved && (choice == AllDevices || d.DeviceId == choice)).ToList();
        c.Actions.Add(new AnswerAction(tap.CallbackId, ""));
        if (devices.Count == 0)
        {
            TelegramBot.Reply(c, tap.ChatId, _ => ServerTelegramTexts.DeviceGone);
            return;
        }
        Run(c, tap.ChatId, ticket.RefId ?? "", devices);
    }

    public static void Run(TelegramBot.UpdateContext c, long chatId, string command, IReadOnlyList<DeviceRow> devices)
    {
        if (command == CommandStatus)
        {
            var texts = devices.Select(d => Status(c.Db, d, c.Now)).ToList();
            TelegramBot.Reply(c, chatId, m => string.Join("\n\n", texts.Select(t => t(m))));
        }
        else if (command == CommandBreak)
        {
            Breaks(c, chatId, devices);
        }
        else if (command == CommandToday)
        {
            TodayAnswers.Send(c, chatId, devices);
        }
    }

    // ── /status (spec "Status from the server data") ──

    internal static Func<TelegramMarkup, string> Status(DbSession db, DeviceRow device, DateTimeOffset now)
    {
        var zone = DeviceClock.ZoneOf(device.ControlTimeZone);
        var today = zone.Today(now);
        var online = device.LastContactUtc is { } last && now - last <= GraceAnswers.OnlineWindow;
        var lastSeen = device.LastContactUtc is { } seen
            ? TimeZoneInfo.ConvertTime(seen, zone.Zone).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)
            : "noch nie";
        var newest = DeviceRepository.NewestRevision(db, device.DeviceId);
        var days = UsageRepository.Range(db, device.DeviceId, today, today).ToDictionary(d => d.Sid, StringComparer.OrdinalIgnoreCase);
        var users = PolicyRepository.Users(db, device.DeviceId).Where(u => u.IsRestricted && !u.Removed)
            .Select(u => (u.DisplayName, Limit: TodayLimit(db, u.Id, today), Day: days.GetValueOrDefault(u.Sid))).ToList();
        var pending = GraceRequests.Pending(db, device.DeviceId).Count;

        return m =>
        {
            var lines = new List<string>
            {
                ParentTelegramTexts.DeviceHeader(device.Name, m),
                online ? "🟢 Online" : "⚪ Zuletzt gesehen: " + lastSeen,
                $"Richtlinie: angewendet {(device.AppliedRevision is { } a ? a.ToString(CultureInfo.InvariantCulture) : "-")}, neueste {newest.ToString(CultureInfo.InvariantCulture)}",
            };
            foreach (var (name, limit, day) in users)
            {
                var user = m.Escape(ParentTelegramTexts.Limit(name, 64));
                lines.Add(day is null
                    ? $"• {user}: heute noch keine Daten (Limit {ParentTelegramTexts.Duration(limit)})"
                    : $"• {user}: {ParentTelegramTexts.Duration(day.MinutesUsed)} von {ParentTelegramTexts.Duration(limit)}"
                      + (day.BonusMinutes > 0 ? $", Bonus {ParentTelegramTexts.Duration(day.BonusMinutes)}" : ""));
            }
            if (users.Count == 0)
                lines.Add("• Kein eingeschränkter Benutzer.");
            lines.Add($"Offene Anfragen: {pending.ToString(CultureInfo.InvariantCulture)}");
            return string.Join("\n", lines);
        };
    }

    /// <summary>The daily minutes of the user today: an exception, else the day schedule of the weekday, else the base limit.</summary>
    private static int TodayLimit(DbSession db, long userId, DateOnly today)
    {
        if (PolicyRepository.ScheduleExceptions(db, userId, today).FirstOrDefault(e => e.Date == today) is { } exception)
            return exception.DailyMinutes;
        if (PolicyRepository.ScheduleDays(db, userId).FirstOrDefault(d => d.DayOfWeek == (int)today.DayOfWeek) is { } day)
            return day.DailyMinutes;
        return PolicyRepository.GetLimit(db, userId)?.DailyMinutes ?? 120;
    }

    // ── /break (spec "Break buttons end only their Break") ──

    public sealed record BreakNotice(string DeviceId, string Sid, string Username, DateTimeOffset StartedUtc, DateTimeOffset EndsUtc);

    public static BreakNotice? Notice(DbSession db, string deviceId, string sid, DateTimeOffset startedUtc) => db.QuerySingle(
        "SELECT device_id, sid, username, started_utc, ends_utc FROM break_notices WHERE device_id = $device AND sid = $sid AND started_utc = $start",
        MapNotice, ("$device", deviceId), ("$sid", sid), ("$start", DbSession.Time(startedUtc)));

    public static List<BreakNotice> Running(DbSession db, string deviceId, DateTimeOffset now) => db.Query(
        "SELECT device_id, sid, username, started_utc, ends_utc FROM break_notices WHERE device_id = $device AND ends_utc > $now ORDER BY started_utc",
        MapNotice, ("$device", deviceId), ("$now", DbSession.Time(now)));

    private static BreakNotice MapNotice(Microsoft.Data.Sqlite.SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.GetString(2), DbSession.ParseTime(r.GetString(3)), DbSession.ParseTime(r.GetString(4)));

    private static void Breaks(TelegramBot.UpdateContext c, long chatId, IReadOnlyList<DeviceRow> devices)
    {
        var (lines, rows) = BreakButtons(c, devices);
        if (lines.Count == 0)
        {
            TelegramBot.Reply(c, chatId, _ => ServerTelegramTexts.NoBreaks);
            return;
        }
        c.Actions.Add(new SendAction(chatId, BreakList(lines), new JsonObject { ["inline_keyboard"] = rows }));
    }

    /// <summary>The text of a list of running Breaks.</summary>
    public static Func<TelegramMarkup, string> BreakList(IReadOnlyList<Func<TelegramMarkup, string>> lines) =>
        m => BreakTelegramTexts.Header(m) + "\n" + string.Join("\n", lines.Select(l => l(m)));

    /// <summary>
    /// One line and one end button (a ticket of kind break) for each running Break of <paramref name="devices"/>. The
    /// menu (telegram-menu, design D4) uses the same buttons.
    /// </summary>
    public static (List<Func<TelegramMarkup, string>> Lines, JsonArray Rows) BreakButtons(TelegramBot.UpdateContext c, IReadOnlyList<DeviceRow> devices)
    {
        var lines = new List<Func<TelegramMarkup, string>>();
        var rows = new JsonArray();
        foreach (var device in devices)
        {
            var zone = DeviceClock.ZoneOf(device.ControlTimeZone).Zone;
            foreach (var notice in Running(c.Db, device.DeviceId, c.Now))
            {
                var ticketId = TelegramStore.InsertTicket(c.Db, TelegramStore.TicketBreak, device.DeviceId, notice.Sid,
                    DbSession.Time(notice.StartedUtc), [DeviceActions.EndOption], c.Now);
                var name = ParentTelegramTexts.Limit(notice.Username, 64);
                var deviceName = device.Name;
                var end = BreakTexts.EndText(notice.EndsUtc.UtcDateTime, zone);
                lines.Add(m => $"• {m.Escape(name)} ({m.Escape(ParentTelegramTexts.Limit(deviceName, 64))}): Pause bis {end} Uhr");
                rows.Add(new JsonArray(new JsonObject
                {
                    ["text"] = BreakTelegramTexts.EndButton(name),
                    ["callback_data"] = Keyboard.Data(ticketId, DeviceActions.EndOption),
                }));
            }
        }
        return (lines, rows);
    }
}

/// <summary>
/// The buttons that act on a PC through a Server Command (design D9): the end of a Break and the lock of the
/// administrator sign-in alert. The card shows the result of the PC later (<see cref="TelegramSender"/>).
/// </summary>
internal static class DeviceActions
{
    public const string EndOption = "end";
    public const string SelfOption = "self";
    public const string LockOption = "lock";

    public const string Actor = "telegram";

    /// <summary>The card text with a line below it. Without a stored card (or for plain text) only the line.</summary>
    public static Func<TelegramMarkup, string> AppendToCard(TicketRow ticket, string line) =>
        m => m == TelegramMarkup.Html && ticket.CardText is { } card ? card + "\n\n" + line : line;

    public static void EndBreak(TelegramBot.UpdateContext c, Security.ServerSigningKey key, TicketRow ticket, Tap tap)
    {
        var db = c.Db;
        if (tap.Option != EndOption || ticket.DeviceId is null || ticket.Sid is null || ticket.RefId is null)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UnknownButton));
            return;
        }
        TelegramStore.SetTicketMessage(db, ticket.TicketId, tap.ChatId, tap.MessageId);
        if (ticket.State != TelegramStore.StateOpen)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ticket.State == TelegramStore.StateAwaitingCommand ? ServerTelegramTexts.Sending : BreakTelegramTexts.AlreadyEnded()));
            return;
        }
        var started = DbSession.ParseTime(ticket.RefId);
        var notice = TelegramViews.Notice(db, ticket.DeviceId, ticket.Sid, started);
        if (notice is null || notice.EndsUtc <= c.Now)
        {
            TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, "ended");
            c.Actions.Add(new AnswerAction(tap.CallbackId, BreakTelegramTexts.AlreadyEnded()));
            return;
        }
        if (DeviceRepository.Get(db, ticket.DeviceId) is not { IsRemoved: false })
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.DeviceGone));
            return;
        }
        var command = CommandService.Insert(db, key, c.Now, ticket.DeviceId, ServerCommandKind.EndBreak, ticket.Sid,
            new ServerCommandParameters(BreakStartedUtc: started), Actor);
        TelegramStore.SetTicketCommand(db, ticket.TicketId, command.CommandId);
        c.Wake.Add(ticket.DeviceId);
        c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.Sending));
    }

    /// <summary>The ref_id of a Category Break ticket: "&lt;category&gt;|&lt;start&gt;|&lt;end&gt;".</summary>
    public static string CategoryBreakRef(Domain.Categories.AppCategory category, DateTimeOffset start, DateTimeOffset end) =>
        $"{category}|{DbSession.Time(start)}|{DbSession.Time(end)}";

    public static (Domain.Categories.AppCategory Category, DateTimeOffset Start, DateTimeOffset End)? ParseCategoryBreakRef(string? refId)
    {
        var parts = refId?.Split('|');
        if (parts is not { Length: 3 } || !Domain.Categories.AppCategories.TryParse(parts[0], out var category)
            || !CategoryBreakRule.IsAllowedCategory(category))
            return null;
        try { return (category, DbSession.ParseTime(parts[1]), DbSession.ParseTime(parts[2])); }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// The end button of a Category Break notice (category-breaks, design D9): the Server Command
    /// <c>end_category_break</c> with the category and the start of the ticket, so the PC ends only that Category Break.
    /// A second tap, a tap after the end time, or a ticket of a removed device sends nothing.
    /// </summary>
    public static void EndCategoryBreak(TelegramBot.UpdateContext c, Security.ServerSigningKey key, TicketRow ticket, Tap tap)
    {
        var db = c.Db;
        var data = ParseCategoryBreakRef(ticket.RefId);
        if (tap.Option != EndOption || ticket.DeviceId is null || ticket.Sid is null || data is null)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UnknownButton));
            return;
        }
        TelegramStore.SetTicketMessage(db, ticket.TicketId, tap.ChatId, tap.MessageId);
        if (ticket.State != TelegramStore.StateOpen)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ticket.State == TelegramStore.StateAwaitingCommand ? ServerTelegramTexts.Sending : BreakTelegramTexts.AlreadyEnded()));
            return;
        }
        var (category, started, ends) = data.Value;
        if (ends <= c.Now)
        {
            TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, "ended");
            c.Actions.Add(new AnswerAction(tap.CallbackId, BreakTelegramTexts.AlreadyEnded()));
            return;
        }
        if (DeviceRepository.Get(db, ticket.DeviceId) is not { IsRemoved: false })
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.DeviceGone));
            return;
        }
        // Only to a device that still knows category breaks (spec "The server sends end_category_break").
        if (!DeviceRepository.HasPolicyFeature(db, ticket.DeviceId, PolicyFeatures.CategoryBreaks))
        {
            TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, "no_feature");
            c.Actions.Add(new AnswerAction(tap.CallbackId, Web.ServerTexts.CategoryBreaksUnsupported));
            return;
        }
        var command = CommandService.Insert(db, key, c.Now, ticket.DeviceId, ServerCommandKind.EndCategoryBreak, ticket.Sid,
            new ServerCommandParameters(BreakStartedUtc: started, Category: category.ToString()), Actor);
        TelegramStore.SetTicketCommand(db, ticket.TicketId, command.CommandId);
        c.Wake.Add(ticket.DeviceId);
        c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.Sending));
    }

    public static void AdminVerify(TelegramBot.UpdateContext c, Security.ServerSigningKey key, TicketRow ticket, Tap tap)
    {
        var db = c.Db;
        TelegramStore.SetTicketMessage(db, ticket.TicketId, tap.ChatId, tap.MessageId);
        if (ticket.State != TelegramStore.StateOpen)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ticket.State == TelegramStore.StateAwaitingCommand ? ServerTelegramTexts.Sending : ServerTelegramTexts.AlreadyAnswered));
            return;
        }
        var device = ticket.DeviceId is null ? null : DeviceRepository.Get(db, ticket.DeviceId);
        var local = device is null ? c.Now.UtcDateTime : TimeZoneInfo.ConvertTime(c.Now, DeviceClock.ZoneOf(device.ControlTimeZone).Zone).DateTime;
        if (tap.Option == SelfOption)
        {
            TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, "self");
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.SelfConfirmed));
            c.Actions.Add(new EditAction(tap.ChatId, tap.MessageId, AppendToCard(ticket, ServerTelegramTexts.LoginConfirmed(local)), Keyboard.None()));
            return;
        }
        if (tap.Option != LockOption || ticket.Sid is null
            || !int.TryParse(ticket.RefId, NumberStyles.None, CultureInfo.InvariantCulture, out var sessionId) || sessionId < 1)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UnknownButton));
            return;
        }
        if (device is not { IsRemoved: false })
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.DeviceGone));
            return;
        }
        // security_lock: only from this button, never from the admin routes (design D9).
        var command = CommandService.Insert(db, key, c.Now, device.DeviceId, ServerCommandKind.SecurityLock, ticket.Sid,
            new ServerCommandParameters(SessionId: sessionId), Actor);
        TelegramStore.SetTicketCommand(db, ticket.TicketId, command.CommandId);
        c.Wake.Add(device.DeviceId);
        c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.Sending));
    }
}
