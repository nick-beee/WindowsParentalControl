using System.Globalization;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Services;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Core.ServerSync;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Service.ServerSync;

/// <summary>Shows the child the message of an answer of the parent (the same texts as the bot of the PC in Local Mode).</summary>
public interface IChildNotifier
{
    /// <summary>Shows the message in each session of the user that exists now. Returns the number of sessions.</summary>
    int Show(string userSid, string title, string body, bool isWarning);
}

/// <summary>The message box of the service in the sessions of the user (<c>WTSSendMessageW</c> through <see cref="NotificationManager"/>).</summary>
public sealed class SessionChildNotifier : IChildNotifier
{
    public int Show(string userSid, string title, string body, bool isWarning)
    {
        var count = 0;
        // An information message also goes to a disconnected session (child-overlay-notices, design D10); a warning does not.
        var sessions = isWarning
            ? SessionManager.GetActiveSessions().Where(s => string.Equals(s.Sid, userSid, StringComparison.OrdinalIgnoreCase))
            : SessionManager.GetSessionsForInfo(userSid);
        foreach (var session in sessions)
        {
            NotificationManager.SendMessage(session.SessionId, title, body, isWarning, timeoutSeconds: isWarning ? 15 : 20);
            count++;
        }
        return count;
    }
}

/// <summary>
/// The Telegram part of the sync in Server Mode (server-telegram, design D6, D7, D8, D14): it sends the waiting Parent
/// Alerts and Grace Requests to the server, applies the Request Decisions of a poll answer one time, and confirms them.
/// While the server does not name the feature <c>telegram</c>, the alerts and the requests wait. Nothing here changes a
/// limit: a Bonus Grant or a schedule change comes only in a signed Policy Revision.
/// </summary>
public sealed class ServerTelegramSync(Serilog.ILogger logger, IChildNotifier? notifier = null)
{
    public const int Batch = ParentAlertCheck.MaxBatch;

    private readonly IChildNotifier _notifier = notifier ?? new SessionChildNotifier();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);

    /// <summary>The request page calls it after it saved a request, so the request goes at once and not at the next round.</summary>
    public void Wake()
    {
        if (_wake.CurrentCount == 0)
            _wake.Release();
    }

    /// <summary>Waits for <see cref="Wake"/> or the time.</summary>
    public Task WaitAsync(TimeSpan time, CancellationToken cancellationToken) => _wake.WaitAsync(time, cancellationToken);

    /// <summary>One round of the outbox: the acks, the Grace Requests and the alerts. A failure ends the round; the next round tries again.</summary>
    public async Task SendPendingAsync(ServerDeviceClient client, CancellationToken cancellationToken)
    {
        await SendAcksAsync(client, cancellationToken);
        if (!ServerContact.HasTelegram)
            return; // an older server (design D14): the alerts and the requests wait
        if (await SendRequestsAsync(client, cancellationToken))
            await SendAlertsAsync(client, cancellationToken);
    }

    /// <summary>
    /// Only a refusal of the body itself (400, 422) is final. Each other status (a proxy during a restart: 403, 404, 413,
    /// 5xx; 401, 408, 429, 410) can pass, so the item waits for the next round and is not lost.
    /// </summary>
    private static bool IsFinalRefusal(int status) => status is 400 or 422;

    // ── Grace Requests (design D7) ──

    private async Task<bool> SendRequestsAsync(ServerDeviceClient client, CancellationToken cancellationToken)
    {
        foreach (var request in GraceRequestRepository.GetUnsentToServer(Batch))
        {
            var body = ToWire(request);
            if (body is null || body.Error is { } error)
            {
                logger.Warning("Grace Request {Id} cannot go to the server ({Error}); it is declined", request.Id, body?.Error ?? "no user");
                RefuseForGood(request);
                continue;
            }
            var answer = await client.SendGraceRequestAsync(body, cancellationToken);
            if (answer.Status == 200)
            {
                GraceRequestRepository.MarkSentToServer(request.Id);
                continue;
            }
            if (IsFinalRefusal(answer.Status))
            {
                logger.Warning("The server refused Grace Request {Id} with HTTP {Status}; it is declined", request.Id, answer.Status);
                RefuseForGood(request);
                continue;
            }
            logger.Information("Grace Request {Id} is not sent yet: HTTP {Status}", request.Id, answer.Status);
            return false;
        }
        return true;
    }

    /// <summary>
    /// A request that can never reach the parent: the PC marks it as declined with the default reason, so the child can
    /// send a new one. Fail closed: it never gives time.
    /// </summary>
    private static void RefuseForGood(GraceRequest request)
    {
        GraceRequestRepository.MarkSentToServer(request.Id);
        GraceRequestRepository.Resolve(request.Id, "DECLINED",
            SessionTexts.For(SettingsRepository.GetLanguagePreset())["decline_reason_default"]);
    }

    /// <summary>The wire form of a local request, or null if its user is gone.</summary>
    public static DeviceGraceRequest? ToWire(GraceRequest request)
    {
        if (UserRepository.GetById(request.UserId) is not { } user)
            return null;
        var schedule = string.Equals(request.RequestType, DeviceGraceRequest.KindScheduleChange, StringComparison.OrdinalIgnoreCase);
        var reason = request.Reason.Length > DeviceGraceRequest.MaxReasonLength ? request.Reason[..DeviceGraceRequest.MaxReasonLength] : request.Reason;
        return new DeviceGraceRequest(request.Id, user.Sid, user.Username,
            schedule ? DeviceGraceRequest.KindScheduleChange : DeviceGraceRequest.KindExtension,
            request.RequestedMinutes, request.Date,
            schedule ? request.TargetDate ?? request.Date : null,
            schedule ? TelegramWire.Time(request.RequestedStart ?? new TimeOnly(8, 0)) : null,
            schedule ? TelegramWire.Time(request.RequestedEnd ?? new TimeOnly(21, 0)) : null,
            reason, new DateTimeOffset(DateTime.SpecifyKind(request.CreatedAt, DateTimeKind.Local)));
    }

    // ── Parent Alerts (design D6) ──

    private async Task SendAlertsAsync(ServerDeviceClient client, CancellationToken cancellationToken)
    {
        var now = client.Clock.ServerNow ?? DateTimeOffset.UtcNow;
        var queued = ServerAlertQueue.ReadQueue(Batch);
        var send = new List<ParentAlert>();
        var rows = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in queued)
        {
            // An alert that waited 7 days goes away (design D6); a row that is no alert too.
            if (item.Alert is null || now - item.CreatedAt > ParentAlertCheck.MaxAge)
            {
                ServerAlertQueue.Delete(item.RowId);
                continue;
            }
            send.Add(item.Alert);
            rows[item.Alert.AlertId] = item.RowId;
        }
        if (send.Count > 0)
        {
            var done = await PostAsync(client, send, cancellationToken);
            if (done is null)
                return;
            foreach (var id in done)
            {
                if (rows.TryGetValue(id, out var rowId))
                    ServerAlertQueue.Delete(rowId);
            }
        }

        var texts = ServerAlertQueue.PeekTexts(Batch);
        if (texts.Count > 0 && await PostAsync(client, texts, cancellationToken) is { } sent)
            ServerAlertQueue.RemoveTexts(sent);
    }

    /// <summary>The ids that the server took or refused for good; null if it did not answer.</summary>
    private async Task<HashSet<string>?> PostAsync(ServerDeviceClient client, List<ParentAlert> alerts, CancellationToken cancellationToken)
    {
        var answer = await client.SendAlertsAsync(new ParentAlertBatch(alerts), cancellationToken);
        if (answer.Status == 200)
        {
            var result = PolicyJson.Deserialize<ParentAlertBatchResult>(answer.Body);
            return [.. result.Accepted, .. result.Refused];
        }
        if (IsFinalRefusal(answer.Status))
        {
            logger.Warning("The server refused {Count} Parent Alert(s) with HTTP {Status}; they are not sent again", alerts.Count, answer.Status);
            return alerts.Select(a => a.AlertId).ToHashSet(StringComparer.Ordinal);
        }
        logger.Information("{Count} Parent Alert(s) are not sent yet: HTTP {Status}", alerts.Count, answer.Status);
        return null;
    }

    // ── Request Decisions (design D8) ──

    private async Task SendAcksAsync(ServerDeviceClient client, CancellationToken cancellationToken)
    {
        foreach (var id in ServerDecisionRepository.UnackedIds())
        {
            if (!await AckAsync(client, id, cancellationToken))
                return;
        }
    }

    private async Task<bool> AckAsync(ServerDeviceClient client, string decisionId, CancellationToken cancellationToken)
    {
        var answer = await client.AckDecisionAsync(decisionId, cancellationToken);
        if (answer.Status is >= 200 and < 300 || IsFinalRefusal(answer.Status))
        {
            ServerDecisionRepository.MarkAckSent(decisionId);
            return true;
        }
        return false;
    }

    /// <summary>
    /// The decisions of one poll answer, after its revision applied (spec server-mode "Request Decisions apply one time").
    /// A decision with a bad signature, for another device or with a bad shape is refused, and its request stays pending.
    /// </summary>
    public async Task ApplyDecisionsAsync(ServerDeviceClient client, ServerLink link, IReadOnlyList<SignedDocument> decisions,
        ServerSyncReporter reporter, CancellationToken cancellationToken)
    {
        foreach (var signed in decisions)
        {
            if (signed is null)
                continue;
            var check = RequestDecisionCheck.Check(signed.Document, signed.Signature, link.ServerKey, link.DeviceId, client.Clock.ServerNow);
            if (!check.IsValid)
            {
                reporter.Report("decision_" + check.Refusal, check.Detail ?? "The Request Decision is not valid.");
                continue;
            }
            if (Apply(check.Decision!, client.Clock.ServerNow ?? DateTimeOffset.UtcNow))
            {
                try { await AckAsync(client, check.Decision!.DecisionId, cancellationToken); }
                catch (Exception ex) when (ex is HttpRequestException or TimeoutException)
                {
                    logger.Information("The ack of decision {Id} waits for the next round: {Error}", check.Decision!.DecisionId, ex.Message);
                }
            }
        }
    }

    /// <summary>Applies one checked decision. Returns false if it waits for its revision (no ack then).</summary>
    public bool Apply(RequestDecision decision, DateTimeOffset serverNow)
    {
        var applied = ServerLinkRepository.Get()?.AppliedRevision ?? 0;
        var local = decision.LocalRequestId is > 0 and <= int.MaxValue ? GraceRequestRepository.GetById((int)decision.LocalRequestId) : null;
        var plan = RequestDecisionPlan.For(decision, applied, ServerDecisionRepository.Exists(decision.DecisionId), local?.Status,
            local?.Date, ControlTime.Current.Today);
        switch (plan.Step)
        {
            case RequestDecisionStep.WaitForRevision:
                logger.Information("Request Decision {Id} waits for revision {Revision} (applied {Applied})", decision.DecisionId, decision.MinRevision, applied);
                return false;
            case RequestDecisionStep.AckOnly:
                return true;
            case RequestDecisionStep.RecordAndAck:
                ServerDecisionRepository.RecordAndResolve(decision.DecisionId, (int)Math.Clamp(decision.LocalRequestId, 0, int.MaxValue), decision.Kind,
                    serverNow, null, null);
                return true;
        }

        var texts = SessionTexts.For(SettingsRepository.GetLanguagePreset());
        var reason = decision.IsApproval ? null : DeclineReason(texts, decision);
        if (!ServerDecisionRepository.RecordAndResolve(decision.DecisionId, local!.Id, decision.Kind, serverNow, plan.ResolveStatus, reason))
            return true; // another path resolved it in the meantime: no message
        var user = UserRepository.GetById(local.UserId);
        if (user is not null)
            StorageHealth.Shared.TryWrite(() => EventRepository.LogEvent(user.Sid, decision.IsApproval ? EventType.LOGIN : EventType.LOGIN_DENIED,
                $"Grace request #{local.Id} {decision.Kind} by the parent through the Policy Server"), "decision event", logger);
        if (plan.ShowChildMessage && user is not null)
        {
            var (title, body, warning) = Message(texts, decision, reason);
            // bedtime-extension, design D7: an approval with a later end gives one message with both values; an approved
            // exception names its end itself. Either way the tick does not show the end again.
            if (decision.Kind == RequestDecisionKinds.ApprovedMinutes && TakeLaterEnd(user.Id) is { } laterEnd)
                (title, body) = TodayNotices.BonusMessage(texts, decision.Minutes ?? 0, laterEnd);
            else if (decision.Kind is RequestDecisionKinds.ApprovedException or RequestDecisionKinds.ApprovedWeekly)
                TakeLaterEnd(user.Id);
            _notifier.Show(user.Sid, title, body, warning);
        }
        logger.Information("Request Decision {Id} ({Kind}) applied to request {Request}", decision.DecisionId, decision.Kind, local.Id);
        return true;
    }

    private TimeOnly? TakeLaterEnd(int userId)
    {
        try { return TodayNotices.Take(userId); }
        catch (Exception ex)
        {
            logger.Warning(ex, "The later end of today of user {UserId} could not be read", userId);
            return null;
        }
    }

    /// <summary>The reason of a decline in the Language Preset of the PC: a preset text, the custom text of the parent as it is, or the default.</summary>
    public static string DeclineReason(TextSet texts, RequestDecision decision) =>
        decision.CustomReason is { Length: > 0 } custom ? custom
        : decision.PresetReason is >= 1 and <= 4 ? texts[$"decline_reason_{decision.PresetReason.Value.ToString(CultureInfo.InvariantCulture)}"]
        : texts["decline_reason_default"];

    /// <summary>The message of the child, as the answer of the bot of the PC in Local Mode.</summary>
    public static (string Title, string Body, bool Warning) Message(TextSet texts, RequestDecision decision, string? reason) => decision.Kind switch
    {
        RequestDecisionKinds.ApprovedMinutes => (texts["bonus_title"], texts.Format("bonus_body", ("minutes", decision.Minutes ?? 0)), false),
        RequestDecisionKinds.ApprovedException => (texts["exception_title"], texts.Format("exception_body",
            ("date", SessionTexts.FormatDate(texts, decision.Date!.Value)), ("minutes", decision.Minutes ?? 0),
            ("start", TelegramWire.Time(decision.Start!.Value)), ("end", TelegramWire.Time(decision.End!.Value))), false),
        RequestDecisionKinds.ApprovedWeekly => (texts["weekly_title"], texts.Format("weekly_body",
            ("day", SessionTexts.DayName(texts, decision.DayOfWeek!.Value)), ("minutes", decision.Minutes ?? 0),
            ("start", TelegramWire.Time(decision.Start!.Value)), ("end", TelegramWire.Time(decision.End!.Value))), false),
        _ => (texts["declined_title"], texts.Format("declined_with_reason", ("reason", reason ?? texts["decline_reason_default"])), true),
    };
}
