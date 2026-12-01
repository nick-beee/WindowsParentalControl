using System.Security.Cryptography;
using System.Text.Json;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Web;

/// <summary>
/// The admin routes of the Telegram card (server-telegram, design D2, D3, D11). Each needs an Admin Session and the
/// Origin check of the admin gate. No route returns the bot token: the token is write-only.
/// <list type="bullet">
/// <item><c>GET /api/admin/telegram</c>: the state of the bot.</item>
/// <item><c>PUT</c> and <c>DELETE /api/admin/telegram/token</c>: set the token (after <c>getMe</c>) or remove it with the chat.</item>
/// <item><c>POST /api/admin/telegram/binding-code</c>: a Chat Binding Code for 10 minutes.</item>
/// <item><c>DELETE /api/admin/telegram/chat</c>: unbind the Parent Chat.</item>
/// <item><c>POST /api/admin/telegram/test</c>: a test message to the Parent Chat.</item>
/// <item><c>POST /api/admin/telegram/offer/accept</c> and <c>/offer/reject</c>: the bot offer of a device.</item>
/// </list>
/// </summary>
public static class TelegramAdminApi
{
    public const string Prefix = "/telegram";
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    // Crockford base32 without I, L, O and U, so a code is easy to type (design D3).
    private const string CodeAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    public const int CodeLength = 8;

    public static void Map(ServerRouteGroups groups)
    {
        var g = groups.Admin;
        g.MapGet(Prefix, Status);
        g.MapPut(Prefix + "/token", SetTokenAsync);
        g.MapDelete(Prefix + "/token", ClearToken);
        g.MapPost(Prefix + "/binding-code", BindingCode);
        g.MapDelete(Prefix + "/chat", Unbind);
        g.MapPost(Prefix + "/test", TestAsync);
        g.MapPost(Prefix + "/offer/accept", AcceptOffer);
        g.MapPost(Prefix + "/offer/reject", RejectOffer);
    }

    private static IResult Error(int status, string message) => AdminPolicyApi.Error(status, message);

    /// <summary>The state of the bot for the card. It never contains the token.</summary>
    internal static object State(DbSession db, DateTimeOffset now)
    {
        var bot = TelegramStore.Bot(db);
        var offer = TelegramStore.OpenOffer(db, now);
        var offerDevice = offer is null ? null : DeviceRepository.Get(db, offer.DeviceId);
        return new
        {
            configured = bot.HasToken,
            botUsername = bot.BotUsername,
            chatBound = bot.ChatId is not null,
            chatTitle = bot.ChatTitle,
            chatBoundAt = bot.ChatBoundUtc,
            lastErrorCode = bot.LastError,
            lastError = ServerTelegramTexts.Error(bot.LastError),
            lastErrorAt = bot.LastErrorUtc,
            lastOkAt = bot.LastOkUtc,
            pendingOffer = offer is null ? null : new
            {
                deviceId = offer.DeviceId,
                deviceName = offerDevice?.Name ?? offer.DeviceId,
                botUsername = offer.BotUsername,
                offeredAt = offer.OfferedUtc,
                expiresAt = offer.ExpiresUtc,
            },
        };
    }

    private static IResult Status(ServerDatabase database, TimeProvider time) =>
        Results.Ok(database.Read(db => State(db, time.GetUtcNow())));

    private static async Task<IResult> SetTokenAsync(HttpContext ctx, ServerDatabase database, TelegramApi api, TimeProvider time)
    {
        string? token = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String)
                token = t.GetString()?.Trim();
        }
        catch (JsonException)
        {
        }
        if (!TelegramRedaction.IsTokenShape(token))
            return Error(StatusCodes.Status400BadRequest, ServerTelegramTexts.TokenShape);

        var me = await api.GetMeAsync(token!, ctx.RequestAborted);
        if (me.Failure is TelegramFailure.Network or TelegramFailure.Busy)
            return Error(StatusCodes.Status502BadGateway, ServerTelegramTexts.TelegramUnreachable);
        if (!me.Ok || me.Result?["id"]?.GetValue<long>() is not { } botId)
            return Error(StatusCodes.Status400BadRequest, ServerTelegramTexts.TokenRefused);
        var username = Domain.Messages.ParentTelegramTexts.Limit(me.Result?["username"]?.GetValue<string>() ?? "", 64);

        var now = time.GetUtcNow();
        return Results.Ok(database.Write(db =>
        {
            TelegramStore.SetToken(db, token!, botId, username);
            TelegramStore.DeleteOffers(db);
            AuditLog.Write(db, now, AdminPolicyApi.Actor(ctx), "telegram.token_set", null, "Telegram-Bot gesetzt: @" + username);
            return State(db, now);
        }));
    }

    private static IResult ClearToken(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var now = time.GetUtcNow();
        return Results.Ok(database.Write(db =>
        {
            TelegramStore.ClearToken(db);
            AuditLog.Write(db, now, AdminPolicyApi.Actor(ctx), "telegram.token_removed");
            return State(db, now);
        }));
    }

    private static IResult BindingCode(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var now = time.GetUtcNow();
        var code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength);
        var bot = database.Write(db =>
        {
            var state = TelegramStore.Bot(db);
            if (!state.HasToken)
                return null;
            TelegramStore.InsertCode(db, code, now, now + CodeLifetime);
            AuditLog.Write(db, now, AdminPolicyApi.Actor(ctx), "telegram.binding_code");
            return state;
        });
        if (bot is null)
            return Error(StatusCodes.Status409Conflict, ServerTelegramTexts.NoBot);
        return Results.Ok(new
        {
            code,
            command = "/start " + code,
            deepLink = string.IsNullOrEmpty(bot.BotUsername) ? null : $"https://t.me/{Uri.EscapeDataString(bot.BotUsername)}?start={code}",
            expiresAt = now + CodeLifetime,
        });
    }

    private static IResult Unbind(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var now = time.GetUtcNow();
        return Results.Ok(database.Write(db =>
        {
            TelegramStore.UnbindChat(db);
            AuditLog.Write(db, now, AdminPolicyApi.Actor(ctx), "telegram.chat_unbound");
            return State(db, now);
        }));
    }

    private static async Task<IResult> TestAsync(ServerDatabase database, TelegramBot bot, CancellationToken ct)
    {
        var state = database.Read(TelegramStore.Bot);
        if (!state.HasToken)
            return Error(StatusCodes.Status409Conflict, ServerTelegramTexts.NoBot);
        if (state.ChatId is not { } chatId)
            return Error(StatusCodes.Status409Conflict, ServerTelegramTexts.NoChat);
        var result = await bot.SendAsync(state.Token!, chatId, _ => ServerTelegramTexts.TestMessage, null, ct);
        return result.Ok ? Results.Ok(new { sent = true }) : Error(StatusCodes.Status502BadGateway, ServerTelegramTexts.TestFailed);
    }

    private static IResult AcceptOffer(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var now = time.GetUtcNow();
        IResult? refusal = null;
        var state = database.Write(db =>
        {
            if (TelegramStore.Bot(db).HasToken)
            {
                refusal = Error(StatusCodes.Status409Conflict, ServerTelegramTexts.HasBot);
                return null;
            }
            if (TelegramStore.OpenOffer(db, now) is not { } offer)
            {
                refusal = Error(StatusCodes.Status404NotFound, ServerTelegramTexts.NoOffer);
                return null;
            }
            TelegramStore.SetToken(db, offer.Token, offer.BotId, offer.BotUsername);
            TelegramStore.DeleteOffers(db);
            AuditLog.Write(db, now, AdminPolicyApi.Actor(ctx), "telegram.offer_accepted", offer.DeviceId, "Telegram-Bot gesetzt: @" + offer.BotUsername);
            return State(db, now);
        });
        return refusal ?? Results.Ok(state);
    }

    private static IResult RejectOffer(HttpContext ctx, ServerDatabase database, TimeProvider time)
    {
        var now = time.GetUtcNow();
        return Results.Ok(database.Write(db =>
        {
            TelegramStore.DeleteOffers(db);
            AuditLog.Write(db, now, AdminPolicyApi.Actor(ctx), "telegram.offer_rejected");
            return State(db, now);
        }));
    }
}
