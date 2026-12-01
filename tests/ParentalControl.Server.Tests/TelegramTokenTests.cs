using System.Net;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Tests;

/// <summary>
/// server-telegram tasks 2.2, 2.3, 2.4, 7.1 and 7.3; spec "One bot token on the server, kept secret" and "A device offers
/// its bot token".
/// </summary>
public class TelegramTokenTests
{
    [Fact]
    public async Task A_valid_token_is_saved_and_no_answer_contains_it()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        server.BotApi.AddBot(TelegramSide.Token, TelegramSide.BotId, TelegramSide.BotName);

        var put = await TelegramSide.PutTokenAsync(admin, TelegramSide.Token);

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.DoesNotContain(TelegramSide.Token, await put.Content.ReadAsStringAsync());
        var state = await TelegramSide.StateAsync(admin);
        Assert.True(state.GetProperty("configured").GetBoolean());
        Assert.Equal(TelegramSide.BotName, state.GetProperty("botUsername").GetString());
        Assert.False(state.GetProperty("chatBound").GetBoolean());
        Assert.DoesNotContain("TESTtoken", state.GetRawText());
        Assert.Equal("getMe", Assert.Single(server.BotApi.Calls).Method);
        // The audit log names the bot only.
        var audit = server.Database.Read(db => AuditLog.Recent(db));
        Assert.Contains(audit, a => a.Action == "telegram.token_set" && a.Details == "Telegram-Bot gesetzt: @" + TelegramSide.BotName);
        Assert.DoesNotContain(audit, a => a.Details.Contains("TESTtoken", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_token_saves_nothing_and_gives_a_German_error()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);

        var refused = await TelegramSide.PutTokenAsync(admin, TelegramSide.OtherToken);
        var shape = await TelegramSide.PutTokenAsync(admin, "123/../../evil");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("lehnt diesen Bot-Token ab", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, shape.StatusCode);
        Assert.Single(server.BotApi.Calls);
        Assert.False(server.Database.Read(TelegramStore.Bot).HasToken);
    }

    [Fact]
    public async Task The_routes_need_an_Admin_Session()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var anonymous = server.Client();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(TelegramSide.Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await TelegramSide.PutTokenAsync(anonymous, TelegramSide.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(TelegramSide.Path + "/binding-code", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(TelegramSide.Path + "/offer/accept", null)).StatusCode);
        Assert.Empty(server.BotApi.Calls);
    }

    [Fact]
    public async Task Delete_removes_the_token_and_the_chat()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        await TelegramSide.SetUpBotAsync(server, admin);

        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(TelegramSide.Path + "/token")).StatusCode);

        var bot = server.Database.Read(TelegramStore.Bot);
        Assert.False(bot.HasToken);
        Assert.Null(bot.ChatId);
        Assert.Equal(PollOutcome.NoToken, await TelegramSide.PollAsync(server));
    }

    [Fact]
    public async Task The_test_message_goes_to_the_Parent_Chat()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(TelegramSide.Path + "/test", null)).StatusCode);
        await TelegramSide.SetUpBotAsync(server, admin);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(TelegramSide.Path + "/test", null)).StatusCode);

        var sent = Assert.Single(server.BotApi.Sent);
        Assert.Equal(TelegramSide.ParentChat, sent.ChatId);
        Assert.Contains("Testnachricht", sent.Text);
    }

    [Fact]
    public async Task No_log_line_contains_the_token_after_errors_of_each_kind()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        await TelegramSide.SetUpBotAsync(server, admin);
        using var pc = await AdminSide.PairAsync(server, admin);

        // A 400 (HTML refused), a 409, a network error whose message names the URL, and a 401.
        server.BotApi.RefuseHtml = true;
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "Hallo")));
        await TelegramSide.SendAsync(server);
        server.BotApi.RefuseHtml = false;
        server.BotApi.GetUpdatesStatus = 409;
        await TelegramSide.PollAsync(server);
        server.BotApi.GetUpdatesStatus = null;
        server.Time.Advance(TimeSpan.FromMinutes(5));
        server.BotApi.NetworkDown = true;
        await TelegramSide.PollAsync(server);
        server.BotApi.NetworkDown = false;
        server.Time.Advance(TimeSpan.FromMinutes(5));
        server.BotApi.GetUpdatesStatus = 401;
        await TelegramSide.PollAsync(server);

        Assert.NotEmpty(server.Logs.Lines.Where(l => l.Contains("Telegram", StringComparison.Ordinal)));
        Assert.DoesNotContain(server.Logs.Lines, l => l.Contains("TESTtoken", StringComparison.Ordinal));
        Assert.Equal(TelegramErrors.Unauthorized, server.Database.Read(TelegramStore.Bot).LastError);
    }

    [Fact]
    public async Task Redaction_removes_each_token()
    {
        Assert.Equal("GET https://x/bot<token>/getMe", TelegramRedaction.Redact($"GET https://x/bot{TelegramSide.Token}/getMe"));
        Assert.Equal("a <token> b", TelegramRedaction.Redact("a secret b", "secret"));
        Assert.True(TelegramRedaction.IsTokenShape(TelegramSide.Token));
        Assert.False(TelegramRedaction.IsTokenShape(TelegramSide.Token + "/../x"));
        Assert.False(TelegramRedaction.IsTokenShape(null));
        await Task.CompletedTask;
    }

    // ── 7.3 ──

    [Fact]
    public async Task Settings_say_telegram_is_configured_only_with_a_token_and_a_chat()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        async Task<bool> Configured() => (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/settings"))).GetProperty("telegramConfigured").GetBoolean();

        Assert.False(await Configured());
        server.BotApi.AddBot(TelegramSide.Token, TelegramSide.BotId, TelegramSide.BotName);
        await TelegramSide.PutTokenAsync(admin, TelegramSide.Token);
        Assert.False(await Configured());
        var code = await TelegramSide.NewBindingCodeAsync(admin);
        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start " + code);
        await TelegramSide.PollAsync(server);
        Assert.True(await Configured());
    }

    // ── 7.1: the offer of a device ──

    private static async Task<TelegramBotOfferResult> OfferAsync(FakePc pc, string token)
    {
        var response = await pc.PostAsync(TelegramRoutes.TelegramOffer, new TelegramBotOffer(token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync());
        return PolicyJson.Deserialize<TelegramBotOfferResult>(await response.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task An_offer_is_used_only_after_the_confirmation_of_the_parent()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        server.BotApi.AddBot(TelegramSide.Token, TelegramSide.BotId, TelegramSide.BotName);

        Assert.True((await OfferAsync(pc, TelegramSide.Token)).Accepted);

        // Not used yet: no token, no poll.
        Assert.False(server.Database.Read(TelegramStore.Bot).HasToken);
        Assert.Equal(PollOutcome.NoToken, await TelegramSide.PollAsync(server));
        var state = await TelegramSide.StateAsync(admin);
        Assert.Equal(TelegramSide.BotName, state.GetProperty("pendingOffer").GetProperty("botUsername").GetString());
        Assert.Equal("Kinder-PC", state.GetProperty("pendingOffer").GetProperty("deviceName").GetString());
        Assert.DoesNotContain("TESTtoken", state.GetRawText());

        // A second offer while one is open is refused.
        server.BotApi.AddBot(TelegramSide.OtherToken, 9876543210, "other_bot");
        Assert.Equal(TelegramBotOfferResult.ReasonOfferOpen, (await OfferAsync(pc, TelegramSide.OtherToken)).Reason);

        var accept = await admin.PostAsync(TelegramSide.Path + "/offer/accept", null);
        Assert.Equal(HttpStatusCode.OK, accept.StatusCode);
        Assert.DoesNotContain("TESTtoken", await accept.Content.ReadAsStringAsync());
        var bot = server.Database.Read(TelegramStore.Bot);
        Assert.Equal(TelegramSide.Token, bot.Token);
        Assert.Null(server.Database.Read(db => TelegramStore.OpenOffer(db, server.Time.GetUtcNow())));

        // The server has a bot now: a device can never replace it.
        Assert.Equal(TelegramBotOfferResult.ReasonServerHasBot, (await OfferAsync(pc, TelegramSide.OtherToken)).Reason);
        Assert.Equal(TelegramSide.Token, server.Database.Read(TelegramStore.Bot).Token);
    }

    [Fact]
    public async Task A_refused_or_old_offer_goes_away()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        server.BotApi.AddBot(TelegramSide.Token, TelegramSide.BotId, TelegramSide.BotName);

        Assert.Equal(TelegramBotOfferResult.ReasonTokenRefused, (await OfferAsync(pc, TelegramSide.OtherToken)).Reason);
        Assert.True((await OfferAsync(pc, TelegramSide.Token)).Accepted);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(TelegramSide.Path + "/offer/reject", null)).StatusCode);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await TelegramSide.StateAsync(admin)).GetProperty("pendingOffer").ValueKind);

        Assert.True((await OfferAsync(pc, TelegramSide.Token)).Accepted);
        server.Time.Advance(TimeSpan.FromHours(24) + TimeSpan.FromSeconds(1));
        // The Admin Session ended after 12 hours: sign in again.
        using var again = server.Client();
        await again.PostAsync(ParentalControl.Server.Web.ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }));
        Assert.Equal(HttpStatusCode.NotFound, (await again.PostAsync(TelegramSide.Path + "/offer/accept", null)).StatusCode);
        Retention.Run(server.Database, server.Time.GetUtcNow());
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM telegram_bot_offers")));
        Assert.False(server.Database.Read(TelegramStore.Bot).HasToken);
    }

    // ── 2.4 ──

    [Fact]
    public async Task Retention_deletes_old_bot_rows_with_a_fixed_clock()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        await TelegramSide.SetUpBotAsync(server, admin);
        using var pc = await AdminSide.PairAsync(server, admin);
        var start = server.Time.GetUtcNow();

        // An alert that waits (Telegram down), one that is sent, a request with its card, and a Break notice.
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "gesendet")));
        await TelegramSide.SendAsync(server);
        server.BotApi.NetworkDown = true;
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "wartet")));
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.BreakStarted,
            new ParentAlertPayload(Username: "Kid", Sid: FakePc.KidSid, BreakStartedUtc: start, BreakEndsUtc: start.AddMinutes(10))));
        await TelegramSide.PostRequestAsync(pc, TelegramSide.Extension(1));
        long Count(string table) => server.Database.Read(db => db.ScalarLong($"SELECT COUNT(*) FROM {table}") ?? 0);

        server.Time.Advance(TimeSpan.FromDays(2));
        Retention.Run(server.Database, server.Time.GetUtcNow());
        Assert.Equal(0, Count("break_notices"));
        Assert.Equal(0, Count("telegram_binding_codes"));
        Assert.Equal(3, Count("parent_alerts"));

        server.Time.Advance(TimeSpan.FromDays(6));
        Retention.Run(server.Database, server.Time.GetUtcNow());
        Assert.Equal(1, Count("parent_alerts"));
        Assert.Equal(1, AdminSide.AuditCount(server, "alerts.expired"));
        Assert.Equal(1, Count("grace_requests"));

        server.Time.Advance(TimeSpan.FromDays(25));
        Retention.Run(server.Database, server.Time.GetUtcNow());
        Assert.Equal(0, Count("parent_alerts"));
        Assert.Equal(0, Count("grace_requests"));
    }
}
