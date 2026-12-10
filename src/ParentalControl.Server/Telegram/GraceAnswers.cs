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
    /// The ends of a card for minutes of today (change <c>bonus-moves-today-end</c>, design D3): today's end when the card
    /// was made and the Fitting End of each approval option whose time does not fit. The ends are a preview; a tap
    /// computes the Fitting End again (design D2). The ticket keeps the marker <c>e&lt;HHmm&gt;</c> with today's end, so
    /// each edit of the card keeps its line; the marker is not a button.
    /// </summary>
    public sealed record CardEnds(TimeOnly TodayEnd, IReadOnlyDictionary<int, TimeOnly> FitEnds)
    {
        public string Marker => MarkerOf(TodayEnd);
    }

    /// <summary>The prefix of the marker with today's end in the options of a ticket.</summary>
    public const char MarkerPrefix = 'e';

    /// <summary>The prefix of the extra choice of a card of change <c>bedtime-extension</c> (an old card, design D4).</summary>
    public const char OldExtraPrefix = 'x';

    private static string MarkerOf(TimeOnly end) => MarkerPrefix + TodayEnd.Compact(end);

    /// <summary>The time of an option or a marker with <paramref name="prefix"/> ("x2015", "e2000"), or null.</summary>
    public static TimeOnly? TimeOf(string option, char prefix) =>
        option.Length == 5 && option[0] == prefix ? TodayEnd.Parse(option[1..]) : null;

    /// <summary>
    /// The ends of a new card, or null: only a request for minutes of today with at least one option whose Fitting End is
    /// later than today's end (design D3).
    /// </summary>
    public static CardEnds? Ends(DbSession db, DeviceRow device, GraceRow request, DateTimeOffset nowUtc)
    {
        if (request.Kind == DeviceGraceRequest.KindScheduleChange || request.Minutes <= 0 || device.IsRemoved)
            return null;
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(nowUtc);
        if (request.Date != today || PolicyRepository.GetUserBySid(db, device.DeviceId, request.Sid) is not { Removed: false } user)
            return null;
        if (ServerToday.Current(db, user.Id, today) is not { } current)
            return null;
        var now = ServerToday.TimeOfDay(device, nowUtc);
        var ends = new Dictionary<int, TimeOnly>();
        foreach (var minutes in ParentTelegramTexts.ApproveMinuteOptions(request.Minutes))
        {
            if (ServerToday.FitEnd(db, device.DeviceId, user, today, now, minutes) is { } fit)
                ends[minutes] = fit;
        }
        return ends.Count > 0 ? new CardEnds(current.End, ends) : null;
    }

    /// <summary>Today's end of the line of a card, from the marker of its ticket, or null.</summary>
    private static TimeOnly? LineEnd(TicketRow ticket) =>
        ticket.Options.Select(o => TimeOf(o, MarkerPrefix)).FirstOrDefault(t => t is not null);

    /// <summary>The options of a new card.</summary>
    public static List<string> Options(GraceRow request, CardEnds? ends = null)
    {
        if (request.Kind == DeviceGraceRequest.KindScheduleChange)
            return [ApproveDay, ApproveWeek, DeclineMenu];
        var options = ParentTelegramTexts.ApproveMinuteOptions(request.Minutes).Select(MinutesOption).ToList();
        if (ends is not null)
            options.Add(ends.Marker);
        options.Add(DeclineMenu);
        return options;
    }

    /// <summary>The text of the card: the device, the request and the reason of the child, escaped; the line about today's end.</summary>
    public static string Card(TelegramMarkup m, DeviceRow device, GraceRow request, TimeOnly? lineEnd = null)
    {
        var created = TimeZoneInfo.ConvertTime(request.CreatedAt, DeviceClock.ZoneOf(device.ControlTimeZone).Zone).DateTime;
        var body = request.Kind == DeviceGraceRequest.KindScheduleChange
            ? ParentTelegramTexts.GraceRequestScheduleChange(request.Username, request.TargetDate ?? request.Date, request.Minutes,
                request.RequestedStart ?? "", request.RequestedEnd ?? "", request.Reason, created, m)
            : ParentTelegramTexts.GraceRequestExtension(request.Username, request.Minutes, request.Reason, created, m);
        var line = lineEnd is { } end ? "\n" + TodayTelegramTexts.CardLine(end) : "";
        return ParentTelegramTexts.DeviceHeader(device.Name, m) + "\n" + body + line;
    }

    /// <summary>The card of a ticket, with the line of its marker.</summary>
    private static string Card(TelegramMarkup m, DeviceRow device, GraceRow request, TicketRow ticket) =>
        Card(m, device, request, LineEnd(ticket));

    /// <summary>The keyboard of a new card: the buttons of the PC bot, with the end on each approval that moves it.</summary>
    public static JsonObject CardKeyboard(long ticketId, GraceRow request, CardEnds? ends = null)
    {
        if (request.Kind == DeviceGraceRequest.KindScheduleChange)
            return Keyboard.Rows(ticketId,
            [
                [(ParentTelegramTexts.ApproveDayButton, ApproveDay)],
                [(ParentTelegramTexts.ApproveWeeklyButton, ApproveWeek)],
                [(ParentTelegramTexts.DeclineButton, DeclineMenu)],
            ]);
        var approvals = ParentTelegramTexts.ApproveMinuteOptions(request.Minutes)
            .Select(v => (TodayTelegramTexts.ApproveButton(v, ends?.FitEnds.TryGetValue(v, out var end) == true ? end : null), MinutesOption(v)))
            .ToList();
        var rows = TodayTelegramTexts.CardRows(approvals, (ParentTelegramTexts.DeclineButton, DeclineMenu), ends is not null);
        return Keyboard.Rows(ticketId, rows.Select(r => r.AsEnumerable()));
    }

    private static JsonObject DeclineKeyboard(long ticketId) => Keyboard.Rows(ticketId,
        ParentTelegramTexts.DeclinePresets.Select(p => new[] { (p.Label, PresetOption(p.Number)) })
            .Append([(ParentTelegramTexts.DeclineCustomButton, DeclineCustom)])
            .Append([(ParentTelegramTexts.DeclineWithoutReasonButton, PresetOption(0))]));

    private static bool IsAllowed(TicketRow ticket, string option)
    {
        // The marker of today's end is data of the card, not a button.
        if (TimeOf(option, MarkerPrefix) is not null)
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
            ApproveMinutes(c, bot, ticket, request, device, minutes, target);
            return;
        }
        if (TimeOf(tap.Option, OldExtraPrefix) is not null)
        {
            // The extra row of a card from before the update: an approval of the requested minutes (design D4).
            ApproveMinutes(c, bot, ticket, request, device, request.Minutes, target);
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

    /// <summary>
    /// An approval of minutes: the Bonus Grant and, for a request of today whose time does not fit, today's end at the
    /// Fitting End of the tap (change <c>bonus-moves-today-end</c>, design D1, D2), one revision and the decision.
    /// </summary>
    private static void ApproveMinutes(TelegramBot.UpdateContext c, TelegramBot bot, TicketRow ticket, GraceRow request, DeviceRow device,
        int minutes, CardTarget target)
    {
        if (PolicyRepository.GetUserBySid(c.Db, device.DeviceId, request.Sid) is not { Removed: false } user)
        {
            Answer(c, target, ServerTelegramTexts.UserGone);
            return;
        }
        TimeOnly? movedEnd = null;
        var committed = Commit(c, bot, ticket, request, device, target, db =>
        {
            var (grantId, moved) = ServerToday.Grant(db, device, user, request.Date, minutes, c.Now);
            movedEnd = moved;
            return (RequestDecisionKinds.ApprovedMinutes, minutes, request.Date, null, null, null,
                $"+{minutes} min for {PolicyRepository.Date(request.Date)} ({grantId})" + (moved is { } end ? $", end {TodayEnd.Text(end)}" : ""));
        });
        if (!committed)
            return;
        var offline = IsOffline(device, c.Now);
        var local = Local(device, c.Now);
        Answer(c, target, movedEnd is { } shown ? TodayTelegramTexts.ApprovedUntilShort(minutes, shown) : $"+{minutes} Min. erlaubt!");
        c.Actions.Add(new EditAction(target.ChatId, target.MessageId,
            m => Card(m, device, request, ticket) + "\n\n"
                 + (movedEnd is { } e ? TodayTelegramTexts.ApprovedUntil(minutes, e, local) : ServerTelegramTexts.ApprovedMinutes(minutes, local))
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
