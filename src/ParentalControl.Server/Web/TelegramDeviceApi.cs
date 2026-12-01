using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Web;

/// <summary>
/// The device routes of server-telegram (design D6, D7, D8, D11). Each needs the device signature. A device can send
/// alerts and requests and offer a token, but it cannot set the bot, bind a chat, approve a request or send a command
/// (design D13).
/// <list type="bullet">
/// <item><c>POST /api/device/alerts</c>: 200 <see cref="ParentAlertBatchResult"/>; 400 for bad JSON or more than 20 alerts.</item>
/// <item><c>POST /api/device/grace-requests</c>: 200 <see cref="DeviceGraceRequestResult"/>; 400 for a bad shape.</item>
/// <item><c>POST /api/device/decisions/{id}/ack</c>: 200; 404 for a decision of another device.</item>
/// <item><c>POST /api/device/telegram-offer</c>: 200 <see cref="TelegramBotOfferResult"/>; 503 if Telegram does not answer.</item>
/// </list>
/// </summary>
public static class TelegramDeviceApi
{
    /// <summary>A bot offer stays this long without the confirmation of the parent (design D11).</summary>
    public static readonly TimeSpan OfferLifetime = TimeSpan.FromHours(24);

    public static void Map(ServerRouteGroups groups)
    {
        groups.Device.MapPost("/alerts", Alerts);
        groups.Device.MapPost("/grace-requests", GraceRequest);
        groups.Device.MapPost("/decisions/{decisionId}/ack", Ack);
        groups.Device.MapPost("/telegram-offer", OfferAsync);
    }

    private static IResult Protocol<T>(T value) => Results.Bytes(PolicyJson.Serialize(value), "application/json");

    private static IResult Invalid(string detail) =>
        Results.Json(new { error = "invalid", message = ServerTexts.InvalidBody, detail }, statusCode: StatusCodes.Status400BadRequest);

    private static bool TryParse<T>(byte[] body, out T value, out string error)
    {
        try
        {
            value = PolicyJson.Deserialize<T>(body);
            error = "";
            return true;
        }
        catch (JsonException ex)
        {
            value = default!;
            error = ex.Message;
            return false;
        }
    }

    // ── POST /api/device/alerts (design D6) ──

    private static IResult Alerts(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var device = DeviceAuthFilter.Device(ctx);
        if (!TryParse<ParentAlertBatch>(DeviceAuthFilter.Body(ctx), out var batch, out var error))
            return Invalid(error);
        if (batch.Alerts is null || batch.Alerts.Count > ParentAlertCheck.MaxBatch || batch.Alerts.Any(a => a is null || a.Payload is null))
            return Invalid($"A batch has 0 to {ParentAlertCheck.MaxBatch} alerts.");

        var now = time.GetUtcNow();
        var hour = ParentAlerts.Hour(now);
        var result = database.Write(db =>
        {
            var accepted = new List<string>();
            var refused = new List<string>();
            foreach (var alert in batch.Alerts)
            {
                if (ParentAlertCheck.IsAlertId(alert.AlertId) && ParentAlerts.Exists(db, device.DeviceId, alert.AlertId))
                {
                    // A second send after a lost answer: the server sends it one time only, and it does not count.
                    accepted.Add(alert.AlertId);
                    continue;
                }
                if (ParentAlertCheck.Error(alert) is not null)
                {
                    refused.Add(alert.AlertId ?? "");
                    continue;
                }

                db.Execute(
                    """
                    INSERT INTO alert_rate (device_id, hour_utc, count) VALUES ($device, $hour, 1)
                    ON CONFLICT (device_id, hour_utc) DO UPDATE SET count = count + 1
                    """,
                    ("$device", device.DeviceId), ("$hour", hour));
                var count = db.ScalarLong("SELECT count FROM alert_rate WHERE device_id = $device AND hour_utc = $hour",
                    ("$device", device.DeviceId), ("$hour", hour)) ?? 0;
                var dropped = count > ParentAlertCheck.MaxPerHour;
                ParentAlerts.Insert(db, device.DeviceId, alert.AlertId, alert.Kind, alert.Payload, alert.EventTime, now, dropped);
                accepted.Add(alert.AlertId);
                if (dropped)
                {
                    // One German notice per device and hour; the PC gets the id as accepted, so it does not send it again.
                    if (db.Execute("UPDATE alert_rate SET notice_sent = 1 WHERE device_id = $device AND hour_utc = $hour AND notice_sent = 0",
                            ("$device", device.DeviceId), ("$hour", hour)) > 0)
                    {
                        ParentAlerts.Insert(db, device.DeviceId, "cap:" + hour, ParentAlerts.KindCapNotice, new ParentAlertPayload(), now, now, false);
                        AuditLog.Write(db, now, "device:" + device.DeviceId, "alerts.capped", device.DeviceId, hour);
                    }
                    continue;
                }
                if (alert.Kind == ParentAlertKinds.BreakStarted)
                {
                    db.Execute(
                        """
                        INSERT OR IGNORE INTO break_notices (device_id, sid, username, started_utc, ends_utc)
                        VALUES ($device, $sid, $user, $start, $end)
                        """,
                        ("$device", device.DeviceId), ("$sid", alert.Payload.Sid), ("$user", alert.Payload.Username ?? ""),
                        ("$start", DbSession.Time(alert.Payload.BreakStartedUtc!.Value)), ("$end", DbSession.Time(alert.Payload.BreakEndsUtc!.Value)));
                }
            }
            return new ParentAlertBatchResult(accepted, refused);
        });
        return Protocol(result);
    }

    // ── POST /api/device/grace-requests (design D7) ──

    private static IResult GraceRequest(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var device = DeviceAuthFilter.Device(ctx);
        if (!TryParse<DeviceGraceRequest>(DeviceAuthFilter.Body(ctx), out var request, out var error))
            return Invalid(error);
        if (request.Error is { } shape)
            return Invalid(shape);
        var now = time.GetUtcNow();
        database.Write(db =>
        {
            if (GraceRequests.Insert(db, device.DeviceId, request, now))
                AuditLog.Write(db, now, "device:" + device.DeviceId, "grace_request", device.DeviceId, $"request {request.LocalId} {request.Kind}");
        });
        return Protocol(new DeviceGraceRequestResult(true));
    }

    // ── POST /api/device/decisions/{id}/ack (design D8) ──

    private static IResult Ack(HttpContext ctx, string decisionId, ServerDatabase database, TimeProvider time)
    {
        var device = DeviceAuthFilter.Device(ctx);
        var found = database.Write(db => RequestDecisions.Ack(db, device.DeviceId, decisionId, time.GetUtcNow()));
        return found
            ? Results.Json(new { acked = true })
            : Results.Json(new { error = "notFound", message = ServerTexts.DecisionNotFound }, statusCode: StatusCodes.Status404NotFound);
    }

    // ── POST /api/device/telegram-offer (design D11) ──

    private static async Task<IResult> OfferAsync(HttpContext ctx, ServerDatabase database, TelegramApi api, TimeProvider time)
    {
        var device = DeviceAuthFilter.Device(ctx);
        if (!TryParse<TelegramBotOffer>(DeviceAuthFilter.Body(ctx), out var offer, out _))
            return Invalid("The body is not a bot offer.");
        var token = offer.BotToken?.Trim();
        if (!TelegramRedaction.IsTokenShape(token))
            return Protocol(new TelegramBotOfferResult(false, TelegramBotOfferResult.ReasonTokenRefused));

        var refusal = database.Read(db =>
            TelegramStore.Bot(db).HasToken ? TelegramBotOfferResult.ReasonServerHasBot
            : TelegramStore.OpenOffer(db, time.GetUtcNow()) is not null ? TelegramBotOfferResult.ReasonOfferOpen
            : null);
        if (refusal is not null)
            return Protocol(new TelegramBotOfferResult(false, refusal));

        var me = await api.GetMeAsync(token!, ctx.RequestAborted);
        if (me.Failure is TelegramFailure.Network or TelegramFailure.Busy)
            return Results.Json(new { error = "telegram", message = ServerTelegramTexts.TelegramUnreachable }, statusCode: StatusCodes.Status503ServiceUnavailable);
        if (!me.Ok || me.Result?["id"]?.GetValue<long>() is not { } botId)
            return Protocol(new TelegramBotOfferResult(false, TelegramBotOfferResult.ReasonTokenRefused));
        var username = Domain.Messages.ParentTelegramTexts.Limit(me.Result?["username"]?.GetValue<string>() ?? "", 64);

        var now = time.GetUtcNow();
        var outcome = database.Write(db =>
        {
            // The checks again in the transaction: a token or an offer could come in during getMe.
            if (TelegramStore.Bot(db).HasToken)
                return TelegramBotOfferResult.ReasonServerHasBot;
            if (TelegramStore.OpenOffer(db, now) is not null)
                return TelegramBotOfferResult.ReasonOfferOpen;
            TelegramStore.InsertOffer(db, device.DeviceId, token!, botId, username, now, now + OfferLifetime);
            AuditLog.Write(db, now, "device:" + device.DeviceId, "telegram.offer", device.DeviceId, "@" + username);
            return null;
        });
        return Protocol(new TelegramBotOfferResult(outcome is null, outcome));
    }
}
