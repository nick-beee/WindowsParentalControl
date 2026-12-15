using System.Globalization;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;
using ParentalControl.Server.Security;

namespace ParentalControl.Server.Web;

/// <summary>
/// The admin routes of the server for the devices (design D7, D14, D16, D18; spec "Device list", "One-time Pairing
/// Codes", "Server Commands from the web admin", "Usage summaries are shown as text"):
/// <list type="bullet">
/// <item><c>GET /api/admin/devices</c>: the device list.</item>
/// <item><c>POST /api/admin/pairing-codes</c>: "PC hinzufügen", a new Pairing Code with the two fingerprints.</item>
/// <item><c>GET</c> and <c>DELETE /api/admin/devices/{deviceId}</c>: one device, and its removal.</item>
/// <item><c>GET</c> and <c>POST /api/admin/devices/{deviceId}/commands</c>: the Server Commands and their states.</item>
/// <item><c>GET /api/admin/devices/{deviceId}/usage?from=&amp;to=</c>: the day summaries.</item>
/// </list>
/// </summary>
public static class AdminDevicesApi
{
    public const string PairingCodes = "/pairing-codes";
    public const int MaxUsageDays = 92;
    public const int CommandListLimit = 50;

    public static void Map(ServerRouteGroups groups)
    {
        groups.Admin.MapGet("/devices", List);
        groups.Admin.MapPost(PairingCodes, CreatePairingCode);

        groups.AdminDevice.MapGet("", Get);
        groups.AdminDevice.MapDelete("", Remove);
        groups.AdminDevice.MapGet("/commands", Commands);
        groups.AdminDevice.MapPost("/commands", SendCommandAsync);
        groups.AdminDevice.MapGet("/usage", Usage);
    }

    /// <summary>A PC that has not taken a revision this long after the server made it counts as behind.</summary>
    public static readonly TimeSpan BehindAfter = TimeSpan.FromMinutes(2);

    /// <summary>One item of the device list.</summary>
    private static object Item(DbSession db, DeviceRow device, DateTimeOffset nowUtc)
    {
        var zone = DeviceClock.ZoneOf(device.ControlTimeZone);
        // True if the applied revision that the PC reported is older than a revision of more than 2 minutes ago: the PC
        // is offline, or it refused the revision (for example a block on a protected program of that PC).
        var behindSince = device.IsRemoved ? null : DeviceRepository.FirstRevisionAfter(db, device.DeviceId, device.AppliedRevision ?? 0);
        return new
        {
            deviceId = device.DeviceId,
            name = device.Name,
            pairedAt = device.PairedAtUtc,
            confirmed = device.Confirmed,
            lastContact = device.LastContactUtc,
            appliedRevision = device.AppliedRevision,
            newestRevision = DeviceRepository.NewestRevision(db, device.DeviceId),
            revisionBehind = behindSince is { } since && nowUtc - since > BehindAfter,
            removed = device.IsRemoved,
            removedAt = device.RemovedAtUtc,
            controlTimeZone = device.ControlTimeZone,
            // design D8: without a known Control Time Zone the server uses UTC for the dates and shows a warning.
            timeZoneWarning = zone.IsFallback ? ServerTexts.TimeZoneMissing : null,
            // category-breaks (ADR 0017): the policy features of the last valid poll, and the warning of a device without
            // category_breaks that still has a Category Break Rule that is on (a downgraded PC refuses each revision).
            policyFeatures = DeviceRepository.PolicyFeaturesOf(db, device.DeviceId),
            categoryBreaksWarning = !device.IsRemoved && PolicyRepository.HasEnabledCategoryBreakRule(db, device.DeviceId)
                && !DeviceRepository.HasPolicyFeature(db, device.DeviceId, PolicyFeatures.CategoryBreaks)
                ? ServerTexts.CategoryBreaksNotKnown
                : null,
            // category-allow-deny (ADR 0020): a device without category_modes whose policy has no exact Legacy Shape (a
            // downgraded PC). It refuses each revision because of the guard key.
            categoryModesWarning = RevisionBuilder.DevicesWithoutExactShape(db, device.DeviceId, nowUtc).Count > 0
                ? ServerTexts.CategoryModesNotKnown
                : null,
            users = PolicyRepository.Users(db, device.DeviceId).Select(u => new
            {
                userId = u.Id,
                sid = u.Sid,
                username = u.DisplayName,
                isRestricted = u.IsRestricted,
                removed = u.Removed,
            }),
        };
    }

    private static IResult List(ServerDatabase database, TimeProvider time) =>
        Results.Ok(new { devices = database.Read(db => DeviceRepository.All(db).Select(d => Item(db, d, time.GetUtcNow())).ToList()) });

    private static IResult Get(string deviceId, ServerDatabase database, TimeProvider time) =>
        database.Read(db => DeviceRepository.Get(db, deviceId) is { } device ? Results.Ok(Item(db, device, time.GetUtcNow())) : AdminPolicyApi.DeviceNotFound());

    /// <summary>
    /// Removes the device: it gets 410 and no further revision, its waiting commands expire, and an open poll answers 410
    /// at once. The PC keeps its policy (design D9). A second removal answers 200 too.
    /// </summary>
    private static IResult Remove(HttpContext ctx, string deviceId, ServerDatabase database, DeviceSignals signals, TimeProvider time)
    {
        var now = time.GetUtcNow();
        var found = database.Write(db =>
        {
            if (DeviceRepository.Get(db, deviceId) is null)
                return false;
            if (DeviceRepository.Remove(db, deviceId, now))
                AuditLog.Write(db, now, AdminPolicyApi.Actor(ctx), "device.remove", deviceId);
            return true;
        });
        if (!found)
            return AdminPolicyApi.DeviceNotFound();
        signals.Wake(deviceId);
        return Results.Ok(new { removed = true });
    }

    /// <summary>
    /// "PC hinzufügen" (design D7, step 1): a Pairing Code for 10 minutes, the address hint, the fingerprint of the Server
    /// Signing Key and the fingerprint of the TLS certificate key, in the format that the Admin app shows
    /// (<see cref="KeyFingerprint"/>).
    /// </summary>
    private static IResult CreatePairingCode(HttpContext ctx, PairingService pairing, ServerSigningKey signingKey, TlsCertificateProvider tls)
    {
        var code = pairing.CreateCode(AdminPolicyApi.Actor(ctx));
        return Results.Ok(new
        {
            code = code.DisplayCode,
            expiresAt = code.ExpiresUtc,
            serverUrl = "https://" + ctx.Request.Host.Value,
            signingKeyFingerprint = signingKey.Fingerprint,
            tlsFingerprint = tls.Fingerprint,
        });
    }

    // ── Server Commands ──

    private static object CommandItem(CommandRow c, IReadOnlyDictionary<string, PolicyUserRow> users)
    {
        users.TryGetValue(c.Sid, out var user);
        return new
        {
            commandId = c.CommandId,
            kind = c.Kind,
            userId = user?.Id,
            username = user?.DisplayName ?? c.Sid,
            parameters = JsonDocument.Parse(c.Parameters).RootElement.Clone(),
            createdAt = c.CreatedUtc,
            notAfter = c.NotAfterUtc,
            state = c.State,
            deliveredAt = c.DeliveredUtc,
            result = c.Result,
            resultDetail = c.ResultDetail,
            resultAt = c.ResultUtc,
        };
    }

    private static Dictionary<string, PolicyUserRow> UsersBySid(DbSession db, string deviceId) =>
        PolicyRepository.Users(db, deviceId).ToDictionary(u => u.Sid, u => u, StringComparer.OrdinalIgnoreCase);

    private static IResult Commands(string deviceId, ServerDatabase database, TimeProvider time)
    {
        var now = time.GetUtcNow();
        return database.Write(db =>
        {
            if (DeviceRepository.Get(db, deviceId) is null)
                return AdminPolicyApi.DeviceNotFound();
            CommandService.ExpireDue(db, now);
            var users = UsersBySid(db, deviceId);
            return Results.Ok(new { commands = CommandService.List(db, deviceId, CommandListLimit).Select(c => CommandItem(c, users)).ToList() });
        });
    }

    /// <summary>
    /// Sends <c>lock</c> (<c>seconds</c> 5 to 60, default 15 as on the PC, and an optional <c>message</c>), <c>sign_out</c>
    /// or <c>end_break</c> for a user of the device. A countdown outside 5 to 60 seconds gives 400: the server never signs it.
    /// </summary>
    private static async Task<IResult> SendCommandAsync(HttpContext ctx, string deviceId, ServerDatabase database, CommandService commands)
    {
        if (AdminPolicyApi.Find(database, deviceId) is not { } device)
            return AdminPolicyApi.DeviceNotFound();
        if (device.IsRemoved)
            return AdminPolicyApi.DeviceGone();

        JsonElement root;
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            root = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return AdminPolicyApi.Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidBody);
        }
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("userId", out var userProp) || !userProp.TryGetInt64(out var userId))
            return AdminPolicyApi.Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidBody);

        var kindText = root.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
        ServerCommandKind kind;
        switch (kindText)
        {
            case ServerCommandCheck.KindLock: kind = ServerCommandKind.Lock; break;
            case ServerCommandCheck.KindSignOut: kind = ServerCommandKind.SignOut; break;
            case ServerCommandCheck.KindEndBreak: kind = ServerCommandKind.EndBreak; break;
            default: return AdminPolicyApi.Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidCommandKind);
        }

        ServerCommandParameters? parameters = null;
        if (kind == ServerCommandKind.Lock)
        {
            var seconds = 15;
            if (root.TryGetProperty("seconds", out var s) && (s.ValueKind != JsonValueKind.Number || !s.TryGetInt32(out seconds)))
                return AdminPolicyApi.Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidLockSeconds);
            if (seconds is < ServerCommandCheck.MinLockSeconds or > ServerCommandCheck.MaxLockSeconds)
                return AdminPolicyApi.Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidLockSeconds);
            var message = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()?.Trim() : null;
            if (message is { Length: > CommandService.MaxMessageLength })
                message = message[..CommandService.MaxMessageLength];
            parameters = new ServerCommandParameters(seconds, string.IsNullOrEmpty(message) ? null : message);
        }

        var user = database.Read(db => PolicyRepository.GetUser(db, userId));
        if (user is null || user.DeviceId != deviceId || user.Removed)
            return AdminPolicyApi.Error(StatusCodes.Status404NotFound, ServerTexts.UserNotFound);

        var command = commands.Send(deviceId, kind, user.Sid, parameters, AdminPolicyApi.Actor(ctx));
        return Results.Ok(CommandItem(command, new Dictionary<string, PolicyUserRow> { [user.Sid] = user }));
    }

    // ── Usage summaries (design D14; text only) ──

    /// <summary>
    /// The day summaries of the device. Each summary is the JSON that the PC sent: the process names, file names and
    /// paths are JSON strings, so a client that shows them as text never runs markup in them.
    /// </summary>
    private static IResult Usage(HttpContext ctx, string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (AdminPolicyApi.Find(database, deviceId) is not { } device)
            return AdminPolicyApi.DeviceNotFound();
        var zone = DeviceClock.ZoneOf(device.ControlTimeZone);
        var today = zone.Today(time.GetUtcNow());
        if (!TryDate(ctx.Request.Query["to"].ToString(), today, out var to) || !TryDate(ctx.Request.Query["from"].ToString(), to, out var from))
            return AdminPolicyApi.Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidDate);
        if (from > to || to.DayNumber - from.DayNumber >= MaxUsageDays)
            return AdminPolicyApi.Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidDate);

        return database.Read(db =>
        {
            var users = UsersBySid(db, deviceId);
            var days = UsageRepository.Range(db, deviceId, from, to).Select(d =>
            {
                users.TryGetValue(d.Sid, out var user);
                // The stored summary without null items, as the PC sent it otherwise.
                using var summary = JsonDocument.Parse(PolicyJson.Serialize(d.Parse()));
                return new
                {
                    sid = d.Sid,
                    userId = user?.Id,
                    username = user?.DisplayName ?? d.Sid,
                    date = PolicyRepository.Date(d.Date),
                    minutesUsed = d.MinutesUsed,
                    bonusMinutes = d.BonusMinutes,
                    receivedAt = d.ReceivedUtc,
                    summary = summary.RootElement.Clone(),
                };
            }).ToList();
            return Results.Ok(new
            {
                deviceId,
                from = PolicyRepository.Date(from),
                to = PolicyRepository.Date(to),
                timeZoneWarning = zone.IsFallback ? ServerTexts.TimeZoneMissing : null,
                days,
            });
        });

        static bool TryDate(string text, DateOnly fallback, out DateOnly date)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                date = fallback;
                return true;
            }
            return DateOnly.TryParseExact(text, PolicyRepository.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        }
    }
}
