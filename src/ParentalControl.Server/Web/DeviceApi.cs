using System.Globalization;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;
using ParentalControl.Server.Security;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Web;

/// <summary>
/// The routes of the PCs (design D4, D7, D12, D14, D18): the Pairing, the long poll, the usage upload, the results of
/// the Server Commands and the unpair. server-telegram removed the Device Policy Edits (<c>/api/device/edits</c> answers
/// 404): the bot of the server writes a schedule change itself. The routes of the bot are in <see cref="TelegramDeviceApi"/>. Each route except <c>POST /api/pair</c> needs the
/// device signature (<see cref="DeviceAuthFilter"/>). The bodies are the records of <c>DeviceProtocol.cs</c>, read and
/// written with <see cref="PolicyJson"/>, so the PC and the server have one contract.
/// </summary>
/// <remarks>
/// The status codes:
/// <list type="bullet">
/// <item>Each signed route: 401 for a missing or bad signature, a time out of range or a replayed nonce; 410 for a removed device.</item>
/// <item><c>POST /api/pair</c>: 200 <see cref="PairResponse"/>; 400 for a body or a policy that is not valid; 403 for a wrong,
/// expired or used code; 429 after 20 wrong codes in one hour.</item>
/// <item><c>GET /api/device/poll?after=</c>: 200 <see cref="PollResponse"/>; 204 after the hold; 400 without a valid <c>after</c>.</item>
/// <item><c>POST /api/device/usage</c>: 200 <see cref="UsageUploadResult"/>; 400 for a body that is not valid.</item>
/// <item><c>POST /api/device/commands/{id}/result</c>: 200; 400 for an unknown result; 404 for a command of another device.</item>
/// <item><c>DELETE /api/device</c> and <c>DELETE /api/pair/{deviceId}</c>: 200; 403 if the path names another device.</item>
/// </list>
/// </remarks>
public static class DeviceApi
{
    public const string CommandResultPattern = "/commands/{commandId}/result";

    public static void Map(ServerRouteGroups groups)
    {
        groups.Pair.MapPost("", PairAsync);
        groups.Pair.MapDelete("/{deviceId}", RemoveSelf).RequireDeviceSignature();

        groups.Device.MapGet("/poll", PollAsync);
        groups.Device.MapPost("/usage", Usage);
        groups.Device.MapPost(CommandResultPattern, CommandResult);
        groups.Device.MapDelete("", RemoveSelf);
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

    // ── POST /api/pair (not signed: the Pairing Code authorizes it) ──

    private static async Task<IResult> PairAsync(HttpContext ctx, PairingService pairing, ILogger<PairingService> logger)
    {
        var body = await DeviceAuthFilter.ReadLimitedBodyAsync(ctx);
        if (body is null)
            return Results.Json(new { error = "tooLarge", message = ServerTexts.DeviceBodyTooLarge }, statusCode: StatusCodes.Status413PayloadTooLarge);
        if (!TryParse<PairRequest>(body, out var request, out var error))
            return Invalid(error);

        PairResult result;
        try
        {
            result = pairing.Pair(request, ServerAdminAccess.SourceOf(ctx.Connection.RemoteIpAddress));
        }
        catch (Exception ex) when (ex is NullReferenceException or ArgumentException or InvalidOperationException or FormatException)
        {
            // A value that the checks above missed: the request is not valid, and the transaction rolled back.
            logger.LogWarning(ex, "Pairing request refused: a value is not valid");
            return Invalid("A value of the request is not valid.");
        }
        return result.Outcome switch
        {
            PairOutcome.Paired => Protocol(result.Response!),
            PairOutcome.CodeRefused => Results.Json(new { error = "code", message = PairingService.Message(result) }, statusCode: StatusCodes.Status403Forbidden),
            PairOutcome.TooManyTries => Results.Json(new { error = "tooManyTries", message = PairingService.Message(result) }, statusCode: StatusCodes.Status429TooManyRequests),
            _ => Results.Json(new { error = "invalid", message = PairingService.Message(result) }, statusCode: StatusCodes.Status400BadRequest),
        };
    }

    // ── GET /api/device/poll?after=<rev> ──

    private static async Task<IResult> PollAsync(HttpContext ctx, ServerDatabase database, DeviceSignals signals, TimeProvider time,
        IHostApplicationLifetime lifetime, ServerSigningKey key, ILoggerFactory loggers)
    {
        var device = DeviceAuthFilter.Device(ctx);
        if (!long.TryParse(ctx.Request.Query["after"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var reported))
            return Invalid("The query 'after' must be the applied revision number.");

        // The PC names its applied revision. A value above the newest revision of the device is not possible for a
        // PC of this server, so it is clamped: a stored value never makes the next revision number overflow.
        // The policy features of the PC (ADR 0017, decision 2): the query is part of the signed target, so the list is the
        // statement of this device. A poll without the parameter clears them (an older or a downgraded PC).
        var features = PolicyFeatures.ParseReported(ctx.Request.Query[PolicyFeatures.QueryParameter].ToString());
        var after = database.Write(db =>
        {
            var clamped = Math.Clamp(reported, 0, DeviceRepository.NewestRevision(db, device.DeviceId));
            DeviceRepository.SetAppliedRevision(db, device.DeviceId, clamped);
            DeviceRepository.SetPolicyFeatures(db, device.DeviceId, features);
            // category-allow-deny: the PC was updated or downgraded, so it needs the same policy in its other shape.
            if (RevisionBuilder.HasOtherShape(db, device.DeviceId))
            {
                try
                {
                    RevisionBuilder.BuildAndStore(db, key, device.DeviceId, time.GetUtcNow());
                }
                catch (PolicyRefusedException ex)
                {
                    // The PC keeps its applied policy; the next poll tries again.
                    loggers.CreateLogger(typeof(DeviceApi)).LogWarning("No revision in the new shape for device {DeviceId}: {Reason}", device.DeviceId, ex.Message);
                }
            }
            return clamped;
        });

        var deadline = time.GetUtcNow() + DeviceRoutes.PollHold;
        var poll = signals.BeginPoll(device.DeviceId);
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, lifetime.ApplicationStopping, poll.Token);
            while (true)
            {
                // Take the signal before the read: a change that commits after the read still ends the wait.
                var signal = signals.Next(device.DeviceId);
                var now = time.GetUtcNow();
                var holdEnded = now >= deadline;
                if (stop.IsCancellationRequested)
                    return Results.StatusCode(DeviceRoutes.NothingNewStatus);
                var answer = database.Write(db =>
                {
                    if (DeviceRepository.Get(db, device.DeviceId) is not { IsRemoved: false })
                        return null;
                    var revision = RevisionBuilder.NewestAfter(db, device.DeviceId, after);
                    var again = CommandService.Redeliverable(db, device.DeviceId, now);
                    var openDecisions = RequestDecisions.HasOpen(db, device.DeviceId, now);
                    // Only a revision, a new command or a new Request Decision ends the hold early. The commands without
                    // a result and the decisions without an ack go with each answer, also at the end of the hold, so
                    // they are sent again at most once per hold (server-telegram, design D8).
                    if (revision is null && !CommandService.HasWaiting(db, device.DeviceId, now)
                        && !RequestDecisions.HasUndelivered(db, device.DeviceId, now)
                        && !(holdEnded && (again.Count > 0 || openDecisions)))
                        return new PollResponse(null, []);
                    return new PollResponse(revision, again.Concat(CommandService.TakeWaiting(db, device.DeviceId, now)).ToList(),
                        RequestDecisions.TakeOpen(db, device.DeviceId, now), Hosting.ServerDateExtensions.ServerFeatureList);
                });
                if (answer is null)
                    return Results.Json(new { error = "removed", message = ServerTexts.DeviceRemoved }, statusCode: DeviceRoutes.RemovedStatus);
                if (answer.Revision is not null || answer.Commands.Count > 0 || answer.Decisions is { Count: > 0 })
                    return Protocol(answer);
                if (holdEnded)
                    return Results.StatusCode(DeviceRoutes.NothingNewStatus);

                try
                {
                    await signals.WaitAsync(signal, deadline - now, time, stop.Token);
                }
                catch (OperationCanceledException)
                {
                    return Results.StatusCode(DeviceRoutes.NothingNewStatus);
                }
            }
        }
        finally
        {
            signals.EndPoll(device.DeviceId, poll);
        }
    }

    // ── POST /api/device/usage ──

    private static IResult Usage(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var device = DeviceAuthFilter.Device(ctx);
        if (!TryParse<UsageUpload>(DeviceAuthFilter.Body(ctx), out var upload, out var error))
            return Invalid(error);
        if (UsageUploadCheck.Error(upload) is { } invalid)
            return Invalid(invalid);

        var now = time.GetUtcNow();
        var confirmed = database.Write(db =>
        {
            DeviceRepository.SetControlTimeZone(db, device.DeviceId, upload.ControlTimeZone);
            foreach (var day in upload.Days)
                UsageRepository.Replace(db, device.DeviceId, day, now);
            // The latest day of this upload: the PC sends each day from its confirmed day on, so each earlier day is
            // stored. An empty upload confirms today in the Control Time Zone.
            return upload.Days.Count > 0
                ? upload.Days.Max(d => d.Date)
                : DeviceClock.ZoneOf(DeviceRepository.Get(db, device.DeviceId)!.ControlTimeZone).Today(now);
        });
        return Protocol(new UsageUploadResult(confirmed));
    }

    // ── POST /api/device/commands/{commandId}/result ──

    private static IResult CommandResult(HttpContext ctx, string commandId, CommandService commands)
    {
        var device = DeviceAuthFilter.Device(ctx);
        if (!TryParse<ServerCommandResult>(DeviceAuthFilter.Body(ctx), out var result, out var error))
            return Invalid(error);
        if (!result.IsKnownResult)
            return Results.Json(new { error = "result", message = ServerTexts.InvalidResult }, statusCode: StatusCodes.Status400BadRequest);
        return commands.StoreResult(device.DeviceId, commandId, result) switch
        {
            CommandResultOutcome.NotFound => Results.Json(new { error = "notFound", message = ServerTexts.CommandNotFound }, statusCode: StatusCodes.Status404NotFound),
            CommandResultOutcome.AlreadyStored => Results.Json(new { stored = false }),
            _ => Results.Json(new { stored = true }),
        };
    }

    // ── DELETE /api/device and DELETE /api/pair/{deviceId} ──

    private static IResult RemoveSelf(HttpContext ctx, ServerDatabase database, DeviceSignals signals, TimeProvider time)
    {
        var device = DeviceAuthFilter.Device(ctx);
        // The path of the "Cancel" names the device; it must be the signed one, so a PC never removes another PC.
        if (ctx.Request.RouteValues.TryGetValue("deviceId", out var pathId) && !string.Equals(pathId as string, device.DeviceId, StringComparison.Ordinal))
            return Results.Json(new { error = "otherDevice", message = ServerTexts.PairingOtherDevice }, statusCode: StatusCodes.Status403Forbidden);

        var now = time.GetUtcNow();
        database.Write(db =>
        {
            DeviceRepository.Remove(db, device.DeviceId, now);
            AuditLog.Write(db, now, "device:" + device.DeviceId, ctx.Request.Path.StartsWithSegments(DeviceRoutes.Pair) ? "device.pair_cancel" : "device.unpair",
                device.DeviceId);
        });
        signals.Wake(device.DeviceId);
        return Results.Json(new { removed = true });
    }
}
