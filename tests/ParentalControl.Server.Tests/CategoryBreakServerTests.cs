using System.Net;
using System.Text.Json;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Change category-breaks, tasks 6.2 to 6.6: the features of each device, the Category Break Rules in the revision with
/// the guard key, the admin routes, the Telegram button and the device list.
/// </summary>
public class CategoryBreakServerTests
{
    private const string Features = PolicyFeatures.CategoryBreaks;

    private static async Task<(ServerFixture Server, HttpClient Admin, FakePc Pc)> StartAsync(bool bot = false, PolicyContent? policy = null)
    {
        var server = await ServerFixture.StartAsync();
        var admin = await AdminSide.SignInAsync(server);
        if (bot)
            await TelegramSide.SetUpBotAsync(server, admin);
        var pc = await AdminSide.PairAsync(server, admin, policy: policy);
        return (server, admin, pc);
    }

    /// <summary>One poll that ends at once: the server has revision 1 after the Pairing, so after=0 answers with it.</summary>
    private static async Task PollAsync(FakePc pc, string? features)
    {
        var response = features is null ? await pc.PollAsync(0) : await pc.PollAsync(0, features);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static string Path(FakePc pc, long user, string category, string suffix = "") =>
        AdminSide.DevicePath(pc, $"/category-breaks/{user}/{category}{suffix}");

    private static StringContent Rule(bool enabled, int use = 60, int brk = 15) =>
        ServerFixture.Json(new { enabled, useMinutes = use, breakMinutes = brk });

    private static IReadOnlyList<string> StoredFeatures(ServerFixture server, FakePc pc) =>
        server.Database.Read(db => Devices.DeviceRepository.PolicyFeaturesOf(db, pc.DeviceId));

    // ── 6.2 The features of a device ──

    [Fact]
    public async Task A_valid_poll_stores_the_features_and_a_poll_without_them_clears_them()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        Assert.Empty(StoredFeatures(server, pc));

        await PollAsync(pc, Features);
        Assert.Equal([Features], StoredFeatures(server, pc));

        // Spec "PC downgraded": a poll without the parameter clears the features.
        await PollAsync(pc, null);
        Assert.Empty(StoredFeatures(server, pc));
    }

    [Fact]
    public async Task A_poll_with_a_wrong_signature_does_not_change_the_features()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, Features);

        // The signature covers the target without features; the request names none: the server refuses it (401).
        var request = pc.Signed(HttpMethod.Get, DeviceRoutes.PollAfter(0, Features));
        request.RequestUri = new Uri(DeviceRoutes.PollAfter(0), UriKind.Relative);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.Client.SendAsync(request)).StatusCode);
        Assert.Equal([Features], StoredFeatures(server, pc));

        // An unsigned request changes nothing either.
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.Client.GetAsync(DeviceRoutes.PollAfter(0))).StatusCode);
        Assert.Equal([Features], StoredFeatures(server, pc));
    }

    [Fact]
    public async Task The_server_names_category_breaks_in_its_features()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var response = await pc.PollAsync(0, Features);
        var poll = await FakePc.ReadPollAsync(response);
        Assert.Contains(TelegramRoutes.FeatureCategoryBreaks, poll.Features!);
        Assert.Contains(TelegramRoutes.FeatureCategoryBreaks, TelegramRoutes.ParseFeatures(response.Headers.GetValues(TelegramRoutes.FeaturesHeader).Single()));
    }

    // ── 6.3 and 6.4 The rules, the guard key and the routes ──

    [Fact]
    public async Task Rule_on_gives_the_guard_key_and_only_this_device_a_revision()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        using var other = await AdminSide.PairAsync(server, admin, "Zweiter-PC");
        await PollAsync(pc, Features);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var put = await admin.PutAsync(Path(pc, kid, "Games"), Rule(true));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        // Spec "Rule on" and "Parent sets a Games break on the server".
        var document = AdminSide.NewestDocument(server, pc);
        Assert.Equal(2, document.Revision);
        Assert.Equal([new PolicyCategoryBreakRule("Games", true, 60, 15)], document.Policy.Users.Single(u => u.Sid == FakePc.KidSid).CategoryBreakRules);
        Assert.Equal("category_breaks", document.Policy.Settings[PolicySettings.RequiresKey]);
        Assert.Equal(1, AdminSide.NewestRevision(server, other));
        Assert.Empty(AdminSide.NewestDocument(server, other).Policy.Users.Single(u => u.Sid == FakePc.KidSid).CategoryBreakRules!);
        Assert.False(server.Database.Read(db => Policy.PolicyRepository.Settings(db)).ContainsKey(PolicySettings.RequiresKey));
        Assert.Equal(1, AdminSide.AuditCount(server, "category_break_rule"));

        // Spec "All rules off": the next revision has no guard key.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(Path(pc, kid, "Games"), Rule(false))).StatusCode);
        var off = AdminSide.NewestDocument(server, pc);
        Assert.DoesNotContain(PolicySettings.RequiresKey, off.Policy.Settings.Keys);
        Assert.False(off.Policy.Users.Single(u => u.Sid == FakePc.KidSid).CategoryBreakRules!.Single().Enabled);
    }

    [Fact]
    public async Task Each_revision_has_the_field_also_as_an_empty_list()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var document = AdminSide.NewestDocument(server, pc);
        Assert.All(document.Policy.Users, u => Assert.NotNull(u.CategoryBreakRules));
        Assert.DoesNotContain(PolicySettings.RequiresKey, document.Policy.Settings.Keys);
    }

    [Fact]
    public async Task Pairing_keeps_the_rules_of_the_PC()
    {
        // Spec "Pairing keeps the rules of the PC": revision 1 has the Games rule, with the guard key.
        var policy = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));
        policy = policy with
        {
            Users = [policy.Users[0] with { CategoryBreakRules = [new PolicyCategoryBreakRule("Games", true, 60, 15)] }, policy.Users[1]],
        };
        var (server, admin, pc) = await StartAsync(policy: policy);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var first = AdminSide.NewestDocument(server, pc);
        Assert.Equal(1, first.Revision);
        Assert.Equal([new PolicyCategoryBreakRule("Games", true, 60, 15)], first.Policy.Users.Single(u => u.Sid == FakePc.KidSid).CategoryBreakRules);
        Assert.Equal("category_breaks", first.Policy.Settings[PolicySettings.RequiresKey]);
        Assert.Null(PolicyContentComparer.FirstDifference(policy, first.Policy));
    }

    [Fact]
    public async Task Older_PC_gets_409_with_the_German_text_and_nothing_is_stored()
    {
        // Spec "Older PC": the device polls without the parameter.
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, null);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var refused = await admin.PutAsync(Path(pc, kid, "Games"), Rule(true));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC.",
            (await ServerFixture.ReadJsonAsync(refused)).GetProperty("error").GetString());
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));

        // A rule that is off is accepted for it.
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(Path(pc, kid, "Games"), Rule(false))).StatusCode);

        // Spec "PC updated".
        await PollAsync(pc, Features);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(Path(pc, kid, "Games"), Rule(true))).StatusCode);
    }

    [Fact]
    public async Task The_routes_refuse_bad_values_and_answer_with_the_shape_of_the_PC()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, Features);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        var parent = await AdminSide.UserIdAsync(admin, pc, FakePc.ParentSid);

        foreach (var (category, body) in new[]
                 {
                     ("Games", Rule(true, 9)), ("Games", Rule(true, 241)), ("Games", Rule(true, 60, 4)), ("Games", Rule(true, 60, 121)),
                     ("System", Rule(true)), ("School", Rule(true)), ("Games", ServerFixture.Json(new { enabled = true })),
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(Path(pc, kid, category), body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync(Path(pc, parent, "Games"), Rule(true))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync(Path(pc, 999999, "Games"), Rule(true))).StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));

        // The response of a PUT is the category item of the PC: category, enabled, useMinutes, breakMinutes, playMinutes, breakEndsAt.
        var put = await ServerFixture.ReadJsonAsync(await admin.PutAsync(Path(pc, kid, "video"), Rule(true, 45, 10)));
        Assert.Equal(["category", "enabled", "useMinutes", "breakMinutes", "playMinutes", "breakEndsAt", "breakPointMinutes", "todayPlan"], put.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Video", put.GetProperty("category").GetString());
        Assert.Equal(0, put.GetProperty("playMinutes").GetInt32());
        Assert.Equal(JsonValueKind.Null, put.GetProperty("breakEndsAt").ValueKind);

        var list = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/category-breaks"));
        var item = Assert.Single(list.EnumerateArray());
        Assert.Equal(["userId", "username", "deviceSupported", "categories", "offToday"], item.EnumerateObject().Select(p => p.Name));
        Assert.True(item.GetProperty("deviceSupported").GetBoolean());
        var categories = item.GetProperty("categories").EnumerateArray().ToList();
        Assert.Equal(CategoryBreakRule.AllowedCategories.Select(c => c.ToString()), categories.Select(c => c.GetProperty("category").GetString()));
        Assert.True(categories[1].GetProperty("enabled").GetBoolean());
        Assert.False(categories[0].GetProperty("enabled").GetBoolean());
        Assert.Equal(45, categories[0].GetProperty("useMinutes").GetInt32());
        Assert.Equal(10, categories[0].GetProperty("breakMinutes").GetInt32());

        // The guard key is never a setting of the parent.
        var settings = await admin.PostAsync(AdminSide.DevicePath(pc, "/settings"), ServerFixture.Json(new Dictionary<string, string> { ["policy_requires"] = "x" }));
        Assert.Equal(HttpStatusCode.BadRequest, settings.StatusCode);
    }

    [Fact]
    public async Task The_end_route_sends_end_category_break_only_to_a_device_with_the_feature()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var kid = await AdminSide.UserIdAsync(admin, pc);
        await PollAsync(pc, null);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(Path(pc, kid, "Games", "/end"), null)).StatusCode);
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));

        await PollAsync(pc, Features);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(Path(pc, kid, "System", "/end"), null)).StatusCode);
        var end = await admin.PostAsync(Path(pc, kid, "Games", "/end"), null);
        Assert.Equal(HttpStatusCode.Accepted, end.StatusCode);
        Assert.True((await ServerFixture.ReadJsonAsync(end)).GetProperty("queued").GetBoolean());

        var poll = await FakePc.ReadPollAsync(await pc.PollAsync(1, Features));
        var command = Assert.Single(poll.Commands);
        var check = ServerCommandCheck.Check(command.Document, command.Signature, pc.ServerKey, pc.DeviceId, server.Time.GetUtcNow(),
            new MemoryCommandLogForServer());
        Assert.True(check.IsValid, check.Detail);
        Assert.Equal(ServerCommandKind.EndCategoryBreak, check.Command!.Kind);
        Assert.Equal(AppCategory.Games, check.Command.Category);
        Assert.Null(check.Command.BreakStartedUtc);
    }

    // ── 6.5 The Telegram button ──

    private static async Task<BotCall> SendAlertAsync(ServerFixture server, FakePc pc, DateTimeOffset start, DateTimeOffset end, string category = "Games")
    {
        await TelegramSide.PostAlertsAsync(pc, TelegramSide.Alert(ParentAlertKinds.CategoryBreakStarted,
            new ParentAlertPayload(Username: "Kid", Sid: FakePc.KidSid, BreakStartedUtc: start, BreakEndsUtc: end, Category: category), start));
        await TelegramSide.SendAsync(server);
        var sent = server.BotApi.Sent.Last();
        server.BotApi.ClearCalls();
        return sent;
    }

    [Fact]
    public async Task The_notice_names_the_device_and_its_button_ends_only_that_Category_Break()
    {
        var (server, admin, pc) = await StartAsync(bot: true);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, Features);
        var now = server.Time.GetUtcNow();
        var notice = await SendAlertAsync(server, pc, now, now.AddMinutes(15));
        Assert.Contains("Kinder-PC", notice.Text);
        Assert.Contains("Pause für Spiele von Kid bis", notice.Text);
        var button = notice.Buttons.Single();
        Assert.Equal("▶️ Pause beenden", button.Label);
        Assert.Matches(@"^t:\d+:end$", button.Data);
        Assert.DoesNotContain("Games", button.Data);
        Assert.DoesNotContain(FakePc.KidSid, button.Data);

        await TelegramSide.TapAsync(server, notice, "Pause beenden");
        Assert.Equal("Wird an den PC gesendet …", TelegramSide.Answers(server).Single());

        // A second tap sends no second command.
        server.BotApi.ClearCalls();
        await TelegramSide.TapAsync(server, notice, "Pause beenden");
        Assert.Equal(1L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));

        var poll = await FakePc.ReadPollAsync(await pc.PollAsync(1, Features));
        var check = ServerCommandCheck.Check(poll.Commands.Single().Document, poll.Commands.Single().Signature, pc.ServerKey, pc.DeviceId,
            server.Time.GetUtcNow(), new MemoryCommandLogForServer());
        Assert.Equal(ServerCommandKind.EndCategoryBreak, check.Command!.Kind);
        Assert.Equal(AppCategory.Games, check.Command.Category);
        Assert.Equal(now.ToUnixTimeSeconds(), check.Command.BreakStartedUtc!.Value.ToUnixTimeSeconds());

        await pc.PostAsync(DeviceRoutes.CommandResult(check.Command.CommandId), new ServerCommandResult(ServerCommandResult.Done));
        await TelegramSide.SendAsync(server);
        Assert.Contains("Die Pause für Spiele von Kid ist beendet.", TelegramSide.Edits(server).Single());
    }

    [Fact]
    public async Task An_expired_ticket_and_a_tap_from_another_chat_send_nothing()
    {
        var (server, admin, pc) = await StartAsync(bot: true);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, Features);
        var now = server.Time.GetUtcNow();
        var notice = await SendAlertAsync(server, pc, now, now.AddMinutes(15));

        await TelegramSide.TapAsync(server, notice, "Pause beenden", chatId: TelegramSide.ParentChat + 1);
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));

        // After the end of the Category Break the button says so and sends nothing.
        server.Time.Advance(TimeSpan.FromMinutes(16));
        server.BotApi.ClearCalls();
        await TelegramSide.TapAsync(server, notice, "Pause beenden");
        Assert.Equal("ℹ️ Diese Pause ist schon vorbei.", TelegramSide.Answers(server).Single());
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));
    }

    [Fact]
    public async Task A_tap_after_the_PC_lost_the_feature_sends_nothing()
    {
        // Spec "The server sends end_category_break": only to a device with the feature (a PC that was downgraded after the notice).
        var (server, admin, pc) = await StartAsync(bot: true);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, Features);
        var now = server.Time.GetUtcNow();
        var notice = await SendAlertAsync(server, pc, now, now.AddMinutes(15));
        await PollAsync(pc, null);

        await TelegramSide.TapAsync(server, notice, "Pause beenden");
        Assert.Equal(ServerTexts.CategoryBreaksUnsupported, TelegramSide.Answers(server).Single());
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));
    }

    [Fact]
    public async Task A_global_change_keeps_the_guard_key_of_a_device_with_a_rule_on()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, Features);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(Path(pc, kid, "Games"), Rule(true))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(AdminSide.DevicePath(pc, "/categories"),
            ServerFixture.Json(new { category = "Video", weekdayMinutes = 30, weekendMinutes = 30 }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync(AdminSide.DevicePath(pc, "/settings"),
            ServerFixture.Json(new { telegramNotifyBreak = true }))).StatusCode);

        var document = AdminSide.NewestDocument(server, pc);
        Assert.Equal(4, document.Revision);
        Assert.Equal("category_breaks", document.Policy.Settings[PolicySettings.RequiresKey]);
    }

    [Fact]
    public async Task The_PUT_checks_the_user_before_the_body_as_the_PC()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync(Path(pc, 999999, "Games"), ServerFixture.Json(new { enabled = true }))).StatusCode);
    }

    [Fact]
    public async Task An_alert_with_System_is_refused()
    {
        var (server, admin, pc) = await StartAsync(bot: true);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var now = server.Time.GetUtcNow();
        var alert = TelegramSide.Alert(ParentAlertKinds.CategoryBreakStarted,
            new ParentAlertPayload(Username: "Kid", Sid: FakePc.KidSid, BreakStartedUtc: now, BreakEndsUtc: now.AddMinutes(5), Category: "System"));
        var result = await TelegramSide.PostAlertsAsync(pc, alert);
        Assert.Empty(result.Accepted);
    }

    // ── 6.6 The device list ──

    [Fact]
    public async Task The_device_list_shows_a_downgraded_PC_with_a_rule_that_is_on()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await PollAsync(pc, Features);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync(Path(pc, kid, "Games"), Rule(true))).StatusCode);

        var device = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.Equal(JsonValueKind.Null, device.GetProperty("categoryBreaksWarning").ValueKind);
        Assert.Equal([Features], device.GetProperty("policyFeatures").EnumerateArray().Select(e => e.GetString()));

        // Spec "PC downgraded": it polls without the feature; the warning shows, and the revisions keep the guard key.
        await PollAsync(pc, null);
        device = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.Equal(ServerTexts.CategoryBreaksNotKnown, device.GetProperty("categoryBreaksWarning").GetString());
        Assert.Equal("category_breaks", AdminSide.NewestDocument(server, pc).Policy.Settings[PolicySettings.RequiresKey]);
        var list = await AdminSide.GetJsonAsync(admin, "/api/admin/devices");
        Assert.Contains(list.GetProperty("devices").EnumerateArray(), d => d.GetProperty("categoryBreaksWarning").ValueKind == JsonValueKind.String);
    }
}
