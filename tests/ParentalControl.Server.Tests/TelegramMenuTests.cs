using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ParentalControl.Domain.ParentMenu;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Tests;

/// <summary>telegram-menu task 2.5: the command list and the Parent Menu of the server bot, with the fake Bot API.</summary>
public class TelegramMenuTests
{
    /// <summary>19:30 in the Control Time Zone of the fake PC (UTC+1 in December).</summary>
    private static readonly DateTimeOffset Evening = new(2026, 12, 1, 18, 30, 0, TimeSpan.Zero);

    private const string SecondSid = "S-1-5-21-1000-2000-3000-1099";

    private static async Task<(ServerFixture Server, HttpClient Admin, FakePc Pc)> StartAsync()
    {
        var server = await ServerFixture.StartAsync();
        server.Time.SetUtcNow(Evening);
        var admin = await AdminSide.SignInAsync(server);
        await TelegramSide.SetUpBotAsync(server, admin);
        var pc = await AdminSide.PairAsync(server, admin);
        SetUp(server, pc, "20:00");
        server.BotApi.ClearCalls();
        return (server, admin, pc);
    }

    /// <summary>The Kid with only a base limit of 90 minutes from 08:00 to <paramref name="end"/>.</summary>
    private static PolicyUserRow SetUp(ServerFixture server, FakePc pc, string end) => server.Database.Write(db =>
    {
        var user = PolicyRepository.GetUserBySid(db, pc.DeviceId, FakePc.KidSid)!;
        db.Execute("DELETE FROM schedule_days WHERE user_id = $id", ("$id", user.Id));
        db.Execute("DELETE FROM schedule_exceptions WHERE user_id = $id", ("$id", user.Id));
        PolicyRepository.SetLimit(db, user.Id, new PolicyLimit(90, "08:00", end));
        return user;
    });

    private static DateOnly Today(ServerFixture server) => DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow());

    private static PolicyScheduleException? ExceptionOfToday(ServerFixture server, FakePc pc) =>
        AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid).ScheduleExceptions
            .SingleOrDefault(e => e.Date == Today(server));

    /// <summary>Sends a command and returns the sent message.</summary>
    private static async Task<BotCall> CommandAsync(ServerFixture server, string text)
    {
        server.BotApi.ClearCalls();
        server.BotApi.QueueMessage(TelegramSide.ParentChat, text);
        await TelegramSide.PollAsync(server);
        return Assert.Single(server.BotApi.Sent);
    }

    /// <summary>The message id of a menu message: from the edit body, else from the ticket of its first menu button.</summary>
    private static long MessageIdOf(ServerFixture server, BotCall message)
    {
        if (message.Body["message_id"]?.GetValue<long>() is { } id)
            return id;
        var data = message.Buttons.First(b => b.Data.StartsWith(MenuKeyboard.Prefix, StringComparison.Ordinal)).Data;
        return server.Database.Read(db => db.ScalarLong("SELECT chat_message_id FROM telegram_tickets WHERE ticket_id = $id",
            ("$id", long.Parse(data.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture))))!.Value;
    }

    /// <summary>Taps the button with <paramref name="label"/> and returns the edit of the menu message.</summary>
    private static async Task<BotCall> TapAsync(ServerFixture server, BotCall message, string label, long chatId = TelegramSide.ParentChat)
    {
        server.BotApi.ClearCalls();
        server.BotApi.QueueCallback(chatId, MessageIdOf(server, message), TelegramSide.Button(message, label));
        await TelegramSide.PollAsync(server);
        Assert.Empty(server.BotApi.Sent);
        return server.BotApi.CallsOf("editMessageText").Last();
    }

    private static List<string> Labels(BotCall message) => message.Buttons.Select(b => b.Label).ToList();

    private static long Commands(ServerFixture server) => server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands"))!.Value;

    // ── The command list (design D2) ──

    [Fact]
    public async Task The_binding_sets_the_command_list_and_the_menu_button_for_the_chat_only()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        server.BotApi.AddBot(TelegramSide.Token, TelegramSide.BotId, TelegramSide.BotName);
        Assert.Equal(HttpStatusCode.OK, (await TelegramSide.PutTokenAsync(admin, TelegramSide.Token)).StatusCode);
        Assert.Empty(server.BotApi.CallsOf("setMyCommands"));

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start " + await TelegramSide.NewBindingCodeAsync(admin));
        await TelegramSide.PollAsync(server);

        var set = Assert.Single(server.BotApi.CallsOf("setMyCommands"));
        Assert.Equal("chat", set.Body["scope"]!["type"]!.GetValue<string>());
        Assert.Equal(TelegramSide.ParentChat, set.Body["scope"]!["chat_id"]!.GetValue<long>());
        Assert.Equal(["menu", "status", "zeit", "schlafenszeit", "pausen", "sperren", "break", "help"],
            set.Body["commands"]!.AsArray().Select(c => c!["command"]!.GetValue<string>()));
        Assert.All(set.Body["commands"]!.AsArray(), c => Assert.False(string.IsNullOrWhiteSpace(c!["description"]!.GetValue<string>())));
        var button = Assert.Single(server.BotApi.CallsOf("setChatMenuButton"));
        Assert.Equal(TelegramSide.ParentChat, button.ChatId);
        Assert.Equal("commands", button.Body["menu_button"]!["type"]!.GetValue<string>());

        // One time for each pair of bot and chat.
        await TelegramSide.PollAsync(server);
        Assert.Single(server.BotApi.CallsOf("setMyCommands"));
    }

    [Fact]
    public async Task A_new_binding_removes_the_list_of_the_old_chat()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        await TelegramSide.SetUpBotAsync(server, admin);

        server.BotApi.QueueMessage(5555, "/start " + await TelegramSide.NewBindingCodeAsync(admin));
        await TelegramSide.PollAsync(server);

        var delete = Assert.Single(server.BotApi.CallsOf("deleteMyCommands"));
        Assert.Equal(TelegramSide.ParentChat, delete.Body["scope"]!["chat_id"]!.GetValue<long>());
        Assert.Equal(5555, server.BotApi.CallsOf("setMyCommands").Single().Body["scope"]!["chat_id"]!.GetValue<long>());
    }

    [Fact]
    public async Task A_refused_list_does_not_stop_the_bot_and_comes_again_later()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        server.BotApi.RefuseCommands = true;
        await TelegramSide.SetUpBotAsync(server, admin);

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/menu");
        await TelegramSide.PollAsync(server);
        Assert.Contains("Was möchtest du tun?", Assert.Single(server.BotApi.Sent).Text);
        Assert.Empty(server.BotApi.CallsOf("setMyCommands"));

        server.BotApi.RefuseCommands = false;
        server.Time.Advance(TelegramBot.CommandsRetryDelay + TimeSpan.FromSeconds(1));
        await TelegramSide.PollAsync(server);
        Assert.Single(server.BotApi.CallsOf("setMyCommands"));
    }

    // ── The Parent Menu ──

    [Fact]
    public async Task Menu_and_start_show_the_five_buttons_and_end_break_only_while_a_break_runs()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var menu = await CommandAsync(server, "/menu");
        Assert.Equal("HTML", menu.ParseMode);
        Assert.Equal(["📊 Status", "➕ Zeit geben", "🌙 Schlafenszeit", "⏸ Pausen heute aus", "🔒 PC sperren"], Labels(menu));
        Assert.All(menu.Buttons, b => Assert.StartsWith("m:", b.Data));

        var now = server.Time.GetUtcNow();
        server.Database.Write(db => db.Execute(
            "INSERT INTO break_notices (device_id, sid, username, started_utc, ends_utc) VALUES ($d, $s, 'Kid', $start, $end)",
            ("$d", pc.DeviceId), ("$s", FakePc.KidSid), ("$start", DbSession.Time(now)), ("$end", DbSession.Time(now.AddMinutes(10)))));
        var start = await CommandAsync(server, "/start");
        Assert.Contains("⏹ Pause beenden", Labels(start));

        var breaks = await TapAsync(server, start, "Pause beenden");
        Assert.Contains("Pause bis", breaks.Text);
        Assert.Equal(["▶️ Pause von Kid beenden", MenuTexts.BackButton], Labels(breaks));
        Assert.StartsWith("t:", breaks.Buttons[0].Data);
    }

    [Fact]
    public async Task Zeit_geben_grants_minutes_with_a_revision_and_edits_the_message()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var revision = AdminSide.NewestRevision(server, pc);

        var menu = await CommandAsync(server, "/menu");
        var time = await TapAsync(server, menu, "Zeit geben");
        Assert.Equal(MessageIdOf(server, menu), time.Body["message_id"]!.GetValue<long>());
        Assert.Equal(["+15 Min.", "+30 Min.", "+60 Min.", MenuTexts.BackButton], Labels(time));
        Assert.Contains("Kinder-PC", time.Text);

        var result = await TapAsync(server, time, "+30 Min.");
        Assert.Contains("✅ +30 Min. für heute gegeben.", result.Text);
        Assert.Equal([MenuTexts.BackButton], Labels(result));
        var grant = Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);
        Assert.Equal(30, grant.Minutes);
        Assert.True(AdminSide.NewestRevision(server, pc) > revision);
        Assert.Equal(1, AdminSide.AuditCount(server, "telegram.menu"));

        var home = await TapAsync(server, result, "Zurück");
        Assert.Contains("Was möchtest du tun?", home.Text);
    }

    [Fact]
    public async Task Zeit_geben_moves_the_end_in_the_same_revision_and_names_it()
    {
        // grant-moves-end-by-grant: 90 minutes left at 19:30 and +30. The time ends at 19:30 + 120 + 30 = 22:00 with the
        // Break Rule 45/10 of the Pairing, but the end moves only by the grant: the end 20:00, plus 30, plus one Break of
        // 10 minutes for the running cycle = 20:40.
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var revision = AdminSide.NewestRevision(server, pc);

        var menu = await CommandAsync(server, "/menu");
        var time = await TapAsync(server, menu, "Zeit geben");
        var result = await TapAsync(server, time, "+30 Min.");

        Assert.Contains("✅ +30 Min. für heute gegeben. Heute bis 20:40 Uhr.", result.Text);
        Assert.Equal(revision + 1, AdminSide.NewestRevision(server, pc));
        Assert.Equal(30, Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants).Minutes);
        Assert.Equal(new PolicyScheduleException(Today(server), 90, "08:00", "20:40"), ExceptionOfToday(server, pc));
    }

    [Fact]
    public async Task Zeit_geben_with_time_that_fits_keeps_the_end()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, "23:00");

        var menu = await CommandAsync(server, "/menu");
        var time = await TapAsync(server, menu, "Zeit geben");
        var result = await TapAsync(server, time, "+15 Min.");

        Assert.Contains("✅ +15 Min. für heute gegeben.", result.Text);
        Assert.DoesNotContain("Heute bis", result.Text);
        Assert.Null(ExceptionOfToday(server, pc));
    }

    [Fact]
    public async Task Schlafenszeit_moves_the_end_and_asks_before_kein_ende_heute()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var bedtime = await CommandAsync(server, "/schlafenszeit");
        Assert.Contains("Heute bis 20:00 Uhr", bedtime.Text);
        var plus = await TapAsync(server, bedtime, "+30 Min.");
        Assert.Contains("✅ Heute bis 20:30 Uhr", plus.Text);
        Assert.Equal(new PolicyScheduleException(Today(server), 90, "08:00", "20:30"), ExceptionOfToday(server, pc));

        var again = await CommandAsync(server, "/schlafenszeit");
        var question = await TapAsync(server, again, "Kein Ende heute");
        Assert.Contains("Wirklich kein Ende heute", question.Text);
        Assert.Equal("20:30", ExceptionOfToday(server, pc)!.ScheduleEnd);
        var confirmed = await TapAsync(server, question, "Ja, kein Ende heute");
        Assert.Contains("Heute bis 23:59 Uhr", confirmed.Text);
        Assert.Equal("23:59", ExceptionOfToday(server, pc)!.ScheduleEnd);

        // At 23:59 the command is refused and nothing changes.
        var revision = AdminSide.NewestRevision(server, pc);
        var third = await CommandAsync(server, "/schlafenszeit");
        var refused = await TapAsync(server, third, "+30 Min.");
        Assert.Contains(Domain.Schedule.TodayTelegramTexts.AlreadyNoEnd, refused.Text);
        Assert.Equal(revision, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task Pausen_needs_the_feature_and_turns_the_breaks_off()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var old = await CommandAsync(server, "/pausen");
        Assert.Contains("aktualisiere", old.Text);
        Assert.Equal([MenuTexts.BackButton], Labels(old));

        Assert.Equal(HttpStatusCode.OK, (await pc.PollAsync(0, PolicyFeatures.BreaksOffToday)).StatusCode);
        var breaks = await CommandAsync(server, "/pausen");
        var off = await TapAsync(server, breaks, "Pausen heute aus");
        Assert.Contains("Pausen heute: aus", off.Text);
        Assert.Equal(Today(server), AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid).BreaksOffDate);

        var again = await CommandAsync(server, "/pausen");
        Assert.Contains("Pausen wieder an", Labels(again));
    }

    [Fact]
    public async Task Sperren_asks_then_sends_one_lock_and_shows_the_result_with_back()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var question = await CommandAsync(server, "/sperren");
        Assert.Contains("jetzt sperren?", question.Text);
        Assert.Contains("15 Sekunden", question.Text);
        Assert.Equal(0, Commands(server));

        // Two deliveries of the same "Ja": one lock only (design D8).
        server.BotApi.ClearCalls();
        var data = TelegramSide.Button(question, "Ja, jetzt sperren");
        var messageId = MessageIdOf(server, question);
        server.BotApi.QueueCallback(TelegramSide.ParentChat, messageId, data);
        server.BotApi.QueueCallback(TelegramSide.ParentChat, messageId, data);
        await TelegramSide.PollAsync(server);
        Assert.Equal(1, Commands(server));
        Assert.Equal([MenuTexts.Sending.Replace("⏳ ", "", StringComparison.Ordinal), MenuTexts.Stale],
            TelegramSide.Answers(server).Select(a => a.Replace("⏳ ", "", StringComparison.Ordinal)));

        var poll = await FakePc.ReadPollAsync(await pc.PollAsync(1));
        var log = new MemoryCommandLogForServer();
        var command = ServerCommandCheck.Check(poll.Commands.Single().Document, poll.Commands.Single().Signature, pc.ServerKey, pc.DeviceId,
            server.Time.GetUtcNow(), log).Command!;
        Assert.Equal(ServerCommandKind.Lock, command.Kind);
        Assert.Equal(15, command.LockSeconds);
        Assert.Equal(FakePc.KidSid, command.Sid);
        Assert.Null(command.Message);

        await pc.PostAsync(DeviceRoutes.CommandResult(command.CommandId), new ServerCommandResult(ServerCommandResult.Done));
        server.BotApi.ClearCalls();
        await TelegramSide.SendAsync(server);
        var result = server.BotApi.CallsOf("editMessageText").Single();
        Assert.Contains("Der PC von Kid ist gesperrt.", result.Text);
        Assert.Equal([MenuTexts.BackButton], Labels(result));
        var home = await TapAsync(server, result, "Zurück");
        Assert.Contains("Was möchtest du tun?", home.Text);
    }

    [Fact]
    public async Task A_lock_of_an_offline_PC_says_that_it_was_not_reachable()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var question = await CommandAsync(server, "/sperren");
        await TapAsync(server, question, "Ja, jetzt sperren");

        server.Time.Advance(TimeSpan.FromMinutes(4));
        server.BotApi.ClearCalls();
        await TelegramSide.SendAsync(server);
        Assert.Contains(ServerTelegramTexts.NotReachable, server.BotApi.CallsOf("editMessageText").Single().Text);
    }

    [Fact]
    public async Task Two_PCs_and_two_children_are_chosen_first()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        using var second = await AdminSide.PairAsync(server, admin, "Zweiter-PC");
        server.Database.Write(db => db.Execute(
            "INSERT INTO policy_users (device_id, sid, display_name, is_restricted) VALUES ($d, $s, 'Lena', 1)", ("$d", pc.DeviceId), ("$s", SecondSid)));

        var status = await CommandAsync(server, "/menu");
        var statusPick = await TapAsync(server, status, "Status");
        Assert.Equal(["Kinder-PC", "Zweiter-PC", "Alle", MenuTexts.BackButton], Labels(statusPick));
        var all = await TapAsync(server, statusPick, "Alle");
        Assert.Contains("Kinder-PC", all.Text);
        Assert.Contains("Zweiter-PC", all.Text);

        var menu = await CommandAsync(server, "/zeit");
        Assert.Equal(["Kinder-PC", "Zweiter-PC", MenuTexts.BackButton], Labels(menu));
        var children = await TapAsync(server, menu, "Kinder-PC");
        Assert.Equal(["Kid", "Lena", MenuTexts.BackButton], Labels(children));
        var time = await TapAsync(server, children, "Lena");
        Assert.Contains("für Lena", time.Text);
        await TapAsync(server, time, "+15 Min.");
        var grant = Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);
        Assert.Equal(SecondSid, grant.Sid);
    }

    [Fact]
    public async Task A_tap_from_another_chat_is_not_allowed()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var time = await CommandAsync(server, "/zeit");

        server.BotApi.ClearCalls();
        server.BotApi.QueueCallback(777, MessageIdOf(server, time), TelegramSide.Button(time, "+60 Min."));
        await TelegramSide.PollAsync(server);

        Assert.Equal("Nicht erlaubt.", TelegramSide.Answers(server).Single());
        Assert.Empty(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);
        Assert.Empty(server.BotApi.CallsOf("editMessageText"));

        // A /menu from another chat gets no answer.
        server.BotApi.QueueMessage(777, "/menu");
        await TelegramSide.PollAsync(server);
        Assert.Empty(server.BotApi.Sent);
    }

    [Fact]
    public async Task Stale_menus_run_nothing_and_show_a_fresh_main_menu()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        // An earlier state: the message is already the time screen.
        var menu = await CommandAsync(server, "/menu");
        await TapAsync(server, menu, "Zeit geben");
        var stale = await TapAsync(server, menu, "Schlafenszeit");
        Assert.Contains("Was möchtest du tun?", stale.Text);
        Assert.Equal(MenuTexts.Stale, TelegramSide.Answers(server).Single());

        // An expired menu.
        var time = await CommandAsync(server, "/zeit");
        server.Time.Advance(TimeSpan.FromHours(2));
        var expired = await TapAsync(server, time, "+60 Min.");
        Assert.Contains("Was möchtest du tun?", expired.Text);
        Assert.Equal(MenuTexts.Stale, TelegramSide.Answers(server).Single());
        Assert.Empty(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);

        // A ticket that is gone.
        server.BotApi.ClearCalls();
        server.BotApi.QueueCallback(TelegramSide.ParentChat, 1, "m:999999:h");
        await TelegramSide.PollAsync(server);
        Assert.Equal(MenuTexts.Stale, TelegramSide.Answers(server).Single());
        Assert.Contains("Was möchtest du tun?", server.BotApi.CallsOf("editMessageText").Single().Text);
    }

    [Fact]
    public async Task Callback_data_stays_short_and_carries_no_name()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        using var second = await AdminSide.PairAsync(server, admin, new string('P', 64));
        var longName = new string('K', 64);
        server.Database.Write(db => db.Execute(
            "INSERT INTO policy_users (device_id, sid, display_name, is_restricted) VALUES ($d, $s, $n, 1)",
            ("$d", pc.DeviceId), ("$s", SecondSid), ("$n", longName)));

        var menu = await CommandAsync(server, "/sperren");
        var children = await TapAsync(server, menu, "Kinder-PC");
        var question = await TapAsync(server, children, longName);
        foreach (var message in new[] { menu, children, question })
        {
            Assert.All(message.Buttons, b =>
            {
                Assert.True(Encoding.UTF8.GetByteCount(b.Data) <= 64, b.Data);
                Assert.DoesNotContain("KKKK", b.Data);
                Assert.DoesNotContain("PPPP", b.Data);
                Assert.DoesNotContain("Kinder", b.Data);
            });
        }
    }

    [Fact]
    public async Task An_edit_with_the_same_content_sends_no_plain_text_copy()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var menu = await CommandAsync(server, "/menu");
        server.BotApi.NotModified = true;

        await TapAsync(server, menu, "Zeit geben");

        var edit = Assert.Single(server.BotApi.CallsOf("editMessageText"));
        Assert.Equal("HTML", edit.ParseMode);
    }

    [Fact]
    public async Task Help_names_the_menu_and_old_commands_keep_working()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var help = await CommandAsync(server, "/help");
        Assert.Contains("<code>/menu</code>", help.Text);
        Assert.Contains("<code>/sperren</code>", help.Text);
        var today = await CommandAsync(server, "/heute");
        Assert.Contains(Domain.Schedule.TodayTelegramTexts.NoEndButton, Labels(today));
        Assert.All(today.Buttons, b => Assert.StartsWith("t:", b.Data));
    }
}
