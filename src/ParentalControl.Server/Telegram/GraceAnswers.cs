using System.Globalization;
using System.Text.Json.Nodes;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.Schedule;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// The Grace Request cards and the answers of the parent (server-telegram, design D7, D8). An approval of minutes
/// becomes a Bonus Grant, an approval of a schedule change becomes policy; each answer, also a decline, becomes a
/// signed Request Decision. All of it commits in the transaction of the tap, one time only per request.
/// </summary>
internal static class GraceAnswers
{
    public const string DeclineMenu = "dm";
    public const string DeclineCustom = "cu";
    public const string ApproveDay = "day";
    public const string ApproveWeek = "week";

    /// <summary>The device counts as offline if its last contact is older than this (design D9, D10).</summary>
    public static readonly TimeSpan OnlineWindow = TimeSpan.FromMinutes(2);

    public static string MinutesOption(int minutes) => "m" + minutes.ToString(CultureInfo.InvariantCulture);

    public static string PresetOption(int preset) => "p" + preset.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The extra choice of a card (bedtime-extension, design D2): the requested minutes, the Fitting End and today's end
    /// when the card was made. The tap option <c>x&lt;HHmm&gt;</c> carries the Fitting End, so a late tap applies the end
    /// of the label. The ticket also keeps the marker <c>e&lt;HHmm&gt;</c> with today's end, so each edit of the card keeps
    /// its line; the marker is not a button. A callback option has at most 8 letters and digits.
    /// </summary>
    public sealed record ExtraChoice(int Minutes, TimeOnly FitEnd, TimeOnly TodayEnd)
    {
        public const char OptionPrefix = 'x';
        public const char MarkerPrefix = 'e';

        public string Option => OptionPrefix + ParentalControl.Domain.Schedule.TodayEnd.Compact(FitEnd);

        public string Marker => MarkerPrefix + ParentalControl.Domain.Schedule.TodayEnd.Compact(TodayEnd);

        /// <summary>The time of an option or a marker with <paramref name="prefix"/>, or null.</summary>
        public static TimeOnly? TimeOf(string option, char prefix) =>
            option.Length == 5 && option[0] == prefix ? ParentalControl.Domain.Schedule.TodayEnd.Parse(option[1..]) : null;
    }

    /// <summary>
    /// The extra choice of a new card, or null: only a request for minutes of today with a Fitting End later than today's
    /// end (design D2).
    /// </summary>
    public static ExtraChoice? Extra(DbSession db, DeviceRow device, GraceRow request, DateTimeOffset nowUtc)
    {
        if (request.Kind == DeviceGraceRequest.KindScheduleChange || request.Minutes <= 0 || device.IsRemoved)
            return null;
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(nowUtc);
        if (request.Date != today || PolicyRepository.GetUserBySid(db, device.DeviceId, request.Sid) is not { Removed: false } user)
            return null;
        if (ServerToday.Current(db, user.Id, today) is not { } current)
            return null;
        return ServerToday.FitEnd(db, device.DeviceId, user, today, ServerToday.TimeOfDay(device, nowUtc), request.Minutes) is { } fit
            ? new ExtraChoice(request.Minutes, fit, current.End)
            : null;
    }

    /// <summary>The extra choice that the ticket of a card offers, or null.</summary>
    public static ExtraChoice? ExtraOf(TicketRow ticket, GraceRow request)
    {
        var fit = ticket.Options.Select(o => ExtraChoice.TimeOf(o, ExtraChoice.OptionPrefix)).FirstOrDefault(t => t is not null);
        var end = ticket.Options.Select(o => ExtraChoice.TimeOf(o, ExtraChoice.MarkerPrefix)).FirstOrDefault(t => t is not null);
        return fit is { } f && end is { } e ? new ExtraChoice(request.Minutes, f, e) : null;
    }

    /// <summary>The options of a new card.</summary>
    public static List<string> Options(GraceRow request, ExtraChoice? extra = null)
    {
        if (request.Kind == DeviceGraceRequest.KindScheduleChange)
            return [ApproveDay, ApproveWeek, DeclineMenu];
        var options = ParentTelegramTexts.ApproveMinuteOptions(request.Minutes).Select(MinutesOption).ToList();
        if (extra is not null)
        {
            options.Add(extra.Option);
            options.Add(extra.Marker);
        }
        options.Add(DeclineMenu);
        return options;
    }

    /// <summary>The text of the card: the device, the request and the reason of the child, escaped; the line of the extra choice.</summary>
    public static string Card(TelegramMarkup m, DeviceRow device, GraceRow request, ExtraChoice? extra = null)
    {
        var created = TimeZoneInfo.ConvertTime(request.CreatedAt, DeviceClock.ZoneOf(device.ControlTimeZone).Zone).DateTime;
        var body = request.Kind == DeviceGraceRequest.KindScheduleChange
            ? ParentTelegramTexts.GraceRequestScheduleChange(request.Username, request.TargetDate ?? request.Date, request.Minutes,
                request.RequestedStart ?? "", request.RequestedEnd ?? "", request.Reason, created, m)
            : ParentTelegramTexts.GraceRequestExtension(request.Username, request.Minutes, request.Reason, created, m);
        var line = extra is null ? "" : "\n" + TodayTelegramTexts.CardLine(extra.TodayEnd, extra.FitEnd);
        return ParentTelegramTexts.DeviceHeader(device.Name, m) + "\n" + body + line;
    }

    /// <summary>The card of a ticket, with the line of its extra choice.</summary>
    private static string Card(TelegramMarkup m, DeviceRow device, GraceRow request, TicketRow ticket) =>
        Card(m, device, request, ExtraOf(ticket, request));

    /// <summary>The keyboard of a new card: the buttons of the PC bot, and the extra choice as its own row.</summary>
    public static JsonObject CardKeyboard(long ticketId, GraceRow request, ExtraChoice? extra = null)
    {
        if (request.Kind == DeviceGraceRequest.KindScheduleChange)
            return Keyboard.Rows(ticketId,
            [
                [(ParentTelegramTexts.ApproveDayButton, ApproveDay)],
                [(ParentTelegramTexts.ApproveWeeklyButton, ApproveWeek)],
                [(ParentTelegramTexts.DeclineButton, DeclineMenu)],
            ]);
        var buttons = ParentTelegramTexts.ApproveMinuteOptions(request.Minutes)
            .Select(v => (ParentTelegramTexts.ApproveMinutesButton(v), MinutesOption(v)))
            .Append((ParentTelegramTexts.DeclineButton, DeclineMenu)).ToList();
        var rows = buttons.Count <= 3
            ? [buttons]
            : buttons.Select((b, i) => (b, i)).GroupBy(x => x.i / 2).Select(g => g.Select(x => x.b).ToList()).ToList();
        if (extra is not null)
            rows.Insert(0, [(TodayTelegramTexts.ExtendButton(extra.Minutes, extra.FitEnd), extra.Option)]);
        return Keyboard.Rows(ticketId, rows.Select(r => r.AsEnumerable()));
    }

    private static JsonObject DeclineKeyboard(long ticketId) => Keyboard.Rows(ticketId,
        ParentTelegramTexts.DeclinePresets.Select(p => new[] { (p.Label, PresetOption(p.Number)) })
            .Append([(ParentTelegramTexts.DeclineCustomButton, DeclineCustom)])
            .Append([(ParentTelegramTexts.DeclineWithoutReasonButton, PresetOption(0))]));

    private static bool IsAllowed(TicketRow ticket, string option)
    {
        // The marker of the extra choice is data of the card, not a button.
        if (ExtraChoice.TimeOf(option, ExtraChoice.MarkerPrefix) is not null)
            return false;
        if (ticket.Options.Contains(option))
            return true;
        if (!ticket.Options.Contains(DeclineMenu))
            return false;
        return option == DeclineCustom || option is "p0" or "p1" or "p2" or "p3" or "p4";
    }

    public static void Handle(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, Tap tap)
    {
        var db = c.Db;
        TelegramStore.SetTicketMessage(db, ticket.TicketId, tap.ChatId, tap.MessageId);
        var request = long.TryParse(ticket.RefId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? GraceRequests.Get(db, id) : null;
        if (request is null)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.ButtonExpired));
            return;
        }
        if (!request.IsPending || ticket.State == TelegramStore.StateDone)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.AlreadyAnswered));
            return;
        }
        if (DeviceRepository.Get(db, request.DeviceId) is not { IsRemoved: false } device)
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.DeviceGone));
            return;
        }
        if (!IsAllowed(ticket, tap.Option))
        {
            c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UnknownButton));
            return;
        }

        var target = new CardTarget(tap.ChatId, tap.MessageId, tap.CallbackId);
        switch (tap.Option)
        {
            case DeclineMenu:
                c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.ChooseReason));
                c.Actions.Add(new EditAction(tap.ChatId, tap.MessageId,
                    m => Card(m, device, request, ticket) + "\n\n" + ServerTelegramTexts.DeclineMenuTitle, DeclineKeyboard(ticket.TicketId)));
                return;
            case DeclineCustom:
                TelegramStore.AwaitReason(db, ticket.TicketId, c.Now + TelegramBot.ReasonWindow);
                c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.WriteReason));
                c.Actions.Add(new EditAction(tap.ChatId, tap.MessageId,
                    m => Card(m, device, request, ticket) + "\n\n" + ServerTelegramTexts.WriteReasonPrompt, DeclineKeyboard(ticket.TicketId)));
                return;
            case ApproveDay or ApproveWeek:
                ApproveSchedule(c, bot, ticket, request, device, tap.Option == ApproveWeek, target);
                return;
        }
        if (tap.Option.StartsWith('p') && int.TryParse(tap.Option[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var preset))
        {
            Decline(c, bot, ticket, request, device, preset == 0 ? null : preset, null, target);
            return;
        }
        if (tap.Option.StartsWith('m') && int.TryParse(tap.Option[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
        {
            ApproveMinutes(c, bot, ticket, request, device, minutes, null, target);
            return;
        }
        if (ExtraChoice.TimeOf(tap.Option, ExtraChoice.OptionPrefix) is { } fitEnd)
        {
            // The extra choice is only for the requested minutes (design D2).
            ApproveMinutes(c, bot, ticket, request, device, request.Minutes, fitEnd, target);
            return;
        }
        c.Actions.Add(new AnswerAction(tap.CallbackId, ServerTelegramTexts.UnknownButton));
    }

    /// <summary>The card to edit, and the callback to answer (null for a custom reason that came as a message).</summary>
    private sealed record CardTarget(long ChatId, long MessageId, string? CallbackId);

    private static void Answer(TelegramBot.UpdateContext c, CardTarget target, string text)
    {
        if (target.CallbackId is { } id)
            c.Actions.Add(new AnswerAction(id, text));
        else
            TelegramBot.Reply(c, target.ChatId, _ => text);
    }

    private static bool IsOffline(DeviceRow device, DateTimeOffset now) => device.LastContactUtc is not { } last || now - last > OnlineWindow;

    private static DateTime Local(DeviceRow device, DateTimeOffset now) =>
        TimeZoneInfo.ConvertTime(now, DeviceClock.ZoneOf(device.ControlTimeZone).Zone).DateTime;

    /// <summary>
    /// Runs a policy change, its revision, the decision and the end of the request in a savepoint. A change that gives
    /// a policy the PC refuses rolls back and leaves the request open.
    /// </summary>
    private static bool Commit(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, GraceRow request, DeviceRow device,
        CardTarget target, Func<DbSession, (string Kind, int? Minutes, DateOnly? Date, int? Day, string? Start, string? End, string Audit)> change)
    {
        var db = c.Db;
        db.Execute("SAVEPOINT pcs_change");
        try
        {
            var values = change(db);
            var revision = RevisionBuilder.BuildAndStore(db, bot.Key, device.DeviceId, c.Now);
            RequestDecisions.Create(db, bot.Key, device.DeviceId, request.Id, request.LocalId, values.Kind, values.Minutes, values.Date, values.Day,
                values.Start, values.End, null, null, revision, c.Now);
            GraceRequests.Decide(db, request.Id, GraceRequests.StateApproved, c.Now);
            TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, values.Kind);
            AuditLog.Write(db, c.Now, "telegram", "telegram." + values.Kind, device.DeviceId,
                $"request {request.LocalId}, user {request.Sid}: {values.Audit}, revision {revision}");
            db.Execute("RELEASE pcs_change");
            c.Wake.Add(device.DeviceId);
            return true;
        }
        catch (PolicyRefusedException)
        {
            db.Execute("ROLLBACK TO pcs_change");
            db.Execute("RELEASE pcs_change");
            Answer(c, target, ServerTelegramTexts.ChangeRefused);
            return false;
        }
    }

    /// <param name="laterEnd">The end of the extra choice (bedtime-extension, design D2), or null for the plain approval.</param>
    private static void ApproveMinutes(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, GraceRow request, DeviceRow device,
        int minutes, TimeOnly? laterEnd, CardTarget target)
    {
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(c.Now);
        if (laterEnd is not null && request.Date != today)
        {
            // The request stays open; the plain approval and the decline still work.
            Answer(c, target, TodayTelegramTexts.DayOver);
            return;
        }
        if (PolicyRepository.GetUserBySid(c.Db, device.DeviceId, request.Sid) is not { Removed: false } user)
        {
            Answer(c, target, ServerTelegramTexts.UserGone);
            return;
        }
        var committed = Commit(c, bot, ticket, request, device, target, db =>
        {
            var grantId = ServerCommandCheck.NewCommandId();
            PolicyRepository.InsertGrant(db, grantId, device.DeviceId, user.Id, request.Date, minutes, c.Now);
            // An end that is already the same or later stays (design D2).
            var moved = laterEnd is { } end && ServerToday.ExtendTo(db, user, today, end, c.Now);
            return (RequestDecisionKinds.ApprovedMinutes, minutes, request.Date, null, null, null,
                $"+{minutes} min for {PolicyRepository.Date(request.Date)} ({grantId})" + (moved ? $", end {TodayEnd.Text(laterEnd!.Value)}" : ""));
        });
        if (!committed)
            return;
        var offline = IsOffline(device, c.Now);
        var local = Local(device, c.Now);
        var finalEnd = laterEnd is null ? null : ServerToday.Current(c.Db, user.Id, today)?.End;
        Answer(c, target, finalEnd is { } shown ? TodayTelegramTexts.ApprovedUntilShort(minutes, shown) : $"+{minutes} Min. erlaubt!");
        c.Actions.Add(new EditAction(target.ChatId, target.MessageId,
            m => Card(m, device, request, ticket) + "\n\n"
                 + (finalEnd is { } e ? TodayTelegramTexts.ApprovedUntil(minutes, e, local) : ServerTelegramTexts.ApprovedMinutes(minutes, local))
                 + (offline ? "\n" + ServerTelegramTexts.Offline : ""),
            Keyboard.None()));
    }

    private static void ApproveSchedule(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, GraceRow request, DeviceRow device,
        bool weekly, CardTarget target)
    {
        var day = request.TargetDate ?? request.Date;
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(c.Now);
        if (day < today)
        {
            // The request stays open; the parent can still decline it (spec "Day already past").
            Answer(c, target, ServerTelegramTexts.DayPast);
            return;
        }
        if (PolicyRepository.GetUserBySid(c.Db, device.DeviceId, request.Sid) is not { Removed: false } user)
        {
            Answer(c, target, ServerTelegramTexts.UserGone);
            return;
        }
        var start = request.RequestedStart ?? "";
        var end = request.RequestedEnd ?? "";
        var committed = Commit(c, bot, ticket, request, device, target, db =>
        {
            if (weekly)
            {
                PolicyRepository.SetScheduleDay(db, user.Id, new PolicyScheduleDay((int)day.DayOfWeek, request.Minutes, start, end));
                return (RequestDecisionKinds.ApprovedWeekly, request.Minutes, null, (int)day.DayOfWeek, start, end,
                    $"day {(int)day.DayOfWeek} {request.Minutes} min {start}-{end}");
            }
            PolicyRepository.UpsertScheduleException(db, user.Id, new PolicyScheduleException(day, request.Minutes, start, end), c.Now);
            return (RequestDecisionKinds.ApprovedException, request.Minutes, day, null, start, end,
                $"{PolicyRepository.Date(day)} {request.Minutes} min {start}-{end}");
        });
        if (!committed)
            return;
        var offline = IsOffline(device, c.Now);
        var local = Local(device, c.Now);
        Answer(c, target, weekly ? "Wochenplan geändert!" : "Ausnahme erlaubt!");
        c.Actions.Add(new EditAction(target.ChatId, target.MessageId,
            m => Card(m, device, request, ticket) + "\n\n"
                 + (weekly ? ServerTelegramTexts.ApprovedWeekly(day.DayOfWeek, local) : ServerTelegramTexts.ApprovedDay(day, local))
                 + (offline ? "\n" + ServerTelegramTexts.Offline : ""),
            Keyboard.None()));
    }

    private static void Decline(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, GraceRow request, DeviceRow device, int? preset,
        string? customReason, CardTarget target)
    {
        var db = c.Db;
        RequestDecisions.Create(db, bot.Key, device.DeviceId, request.Id, request.LocalId, RequestDecisionKinds.Declined, null, null, null, null,
            null, preset, customReason, 0, c.Now);
        GraceRequests.Decide(db, request.Id, GraceRequests.StateDeclined, c.Now);
        TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone, RequestDecisionKinds.Declined);
        AuditLog.Write(db, c.Now, "telegram", "telegram.declined", device.DeviceId,
            $"request {request.LocalId}, user {request.Sid}" + (preset is { } p ? $", preset {p}" : customReason is null ? "" : ", custom reason"));
        c.Wake.Add(device.DeviceId);

        var local = Local(device, c.Now);
        var label = preset is { } number ? ParentTelegramTexts.DeclinePresets.First(x => x.Number == number).Label : null;
        Answer(c, target, ServerTelegramTexts.Declined);
        c.Actions.Add(new EditAction(target.ChatId, target.MessageId,
            m => Card(m, device, request, ticket) + "\n\n" + ServerTelegramTexts.DeclinedLine(
                customReason is not null ? "„" + m.Escape(customReason) + "“" : label, local),
            Keyboard.None()));
    }

    /// <summary>The custom decline reason: the next text of the Parent Chat within 3 minutes (design D5).</summary>
    public static void DeclineWithCustomReason(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, string text)
    {
        var db = c.Db;
        var chatId = c.Bot.ChatId!.Value;
        var request = long.TryParse(ticket.RefId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? GraceRequests.Get(db, id) : null;
        if (request is null || !request.IsPending)
        {
            TelegramStore.SetTicketState(db, ticket.TicketId, TelegramStore.StateDone);
            TelegramBot.Reply(c, chatId, _ => ServerTelegramTexts.AlreadyAnswered);
            return;
        }
        if (DeviceRepository.Get(db, request.DeviceId) is not { IsRemoved: false } device)
        {
            TelegramBot.Reply(c, chatId, _ => ServerTelegramTexts.DeviceGone);
            return;
        }
        var reason = text.Length > RequestDecisionCheck.MaxCustomReasonLength ? text[..RequestDecisionCheck.MaxCustomReasonLength] : text;
        Decline(c, bot, ticket, request, device, null, reason, new CardTarget(ticket.ChatId ?? chatId, ticket.ChatMessageId ?? 0, null));
    }
}
