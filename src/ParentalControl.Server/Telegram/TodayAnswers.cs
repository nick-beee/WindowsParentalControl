using System.Text.Json.Nodes;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Schedule;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// The command <c>/heute</c> of the server bot (bedtime-extension, design D10): one message for each Restricted User of
/// a device with today's end, the breaks state and the buttons. A tap runs the same change as the admin routes (design
/// D3, D4) with a new revision, and edits the message with the result.
/// </summary>
internal static class TodayAnswers
{
    public const string Plus30 = "b30";
    public const string Plus60 = "b60";
    public const string NoEnd = "bx";
    public const string BreaksOff = "p1";
    public const string BreaksOn = "p0";

    private static readonly List<string> AllOptions = [Plus30, Plus60, NoEnd, BreaksOff, BreaksOn];

    /// <summary>Sends the messages of <c>/heute</c> for <paramref name="devices"/>.</summary>
    public static void Send(TelegramBot.UpdateContext c, long chatId, IReadOnlyList<DeviceRow> devices)
    {
        var sent = false;
        foreach (var device in devices)
        {
            var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(c.Now);
            var offline = IsOffline(device, c.Now);
            foreach (var user in PolicyRepository.Users(c.Db, device.DeviceId).Where(u => u.IsRestricted && !u.Removed)
                         .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase))
            {
                var ticketId = TelegramStore.InsertTicket(c.Db, TelegramStore.TicketToday, device.DeviceId, user.Sid, user.Sid, AllOptions, c.Now,
                    c.Now + TimeSpan.FromDays(1));
                var item = ServerToday.Item(c.Db, device.DeviceId, user, today);
                c.Actions.Add(new SendAction(chatId, Text(device, item, offline, null), Buttons(ticketId, item), ticketId));
                sent = true;
            }
        }
        if (!sent)
            TelegramBot.Reply(c, chatId, _ => TodayTelegramTexts.NoUsers);
    }

    private static bool IsOffline(DeviceRow device, DateTimeOffset now) =>
        device.LastContactUtc is not { } last || now - last > GraceAnswers.OnlineWindow;

    /// <param name="result">The result of the last tap, or null.</param>
    private static Func<TelegramMarkup, string> Text(DeviceRow device, ServerTodayItem item, bool offline, string? result) => m =>
        TodayTelegramTexts.Header(m) + "\n" + ParentTelegramTexts.DeviceHeader(device.Name, m) + "\n"
        + TodayTelegramTexts.UserLine(m, item.Username, item.End, item.Extended, item.BreaksOff)
        + (result is null ? "" : "\n\n" + m.Escape(result))
        + (offline ? "\n" + ServerTelegramTexts.Offline : "");

    private static JsonObject Buttons(long ticketId, ServerTodayItem item) => Keyboard.Rows(ticketId,
    [
        [(TodayTelegramTexts.Plus30Button, Plus30), (TodayTelegramTexts.Plus60Button, Plus60)],
        [(TodayTelegramTexts.NoEndButton, NoEnd)],
        [item.BreaksOff ? (TodayTelegramTexts.BreaksOnButton, BreaksOn) : (TodayTelegramTexts.BreaksOffButton, BreaksOff)],
    ]);

    public static void Handle(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, Tap tap)
    {
        var db = c.Db;
        if (!AllOptions.Contains(tap.Option) || ticket.DeviceId is null || ticket.Sid is null)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UnknownButton));
            return;
        }
        TelegramStore.SetTicketMessage(db, ticket.TicketId, tap.ChatId, tap.MessageId);
        if (DeviceRepository.Get(db, ticket.DeviceId) is not { IsRemoved: false } device)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.DeviceGone));
            return;
        }
        if (PolicyRepository.GetUserBySid(db, device.DeviceId, ticket.Sid) is not { Removed: false, IsRestricted: true } user)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UserGone));
            return;
        }
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(c.Now);

        db.Execute("SAVEPOINT pcs_today");
        ServerTodayRefusal refusal;
        try
        {
            refusal = tap.Option switch
            {
                Plus30 => ServerToday.Bedtime(db, user, today, 30, c.Now),
                Plus60 => ServerToday.Bedtime(db, user, today, 60, c.Now),
                NoEnd => ServerToday.Bedtime(db, user, today, null, c.Now),
                _ => ServerToday.SetBreaksOff(db, device.DeviceId, user, today, tap.Option == BreaksOff),
            };
            if (refusal == ServerTodayRefusal.None)
            {
                var revision = RevisionBuilder.BuildAndStore(db, bot.Key, device.DeviceId, c.Now);
                AuditLog.Write(db, c.Now, "telegram", "telegram.today", device.DeviceId, $"user {user.Id}: {tap.Option}, revision {revision}");
                db.Execute("RELEASE pcs_today");
                c.Wake.Add(device.DeviceId);
            }
            else
            {
                db.Execute("ROLLBACK TO pcs_today");
                db.Execute("RELEASE pcs_today");
            }
        }
        catch (PolicyRefusedException)
        {
            db.Execute("ROLLBACK TO pcs_today");
            db.Execute("RELEASE pcs_today");
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.ChangeRefused));
            return;
        }

        var item = ServerToday.Item(db, device.DeviceId, user, today);
        string answer;
        if (refusal != ServerTodayRefusal.None)
            answer = ServerToday.Text(refusal);
        else if (tap.Option is BreaksOff)
            answer = TodayTelegramTexts.BreaksOffDone;
        else if (tap.Option is BreaksOn)
            answer = TodayTelegramTexts.BreaksOnDone;
        else
            answer = item.End is { } end ? TodayTelegramTexts.EndText(end) : "";
        c.Actions.Add(new AnswerAction(tap.CallbackId, answer));
        c.Actions.Add(new EditAction(tap.ChatId, tap.MessageId, Text(device, item, IsOffline(device, c.Now), answer), Buttons(ticket.TicketId, item)));
    }
}
