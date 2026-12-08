using ParentalControl.Server.Data;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Tests;

/// <summary>
/// server-telegram tasks 3.1 to 3.4; spec "One poller for the token", "One Parent Chat, bound with a one-time code",
/// "Only the Parent Chat controls the bot", "Telegram texts of the server are German", "Live functions are not available".
/// </summary>
public class TelegramPollerTests
{
    private static async Task<(ServerFixture Server, HttpClient Admin)> StartWithBotAsync()
    {
        var server = await ServerFixture.StartAsync();
        var admin = await AdminSide.SignInAsync(server);
        server.BotApi.AddBot(TelegramSide.Token, TelegramSide.BotId, TelegramSide.BotName);
        await TelegramSide.PutTokenAsync(admin, TelegramSide.Token);
        server.BotApi.ClearCalls();
        return (server, admin);
    }

    // ── 3.1 ──

    [Fact]
    public async Task An_update_is_handled_one_time_across_a_restart()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        await TelegramSide.SetUpBotAsync(server, admin);
        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/help");

        await TelegramSide.PollAsync(server);
        var offset = server.Database.Read(TelegramStore.Bot).UpdateOffset;
        await server.RestartAsync();
        await TelegramSide.PollAsync(server);

        Assert.Single(server.BotApi.Sent);
        Assert.Equal(offset + 1, server.BotApi.CallsOf("getUpdates")[^1].Body["offset"]!.GetValue<long>());
    }

    [Fact]
    public async Task A_409_sets_the_German_error_and_waits_at_least_60_seconds()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        server.BotApi.GetUpdatesStatus = 409;

        var first = await TelegramSide.PollAsync(server);
        var second = await TelegramSide.PollAsync(server);

        Assert.Equal(TelegramErrors.Conflict, first.State);
        Assert.True(first.Wait >= TimeSpan.FromSeconds(60));
        Assert.Equal("waiting", second.State);
        Assert.Single(server.BotApi.CallsOf("getUpdates"));
        Assert.DoesNotContain(server.BotApi.Calls, c => c.Method is "deleteWebhook" or "setWebhook");
        var state = await TelegramSide.StateAsync(admin);
        Assert.Contains("Ein anderes Programm fragt diesen Bot ab (Telegram 409)", state.GetProperty("lastError").GetString());

        // The next 409 waits longer, at most 10 minutes; then a good answer clears the error.
        server.Time.Advance(first.Wait);
        var third = await TelegramSide.PollAsync(server);
        Assert.True(third.Wait > first.Wait);
        server.BotApi.GetUpdatesStatus = null;
        server.Time.Advance(third.Wait);
        Assert.Equal("ok", (await TelegramSide.PollAsync(server)).State);
        Assert.Null(server.Database.Read(TelegramStore.Bot).LastError);
    }

    [Fact]
    public async Task A_401_stops_the_poller_until_a_new_token()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        server.BotApi.GetUpdatesStatus = 401;

        await TelegramSide.PollAsync(server);
        Assert.Equal(PollOutcome.NoToken, await TelegramSide.PollAsync(server));
        Assert.Single(server.BotApi.CallsOf("getUpdates"));

        server.BotApi.GetUpdatesStatus = null;
        await TelegramSide.PutTokenAsync(admin, TelegramSide.Token);
        Assert.Equal("ok", (await TelegramSide.PollAsync(server)).State);
    }

    [Fact]
    public async Task A_network_error_waits_and_changes_no_data()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        server.BotApi.NetworkDown = true;

        var outcome = await TelegramSide.PollAsync(server);

        Assert.Equal(TelegramErrors.Network, outcome.State);
        Assert.True(outcome.Wait >= TimeSpan.FromSeconds(5));
        Assert.Equal(0, server.Database.Read(TelegramStore.Bot).UpdateOffset);
    }

    // ── 3.2 ──

    [Fact]
    public async Task A_private_chat_binds_with_a_valid_code()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        var response = await admin.PostAsync(TelegramSide.Path + "/binding-code", null);
        var json = await ServerFixture.ReadJsonAsync(response);
        var code = json.GetProperty("code").GetString()!;
        Assert.Equal(8, code.Length);
        Assert.Equal($"https://t.me/{TelegramSide.BotName}?start={code}", json.GetProperty("deepLink").GetString());
        Assert.Equal("/start " + code, json.GetProperty("command").GetString());

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start " + code, firstName: "<b>Mama</b>");
        await TelegramSide.PollAsync(server);

        var bot = server.Database.Read(TelegramStore.Bot);
        Assert.Equal(TelegramSide.ParentChat, bot.ChatId);
        Assert.Equal("Dieser Chat ist jetzt mit dem Parental-Control-Server verbunden.", Assert.Single(server.BotApi.Sent).Text);
        var state = await TelegramSide.StateAsync(admin);
        Assert.True(state.GetProperty("chatBound").GetBoolean());
        Assert.Equal("<b>Mama</b>", state.GetProperty("chatTitle").GetString());
        Assert.Equal(1, AdminSide.AuditCount(server, "telegram.chat_bound"));

        // The code is used up.
        server.BotApi.QueueMessage(5555, "/start " + code);
        await TelegramSide.PollAsync(server);
        Assert.Equal(TelegramSide.ParentChat, server.Database.Read(TelegramStore.Bot).ChatId);
    }

    [Fact]
    public async Task A_group_chat_does_not_bind_and_the_code_stays_valid()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        var code = await TelegramSide.NewBindingCodeAsync(admin);

        server.BotApi.QueueMessage(-100777, "/start " + code, chatType: "group");
        await TelegramSide.PollAsync(server);
        Assert.Null(server.Database.Read(TelegramStore.Bot).ChatId);
        Assert.Contains("privater Chat", server.BotApi.Sent.Single().Text);

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start " + code);
        await TelegramSide.PollAsync(server);
        Assert.Equal(TelegramSide.ParentChat, server.Database.Read(TelegramStore.Bot).ChatId);
    }

    [Fact]
    public async Task An_expired_code_does_not_bind()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        var code = await TelegramSide.NewBindingCodeAsync(admin);
        server.Time.Advance(TimeSpan.FromMinutes(11));

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start " + code);
        await TelegramSide.PollAsync(server);

        Assert.Null(server.Database.Read(TelegramStore.Bot).ChatId);
        Assert.Contains("falsch, abgelaufen", server.BotApi.Sent.Single().Text);
    }

    [Fact]
    public async Task The_21st_wrong_code_in_one_hour_is_ignored()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        for (var i = 0; i < 20; i++)
            server.BotApi.QueueMessage(9000 + i, "/start WRONG" + i);
        await TelegramSide.PollAsync(server);
        Assert.Equal(20, server.BotApi.Sent.Count);

        var code = await TelegramSide.NewBindingCodeAsync(admin);
        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start " + code);
        await TelegramSide.PollAsync(server);

        Assert.Null(server.Database.Read(TelegramStore.Bot).ChatId);
        Assert.Equal(20, server.BotApi.Sent.Count);

        // After the hour the valid code works again.
        server.Time.Advance(TimeSpan.FromMinutes(61));
        var later = await TelegramSide.NewBindingCodeAsync(admin);
        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start " + later);
        await TelegramSide.PollAsync(server);
        Assert.Equal(TelegramSide.ParentChat, server.Database.Read(TelegramStore.Bot).ChatId);
    }

    [Fact]
    public async Task A_new_binding_replaces_the_old_chat_and_tells_it()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        await TelegramSide.SetUpBotAsync(server, admin);
        var code = await TelegramSide.NewBindingCodeAsync(admin);

        server.BotApi.QueueMessage(7777, "/start " + code);
        await TelegramSide.PollAsync(server);

        Assert.Equal(7777, server.Database.Read(TelegramStore.Bot).ChatId);
        Assert.Contains(server.BotApi.Sent, c => c.ChatId == TelegramSide.ParentChat && c.Text == "Dieser Chat ist nicht mehr verbunden.");
    }

    // ── 3.3 ──

    [Fact]
    public async Task A_tap_or_a_command_from_another_chat_changes_nothing()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        await TelegramSide.SetUpBotAsync(server, admin);
        using var pc = await AdminSide.PairAsync(server, admin);
        await TelegramSide.PostRequestAsync(pc, TelegramSide.Extension(1));
        await TelegramSide.SendAsync(server);
        var card = server.BotApi.Sent.Single();
        server.BotApi.ClearCalls();

        await TelegramSide.TapAsync(server, card, "+30", chatId: 6666);
        server.BotApi.QueueMessage(6666, "/status");
        await TelegramSide.PollAsync(server);

        Assert.Equal("Nicht erlaubt.", Assert.Single(TelegramSide.Answers(server)));
        Assert.Empty(server.BotApi.Sent);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
        Assert.Equal("pending", server.Database.Read(db => db.Scalar("SELECT state FROM grace_requests")));
    }

    // ── 3.4 ──

    [Theory]
    [InlineData("/capture")]
    [InlineData("/ask Kid Hausaufgaben?")]
    [InlineData("/capture@pc_test_bot Kid")]
    public async Task Capture_and_ask_are_not_available_and_send_nothing_to_a_device(string text)
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        await TelegramSide.SetUpBotAsync(server, admin);
        using var pc = await AdminSide.PairAsync(server, admin);

        server.BotApi.QueueMessage(TelegramSide.ParentChat, text);
        await TelegramSide.PollAsync(server);

        Assert.Equal("Diese Funktion gibt es für einen PC im Server-Modus noch nicht. Sie kommt mit einer späteren Version.",
            server.BotApi.Sent.Single().Text);
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));
    }

    [Fact]
    public async Task Help_lists_the_commands_in_German_and_start_shows_the_menu()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        await TelegramSide.SetUpBotAsync(server, admin);

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/help");
        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/start");
        await TelegramSide.PollAsync(server);

        Assert.Equal(2, server.BotApi.Sent.Count);
        var help = server.BotApi.Sent[0];
        Assert.Equal("HTML", help.ParseMode);
        Assert.Contains("Befehle:", help.Text);
        Assert.Contains("<code>/status</code>", help.Text);
        Assert.Contains("<code>/break</code>", help.Text);
        Assert.Contains("<code>/menu</code>", help.Text);
        // telegram-menu: /start of the bound chat shows the Parent Menu.
        Assert.Contains("Was möchtest du tun?", server.BotApi.Sent[1].Text);
    }

    [Fact]
    public async Task An_update_that_fails_still_moves_the_offset()
    {
        var (server, admin) = await StartWithBotAsync();
        await using var _ = server;
        using var __ = admin;
        await TelegramSide.SetUpBotAsync(server, admin);
        // A tap on a ticket that does not exist, and bad callback data: both get an answer and the offset moves on.
        server.BotApi.QueueCallback(TelegramSide.ParentChat, 1, "t:999:m30");
        server.BotApi.QueueCallback(TelegramSide.ParentChat, 1, "approve:1:30");
        await TelegramSide.PollAsync(server);
        var offset = server.Database.Read(TelegramStore.Bot).UpdateOffset;
        await TelegramSide.PollAsync(server);

        Assert.Equal(["Dieser Knopf ist abgelaufen.", "Ungültiger Befehl."], TelegramSide.Answers(server));
        Assert.Equal(offset, server.Database.Read(TelegramStore.Bot).UpdateOffset);
        Assert.Equal(offset + 1, server.BotApi.CallsOf("getUpdates")[^1].Body["offset"]!.GetValue<long>());
    }
}
