using System.Net;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Tests;

/// <summary>
/// server-telegram tasks 4.1 and 4.2; spec "Parent Alerts from a device", "Alerts wait while Telegram is not available",
/// "Data from a device is shown only as text" and "Each message names its device".
/// </summary>
public class TelegramAlertTests
{
    private const string Evil = "<a href=\"https://x.example\">klick</a>";

    private static async Task<(ServerFixture, HttpClient, FakePc)> StartAsync(bool bot = true)
    {
        var server = await ServerFixture.StartAsync();
        var admin = await AdminSide.SignInAsync(server);
        if (bot)
            await TelegramSide.SetUpBotAsync(server, admin);
        var pc = await AdminSide.PairAsync(server, admin);
        return (server, admin, pc);
    }

    // ── 4.1 ──

    [Fact]
    public async Task A_second_send_of_an_id_is_sent_one_time()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var alert = TelegramSide.Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid", RemainingMinutes: 60));

        Assert.Equal([alert.AlertId], (await TelegramSide.PostAlertsAsync(pc, alert)).Accepted);
        Assert.Equal([alert.AlertId], (await TelegramSide.PostAlertsAsync(pc, alert)).Accepted);
        await TelegramSide.SendAsync(server);
        await TelegramSide.SendAsync(server);

        var sent = Assert.Single(server.BotApi.Sent);
        Assert.StartsWith("🖥 <b>Kinder-PC</b>\n👤 <b>Anmeldung</b>", sent.Text);
        Assert.Equal(TelegramSide.ParentChat, sent.ChatId);
    }

    [Fact]
    public async Task The_61st_alert_in_one_hour_is_dropped_with_one_notice()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var accepted = 0;
        for (var batch = 0; batch < 4; batch++)
        {
            var alerts = Enumerable.Range(0, 20).Select(i => TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: $"Meldung {batch}-{i}")))
                .ToArray();
            accepted += (await TelegramSide.PostAlertsAsync(pc, alerts)).Accepted.Count;
        }
        // The dropped alerts count as accepted, so the PC does not send them again for 7 days.
        Assert.Equal(80, accepted);

        for (var i = 0; i < 5; i++)
            await TelegramSide.SendAsync(server);

        var sent = server.BotApi.Sent;
        Assert.Equal(61, sent.Count);
        Assert.Single(sent, s => s.Text.Contains("Zu viele Meldungen von Kinder-PC. Weitere Meldungen in dieser Stunde werden verworfen.", StringComparison.Ordinal));
        Assert.Equal(1, AdminSide.AuditCount(server, "alerts.capped"));

        // The next hour has its own count.
        server.Time.Advance(TimeSpan.FromHours(1));
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "neu")));
        await TelegramSide.SendAsync(server);
        Assert.Equal(62, server.BotApi.Sent.Count);
    }

    [Fact]
    public async Task A_bad_alert_is_refused_and_a_batch_above_20_is_400()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var bad = TelegramSide.Alert("format_disk", new ParentAlertPayload(Text: "x"));
        var good = TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "ok"));

        var result = await TelegramSide.PostAlertsAsync(pc, bad, good);

        Assert.Equal([bad.AlertId], result.Refused);
        Assert.Equal([good.AlertId], result.Accepted);
        var tooMany = Enumerable.Range(0, 21).Select(_ => good with { AlertId = ParentAlertCheck.NewAlertId() }).ToArray();
        Assert.Equal(HttpStatusCode.BadRequest, (await pc.PostAsync(TelegramRoutes.Alerts, new ParentAlertBatch(tooMany))).StatusCode);
    }

    [Fact]
    public async Task A_removed_device_cannot_send_alerts()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(AdminSide.DevicePath(pc))).StatusCode);

        var response = await pc.PostAsync(TelegramRoutes.Alerts, new ParentAlertBatch([TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "x"))]));

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
    }

    [Fact]
    public async Task An_unsigned_request_is_refused()
    {
        var (server, admin, pc) = await StartAsync(bot: false);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        using var client = server.Client();
        var response = await client.PostAsync(TelegramRoutes.Alerts, new ByteArrayContent(PolicyJson.Serialize(new ParentAlertBatch([]))));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── 4.2 ──

    [Fact]
    public async Task An_exe_name_with_markup_and_a_text_alert_with_a_link_are_plain_text()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        await TelegramSide.PostAlertsAsync(pc,
            TelegramSide.Alert(ParentAlertKinds.BlockedStart, new ParentAlertPayload(Username: "Kid", FileName: Evil + ".exe", ExePath: @"C:\x\" + Evil, Closed: false)),
            TelegramSide.Alert(ParentAlertKinds.Text, new ParentAlertPayload(Text: "Speicher voll " + Evil)));
        await TelegramSide.SendAsync(server);

        Assert.Equal(2, server.BotApi.Sent.Count);
        foreach (var sent in server.BotApi.Sent)
        {
            Assert.Equal("HTML", sent.ParseMode);
            Assert.DoesNotContain("<a ", sent.Text);
            Assert.Contains("&lt;a href=", sent.Text);
            Assert.Empty(sent.Buttons);
        }
    }

    [Fact]
    public async Task Alerts_wait_without_a_bot_and_go_later_in_the_order_of_their_event_time()
    {
        var (server, admin, pc) = await StartAsync(bot: false);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var start = ServerFixture.Start;
        await TelegramSide.PostAlertsAsync(pc,
            TelegramSide.Alert(ParentAlertKinds.UserSignOut, new ParentAlertPayload(Username: "Kid", MinutesUsedToday: 20), start.AddMinutes(10)),
            TelegramSide.Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid", RemainingMinutes: 50), start));
        await TelegramSide.SendAsync(server);
        Assert.Empty(server.BotApi.Calls);

        server.Time.Advance(TimeSpan.FromHours(2));
        await TelegramSide.SetUpBotAsync(server, admin);
        await TelegramSide.SendAsync(server);

        var sent = server.BotApi.Sent;
        Assert.Equal(2, sent.Count);
        Assert.Contains("Anmeldung", sent[0].Text);
        Assert.Contains("Abmeldung", sent[1].Text);
        // Sent more than 60 seconds late: both times (Kinder-PC is in W. Europe Standard Time, UTC+1).
        Assert.Contains("<code>11:00:00</code> <i>(verspätet gesendet: 13:0", sent[0].Text);
    }

    [Fact]
    public async Task Alerts_wait_while_Telegram_is_down()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        server.BotApi.NetworkDown = true;
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid")));
        await TelegramSide.SendAsync(server);

        server.BotApi.NetworkDown = false;
        server.BotApi.ClearCalls();
        await TelegramSide.SendAsync(server);

        Assert.Single(server.BotApi.Sent);
    }

    [Fact]
    public async Task A_text_that_Telegram_refuses_goes_again_as_plain_text()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        server.BotApi.RefuseHtml = true;

        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid")));
        await TelegramSide.SendAsync(server);

        var sent = server.BotApi.Sent;
        Assert.Equal(2, sent.Count);
        Assert.Equal("HTML", sent[0].ParseMode);
        Assert.Null(sent[1].ParseMode);
        Assert.StartsWith("🖥 Kinder-PC\n👤 Anmeldung", sent[1].Text);
        Assert.DoesNotContain("<b>", sent[1].Text);
        await TelegramSide.SendAsync(server);
        Assert.Equal(2, server.BotApi.Sent.Count);
    }

    [Fact]
    public async Task A_blocked_chat_does_not_stop_the_bot()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        server.BotApi.ChatBlocked = true;
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid")));

        await TelegramSide.SendAsync(server);

        Assert.Equal(TelegramErrors.ChatUnreachable, server.Database.Read(TelegramStore.Bot).LastError);
        Assert.Contains("blockiert", (await TelegramSide.StateAsync(admin)).GetProperty("lastError").GetString());
        // The poller keeps running, so a new binding works; after the unblock the alert goes and the error clears.
        Assert.Equal("ok", (await TelegramSide.PollAsync(server)).State);
        server.BotApi.ChatBlocked = false;
        server.BotApi.ClearCalls();
        await TelegramSide.SendAsync(server);
        Assert.Single(server.BotApi.Sent);
        Assert.Null(server.Database.Read(TelegramStore.Bot).LastError);
    }

    [Fact]
    public async Task Two_PCs_name_their_device()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        using var second = await AdminSide.PairAsync(server, admin, "Zweiter-PC");

        await TelegramSide.PostAlertsAsync(second, TelegramSide.Alert(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "Kid")));
        await TelegramSide.SendAsync(server);

        Assert.StartsWith("🖥 <b>Zweiter-PC</b>", server.BotApi.Sent.Single().Text);
    }
}
