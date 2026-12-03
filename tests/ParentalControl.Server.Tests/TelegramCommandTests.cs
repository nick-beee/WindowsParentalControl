using System.Net;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Devices;

namespace ParentalControl.Server.Tests;

/// <summary>
/// server-telegram tasks 6.1 to 6.4; spec "Device selection with more than one device", "Status from the server data",
/// "Break buttons end only their Break", "The lock button of the administrator sign-in alert", "Actions on an offline device".
/// </summary>
public class TelegramCommandTests
{
    private static async Task<(ServerFixture Server, HttpClient Admin, FakePc Pc)> StartAsync()
    {
        var server = await ServerFixture.StartAsync();
        var admin = await AdminSide.SignInAsync(server);
        await TelegramSide.SetUpBotAsync(server, admin);
        var pc = await AdminSide.PairAsync(server, admin);
        return (server, admin, pc);
    }

    private static async Task<BotCall> SendAlertAsync(ServerFixture server, FakePc pc, ParentAlert alert)
    {
        await TelegramSide.PostAlertsAsync(pc, alert);
        await TelegramSide.SendAsync(server);
        var sent = server.BotApi.Sent.Last();
        server.BotApi.ClearCalls();
        return sent;
    }

    /// <summary>The commands of the device as the PC checks them.</summary>
    private static async Task<List<ServerCommand>> CommandsAsync(ServerFixture server, FakePc pc, long after = 1)
    {
        var poll = await FakePc.ReadPollAsync(await pc.PollAsync(after));
        var log = new MemoryCommandLogForServer();
        return poll.Commands.Select(c =>
        {
            var check = ServerCommandCheck.Check(c.Document, c.Signature, pc.ServerKey, pc.DeviceId, server.Time.GetUtcNow(), log);
            Assert.True(check.IsValid, check.Detail);
            return check.Command!;
        }).ToList();
    }

    // ── 6.1 ──

    [Fact]
    public async Task Status_with_one_device_answers_at_once()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone,
            [new UsageDay(FakePc.KidSid, new DateOnly(2026, 12, 1), 45, 15, new Dictionary<string, int>(), [], [], [])]));
        await TelegramSide.PostRequestAsync(pc, TelegramSide.Extension(3));

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/status");
        await TelegramSide.PollAsync(server);

        var text = server.BotApi.Sent.Single().Text;
        Assert.Empty(server.BotApi.Sent.Single().Buttons);
        Assert.StartsWith("🖥 <b>Kinder-PC</b>\n🟢 Online\nRichtlinie: angewendet", text);
        Assert.Contains("• Kid: 45 Min. von 1 Std. 30 Min., Bonus 15 Min.", text);
        Assert.Contains("Offene Anfragen: 1", text);
    }

    [Fact]
    public async Task Status_with_two_devices_asks_for_the_device_first()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        using var second = await AdminSide.PairAsync(server, admin, "Zweiter-PC");
        await second.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, []));
        server.Time.Advance(TimeSpan.FromHours(3));

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/status");
        await TelegramSide.PollAsync(server);
        var pick = server.BotApi.Sent.Single();
        Assert.Equal("Für welchen PC?", pick.Text);
        // Both PCs paired at the same time: their order follows the Device ID. "Alle" is last.
        Assert.Equal(["Kinder-PC", "Zweiter-PC"], pick.Buttons.Take(2).Select(b => b.Label).Order());
        Assert.Equal("Alle", pick.Buttons[2].Label);

        server.BotApi.QueueCallback(TelegramSide.ParentChat, 99, TelegramSide.Button(pick, "Zweiter-PC"));
        await TelegramSide.PollAsync(server);
        var status = server.BotApi.Sent[^1].Text;
        Assert.StartsWith("🖥 <b>Zweiter-PC</b>\n⚪ Zuletzt gesehen: 01.12.2026 11:", status);
        Assert.DoesNotContain("Kinder-PC", status);

        server.BotApi.QueueCallback(TelegramSide.ParentChat, 99, TelegramSide.Button(pick, "Alle"));
        await TelegramSide.PollAsync(server);
        Assert.Contains("Kinder-PC", server.BotApi.Sent[^1].Text);
        Assert.Contains("Zweiter-PC", server.BotApi.Sent[^1].Text);
    }

    // ── 6.2 ──

    [Fact]
    public async Task The_Break_button_ends_only_its_Break()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var now = server.Time.GetUtcNow();
        var notice = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.BreakStarted,
            new ParentAlertPayload(Username: "Kid", Sid: FakePc.KidSid, BreakStartedUtc: now, BreakEndsUtc: now.AddMinutes(10)), now));
        Assert.Contains("<b>Pause gestartet</b>", notice.Text);
        Assert.Equal("▶️ Pause von Kid beenden", notice.Buttons.Single().Label);

        await TelegramSide.TapAsync(server, notice, "Pause von Kid");

        Assert.Equal("Wird an den PC gesendet …", TelegramSide.Answers(server).Single());
        var command = Assert.Single(await CommandsAsync(server, pc));
        Assert.Equal(ServerCommandKind.EndBreak, command.Kind);
        Assert.Equal(now.ToUnixTimeSeconds(), command.BreakStartedUtc!.Value.ToUnixTimeSeconds());

        await pc.PostAsync(DeviceRoutes.CommandResult(command.CommandId), new ServerCommandResult(ServerCommandResult.Done));
        await TelegramSide.SendAsync(server);
        Assert.Contains("Die Pause von Kid ist beendet.", TelegramSide.Edits(server).Single());
    }

    [Fact]
    public async Task An_old_Break_button_sends_nothing_and_a_no_break_result_says_so()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var now = server.Time.GetUtcNow();
        var old = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.BreakStarted,
            new ParentAlertPayload(Username: "Kid", Sid: FakePc.KidSid, BreakStartedUtc: now, BreakEndsUtc: now.AddMinutes(10)), now));
        server.Time.Advance(TimeSpan.FromMinutes(11));

        await TelegramSide.TapAsync(server, old, "Pause von Kid");

        Assert.Equal("ℹ️ Diese Pause ist schon vorbei.", TelegramSide.Answers(server).Single());
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));

        // The PC knows better: the parent ended the Break in the web admin, and a later one runs.
        var later = server.Time.GetUtcNow();
        var current = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.BreakStarted,
            new ParentAlertPayload(Username: "Kid", Sid: FakePc.KidSid, BreakStartedUtc: later, BreakEndsUtc: later.AddMinutes(10)), later));
        await TelegramSide.TapAsync(server, current, "Pause von Kid");
        var command = Assert.Single(await CommandsAsync(server, pc));
        await pc.PostAsync(DeviceRoutes.CommandResult(command.CommandId), new ServerCommandResult(ServerCommandResult.NoBreak));
        await TelegramSide.SendAsync(server);
        Assert.Contains("ℹ️ Diese Pause ist schon vorbei.", TelegramSide.Edits(server).Single());
    }

    [Fact]
    public async Task Break_lists_only_Breaks_with_a_planned_end_in_the_future()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var now = server.Time.GetUtcNow();
        await TelegramSide.PostAlertsAsync(pc,
            TelegramSide.Alert(ParentAlertKinds.BreakStarted,
                new ParentAlertPayload(Username: "Alt", Sid: "S-1-5-21-1-1", BreakStartedUtc: now.AddMinutes(-30), BreakEndsUtc: now.AddMinutes(-20)), now),
            TelegramSide.Alert(ParentAlertKinds.BreakStarted,
                new ParentAlertPayload(Username: "Kid", Sid: FakePc.KidSid, BreakStartedUtc: now, BreakEndsUtc: now.AddMinutes(10)), now));

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/break");
        await TelegramSide.PollAsync(server);

        var list = server.BotApi.Sent.Single();
        Assert.Contains("Kid (Kinder-PC): Pause bis", list.Text);
        Assert.DoesNotContain("Alt", list.Text);
        Assert.Equal("▶️ Pause von Kid beenden", list.Buttons.Single().Label);

        server.Time.Advance(TimeSpan.FromMinutes(11));
        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/break");
        await TelegramSide.PollAsync(server);
        Assert.Equal("ℹ️ Gerade läuft keine Pause.", server.BotApi.Sent[^1].Text);
    }

    // ── 6.3 ──

    [Fact]
    public async Task Not_me_sends_security_lock_with_the_session()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var alert = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.AdminSignIn,
            new ParentAlertPayload(Username: "Papa", Sid: FakePc.ParentSid, SessionId: 3)));
        Assert.Equal(["✅ Das bin ich", "🔒 Nicht ich — PC sperren"], alert.Buttons.Select(b => b.Label));
        // Issue #144: the text names the button as the button reads, without "!.".
        Assert.Contains("tippe sofort auf <b>Nicht ich — PC sperren</b>. Dann sperrt der Dienst den PC.", alert.Text);

        await TelegramSide.TapAsync(server, alert, "Nicht ich");

        var command = Assert.Single(await CommandsAsync(server, pc));
        Assert.Equal((ServerCommandKind.SecurityLock, 3, FakePc.ParentSid), (command.Kind, command.SessionId!.Value, command.Sid));
        Assert.Null(command.LockSeconds);
        await pc.PostAsync(DeviceRoutes.CommandResult(command.CommandId), new ServerCommandResult(ServerCommandResult.Done));
        await TelegramSide.SendAsync(server);
        Assert.Contains("🔒 Der PC ist gesperrt", TelegramSide.Edits(server).Single());
    }

    [Fact]
    public async Task That_is_me_sends_nothing_to_the_PC()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var alert = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.AdminSignIn,
            new ParentAlertPayload(Username: "Papa", Sid: FakePc.ParentSid, SessionId: 3)));

        await TelegramSide.TapAsync(server, alert, "Das bin ich");

        Assert.Contains("Anmeldung als Administrator bestätigt", TelegramSide.Edits(server).Single());
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));
    }

    [Fact]
    public async Task The_admin_routes_do_not_send_security_lock()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var userId = await AdminSide.UserIdAsync(admin, pc);

        var response = await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { userId, kind = "security_lock", sessionId = 3 }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));
    }

    // ── 6.4 ──

    [Fact]
    public async Task An_expired_command_says_that_the_PC_was_not_reachable()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var alert = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.AdminSignIn,
            new ParentAlertPayload(Username: "Papa", Sid: FakePc.ParentSid, SessionId: 3)));
        await TelegramSide.TapAsync(server, alert, "Nicht ich");

        await TelegramSide.SendAsync(server);
        Assert.Empty(TelegramSide.Edits(server));
        server.Time.Advance(ServerCommandCheck.Lifetime + TimeSpan.FromSeconds(1));
        await TelegramSide.SendAsync(server);
        Assert.Empty(TelegramSide.Edits(server)); // a late result can still come
        server.Time.Advance(ParentalControl.Server.Telegram.TelegramSender.ResultGrace);
        await TelegramSide.SendAsync(server);

        Assert.Contains("Der PC war nicht erreichbar. Es ist nichts passiert.", TelegramSide.Edits(server).Single());
        Assert.Equal(CommandService.StateExpired, server.Database.Read(db => db.Scalar("SELECT state FROM commands")));
    }

    [Fact]
    public async Task A_late_result_after_the_expiry_still_shows()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var alert = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.AdminSignIn,
            new ParentAlertPayload(Username: "Papa", Sid: FakePc.ParentSid, SessionId: 3)));
        await TelegramSide.TapAsync(server, alert, "Nicht ich");
        var command = Assert.Single(await CommandsAsync(server, pc));

        server.Time.Advance(ServerCommandCheck.Lifetime + TimeSpan.FromSeconds(10));
        await TelegramSide.SendAsync(server);
        await pc.PostAsync(DeviceRoutes.CommandResult(command.CommandId), new ServerCommandResult(ServerCommandResult.Done));
        await TelegramSide.SendAsync(server);

        Assert.Contains("🔒 Der PC ist gesperrt", TelegramSide.Edits(server).Single());
    }

    [Fact]
    public async Task A_session_that_is_gone_says_so()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var alert = await SendAlertAsync(server, pc, TelegramSide.Alert(ParentAlertKinds.AdminSignIn,
            new ParentAlertPayload(Username: "Papa", Sid: FakePc.ParentSid, SessionId: 3)));
        await TelegramSide.TapAsync(server, alert, "Nicht ich");
        var command = Assert.Single(await CommandsAsync(server, pc));

        await pc.PostAsync(DeviceRoutes.CommandResult(command.CommandId), new ServerCommandResult(ServerCommandResult.NotSignedIn));
        await TelegramSide.SendAsync(server);

        Assert.Contains("Diese Sitzung gibt es auf dem PC nicht mehr", TelegramSide.Edits(server).Single());
    }
}
