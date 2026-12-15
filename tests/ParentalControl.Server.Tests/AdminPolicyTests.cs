using System.Net;
using System.Text.Json;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Task 4.1 (the policy routes per device with the shapes of the PC; spec "The same Admin API as the PC") and task 4.2
/// (a signed revision per affected device; spec "Each policy change makes a signed Policy Revision").
/// </summary>
public class AdminPolicyTests
{
    [Fact]
    public async Task A_change_of_the_Games_limit_gives_each_paired_PC_a_new_revision_with_a_higher_number()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var first = await AdminSide.PairAsync(server, admin, "PC-1");
        using var second = await AdminSide.PairAsync(server, admin, "PC-2");
        using var removed = await AdminSide.PairAsync(server, admin, "PC-3");
        await admin.DeleteAsync(AdminSide.DevicePath(removed));

        var response = await admin.PutAsync(AdminSide.DevicePath(first, "/categories"),
            ServerFixture.Json(new { category = "Games", weekdayMinutes = 75, weekendMinutes = (int?)null }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await ServerFixture.ReadJsonAsync(response)).GetProperty("success").GetBoolean());
        foreach (var pc in new[] { first, second })
        {
            var document = AdminSide.NewestDocument(server, pc);
            Assert.Equal(2, document.Revision);
            var games = document.Policy.AppCategories.Single(c => c.Category == "Games");
            Assert.Equal(75, games.WeekdayMinutes);
            Assert.Null(games.WeekendMinutes);
        }
        // A removed device gets no further revision.
        Assert.Equal(1, AdminSide.NewestRevision(server, removed));
        Assert.Equal(1, AdminSide.AuditCount(server, "category"));
    }

    [Fact]
    public async Task An_invalid_limit_is_refused_and_the_old_limit_stays()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var response = await admin.PutAsync(AdminSide.DevicePath(pc, "/categories"),
            ServerFixture.Json(new { category = "Games", weekdayMinutes = 2000, weekendMinutes = 60 }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ParentalControl.Server.Web.ServerTexts.InvalidCategoryLimit, (await ServerFixture.ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
        var categories = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/categories"));
        var games = categories.GetProperty("categories").EnumerateArray().Single(c => c.GetProperty("category").GetString() == "Games");
        Assert.Equal(60, games.GetProperty("weekdayMinutes").GetInt32());
        Assert.True(games.GetProperty("editable").GetBoolean());
        Assert.Equal(1440, categories.GetProperty("maxMinutes").GetInt32());
    }

    [Fact]
    public async Task A_rule_with_the_device_scope_reaches_only_its_device_and_a_rule_without_scope_each_device()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var first = await AdminSide.PairAsync(server, admin, "PC-1");
        using var second = await AdminSide.PairAsync(server, admin, "PC-2");

        var scoped = await admin.PostAsync(AdminSide.DevicePath(first, "/app-rules"),
            ServerFixture.Json(new { matchType = "folder", pattern = @"E:\Epic Games", category = "Games", deviceScope = true }));
        Assert.Equal(HttpStatusCode.OK, scoped.StatusCode);
        Assert.Equal(2, AdminSide.NewestRevision(server, first));
        Assert.Equal(1, AdminSide.NewestRevision(server, second));
        Assert.Contains(AdminSide.NewestDocument(server, first).Policy.AppRules, r => r.Pattern == @"E:\Epic Games\");

        var global = await admin.PostAsync(AdminSide.DevicePath(first, "/app-rules"),
            ServerFixture.Json(new { matchType = "file", pattern = "Minecraft.exe", category = "Games", weekdayMinutes = 30, exception = "inherit" }));
        Assert.Equal(HttpStatusCode.OK, global.StatusCode);
        var globalId = (await ServerFixture.ReadJsonAsync(global)).GetProperty("id").GetInt64();
        Assert.Contains(AdminSide.NewestDocument(server, second).Policy.AppRules, r => r.Pattern == "Minecraft.exe" && r.WeekdayMinutes == 30);
        Assert.DoesNotContain(AdminSide.NewestDocument(server, second).Policy.AppRules, r => r.Pattern == @"E:\Epic Games\");

        // The list of a device: the rules for all devices and its own rules, with the PC shape plus deviceScope.
        var rules = (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(second, "/app-rules"))).GetProperty("rules").EnumerateArray().ToList();
        Assert.DoesNotContain(rules, r => r.GetProperty("pattern").GetString() == @"E:\Epic Games\");
        var minecraft = rules.Single(r => r.GetProperty("id").GetInt64() == globalId);
        Assert.Equal(JsonValueKind.Null, minecraft.GetProperty("deviceScope").ValueKind);
        Assert.False(minecraft.GetProperty("blocked").GetBoolean());
        var chrome = rules.Single(r => r.GetProperty("pattern").GetString() == "chrome.exe");
        Assert.True(chrome.GetProperty("defaultBrowser").GetBoolean());
        Assert.Equal(second.DeviceId, chrome.GetProperty("deviceScope").GetString());

        // A rule of another device is not found from this device.
        var firstRuleId = (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(first, "/app-rules"))).GetProperty("rules")
            .EnumerateArray().First(r => r.GetProperty("deviceScope").GetString() == first.DeviceId).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(AdminSide.DevicePath(second, $"/app-rules/{firstRuleId}"))).StatusCode);

        // Change and delete of the global rule: each device gets a revision.
        var change = await admin.PutAsync(AdminSide.DevicePath(second, $"/app-rules/{globalId}"),
            ServerFixture.Json(new { matchType = "file", pattern = "Minecraft.exe", category = "Games", weekdayMinutes = 45 }));
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.Contains(AdminSide.NewestDocument(server, first).Policy.AppRules, r => r.Pattern == "Minecraft.exe" && r.WeekdayMinutes == 45);
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(AdminSide.DevicePath(second, $"/app-rules/{globalId}"))).StatusCode);
        Assert.DoesNotContain(AdminSide.NewestDocument(server, first).Policy.AppRules, r => r.Pattern == "Minecraft.exe");
        Assert.Equal(2, AdminSide.AuditCount(server, "app_rule.add"));
        Assert.Equal(1, AdminSide.AuditCount(server, "app_rule.change"));
        Assert.Equal(1, AdminSide.AuditCount(server, "app_rule.delete"));
    }

    [Fact]
    public async Task A_global_rule_with_the_key_of_a_device_rule_gives_one_rule_in_the_revision()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        // The PC has "game.exe" -> Games for itself; a rule for all devices with the same key is allowed.
        var response = await admin.PostAsync(AdminSide.DevicePath(pc, "/app-rules"),
            ServerFixture.Json(new { matchType = "file", pattern = "GAME.exe", category = "Study" }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rules = AdminSide.NewestDocument(server, pc).Policy.AppRules.Where(r => r.Pattern.Equals("game.exe", StringComparison.OrdinalIgnoreCase)).ToList();
        var rule = Assert.Single(rules);
        Assert.Equal("Games", rule.Category); // the rule of the device wins
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(AdminSide.DevicePath(pc, "/app-rules"),
            ServerFixture.Json(new { matchType = "file", pattern = "game.exe", category = "Video" }))).StatusCode);
    }

    [Fact]
    public async Task A_block_on_the_Windows_folder_is_refused_before_it_reaches_a_PC()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var response = await admin.PostAsync(AdminSide.DevicePath(pc, "/app-rules"),
            ServerFixture.Json(new { matchType = "folder", pattern = @"C:\Windows\System32", category = "Games", blocked = true }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task The_schedule_routes_take_the_PC_bodies_and_give_the_PC_shapes()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var schedule = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, $"/schedule?userId={kid}"));
        Assert.Equal(kid, schedule.GetProperty("userId").GetInt64());
        Assert.Equal("Kid", schedule.GetProperty("username").GetString());
        Assert.Equal(90, schedule.GetProperty("baseDailyMinutes").GetInt32());
        Assert.Equal("08:00", schedule.GetProperty("baseScheduleStart").GetString());
        var days = schedule.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(7, days.Count);
        var saturday = days.Single(d => d.GetProperty("dayOfWeek").GetInt32() == 6);
        Assert.True(saturday.GetProperty("isCustom").GetBoolean());
        Assert.Equal(180, saturday.GetProperty("dailyMinutes").GetInt32());
        var exception = Assert.Single(schedule.GetProperty("upcomingExceptions").EnumerateArray());
        Assert.Equal("2026-12-03", exception.GetProperty("date").GetString());

        var save = await admin.PostAsync(AdminSide.DevicePath(pc, "/schedule"), ServerFixture.Json(new
        {
            userId = kid, baseDailyMinutes = 100, baseScheduleStart = "07:30", baseScheduleEnd = "19:45",
            days = new object[]
            {
                new { dayOfWeek = 6, isCustom = false, dailyMinutes = 0, scheduleStart = "", scheduleEnd = "" },
                new { dayOfWeek = 0, isCustom = true, dailyMinutes = 200, scheduleStart = "09:00", scheduleEnd = "21:00" },
            },
        }));
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        Assert.True((await ServerFixture.ReadJsonAsync(save)).GetProperty("success").GetBoolean());
        var kidPolicy = AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid);
        Assert.Equal(new PolicyLimit(100, "07:30", "19:45"), kidPolicy.Limit);
        Assert.Equal(new PolicyScheduleDay(0, 200, "09:00", "21:00"), Assert.Single(kidPolicy.ScheduleDays));

        var add = await admin.PostAsync(AdminSide.DevicePath(pc, "/schedule-exception"),
            ServerFixture.Json(new { userId = kid, date = "2026-12-24", dailyMinutes = 240, scheduleStart = "08:00", scheduleEnd = "23:00" }));
        Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        var exceptions = AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid).ScheduleExceptions;
        Assert.Contains(new PolicyScheduleException(new DateOnly(2026, 12, 24), 240, "08:00", "23:00"), exceptions);

        var bad = await admin.PostAsync(AdminSide.DevicePath(pc, "/schedule-exception"),
            ServerFixture.Json(new { userId = kid, date = "2026-12-25", dailyMinutes = 240, scheduleStart = "22:00", scheduleEnd = "08:00" }));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var id = (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, $"/schedule?userId={kid}"))).GetProperty("upcomingExceptions")
            .EnumerateArray().Single(e => e.GetProperty("date").GetString() == "2026-12-24").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(AdminSide.DevicePath(pc, $"/schedule-exception?id={id}"))).StatusCode);
        Assert.DoesNotContain(AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid).ScheduleExceptions,
            e => e.Date == new DateOnly(2026, 12, 24));

        Assert.Equal(1, AdminSide.AuditCount(server, "schedule"));
        Assert.Equal(1, AdminSide.AuditCount(server, "schedule_exception"));
        Assert.Equal(1, AdminSide.AuditCount(server, "schedule_exception.delete"));
        Assert.Equal(4, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task A_user_of_another_device_is_not_found()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var first = await AdminSide.PairAsync(server, admin, "PC-1");
        using var second = await AdminSide.PairAsync(server, admin, "PC-2");
        var kidOfFirst = await AdminSide.UserIdAsync(admin, first);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(AdminSide.DevicePath(second, $"/schedule?userId={kidOfFirst}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync(AdminSide.DevicePath(second, "/grant"),
            ServerFixture.Json(new { userId = kidOfFirst, minutes = 30 }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsync(AdminSide.DevicePath(second, $"/breaks/{kidOfFirst}"),
            ServerFixture.Json(new { enabled = true, useMinutes = 30, breakMinutes = 5 }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/admin/devices/unknown-device/schedule?userId=1")).StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, first));
        Assert.Equal(1, AdminSide.NewestRevision(server, second));
    }

    [Fact]
    public async Task The_break_routes_take_the_PC_bodies_and_refuse_a_value_out_of_range()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var list = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/breaks"));
        var item = Assert.Single(list.EnumerateArray());
        Assert.Equal("Kid", item.GetProperty("username").GetString());
        Assert.Equal(45, item.GetProperty("useMinutes").GetInt32());
        Assert.Equal(0, item.GetProperty("continuousUseMinutes").GetInt32());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("breakEndsAt").ValueKind);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsync(AdminSide.DevicePath(pc, $"/breaks/{kid}"),
            ServerFixture.Json(new { enabled = true, useMinutes = 5, breakMinutes = 10 }))).StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));

        var set = await admin.PutAsync(AdminSide.DevicePath(pc, $"/breaks/{kid}"), ServerFixture.Json(new { enabled = true, useMinutes = 30, breakMinutes = 5 }));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(30, (await ServerFixture.ReadJsonAsync(set)).GetProperty("useMinutes").GetInt32());
        Assert.Equal(new PolicyBreakRule(true, 30, 5), AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid).BreakRule);
        Assert.Equal(1, AdminSide.AuditCount(server, "break_rule"));
    }

    [Fact]
    public async Task The_settings_routes_keep_the_stored_forms_of_the_PC_and_reach_each_device()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var first = await AdminSide.PairAsync(server, admin, "PC-1");
        using var second = await AdminSide.PairAsync(server, admin, "PC-2");

        var before = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(first, "/settings"));
        Assert.False(before.GetProperty("telegramConfigured").GetBoolean());
        Assert.True(before.GetProperty("notifyBlockedTelegram").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(before.GetProperty("msgBreakWarn").GetString()));

        var save = await admin.PostAsync(AdminSide.DevicePath(first, "/settings"), ServerFixture.Json(new
        {
            telegramNotifySignIn = false, notifyBlockedTelegram = false, probeLocksEnforced = true, msgBreakWarn = "  Gleich ist Pause.  ",
            msgCategoryWarn = "",
        }));
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        var settings = AdminSide.NewestDocument(server, second).Policy.Settings;
        Assert.Equal("false", settings["telegram_notify_sign_in"]);
        Assert.Equal("0", settings["notify_blocked_telegram"]);
        Assert.Equal("1", settings["probe_locks_enforced"]);
        Assert.Equal("Gleich ist Pause.", settings["msg_break_warn"]);
        Assert.False(settings.ContainsKey("msg_category_warn"));
        Assert.All(settings.Keys, k => Assert.True(PolicySettings.IsAllowed(k)));
        var after = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(second, "/settings"));
        Assert.False(after.GetProperty("telegramNotifySignIn").GetBoolean());
        Assert.True(after.GetProperty("probeLocksEnforced").GetBoolean());
        Assert.Equal("Gleich ist Pause.", after.GetProperty("msgBreakWarn").GetString());
        Assert.Equal(1, AdminSide.AuditCount(server, "settings"));
    }

    [Fact]
    public async Task The_request_limit_the_warning_intervals_and_the_Language_Preset_reach_each_device()
    {
        // Issue #100 (server-settings-editor): the server web admin edits the three values, and a new revision carries them.
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var first = await AdminSide.PairAsync(server, admin, "PC-1");
        using var second = await AdminSide.PairAsync(server, admin, "PC-2");

        var before = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(first, "/settings"));
        Assert.Equal(1, before.GetProperty("maxDailyRequests").GetInt32()); // no row: the value of the service
        Assert.Equal("15,5", before.GetProperty("alertIntervals").GetString());
        Assert.Equal("de", before.GetProperty("languagePreset").GetString());
        var germanBreakStart = before.GetProperty("msgBreakStart").GetString();
        Assert.Equal(MessageCatalog.Defaults("de")[ChildMessageKeys.BreakStart], germanBreakStart);

        // The dialog sends each text back: an edited one and the German default of another.
        var save = await admin.PostAsync(AdminSide.DevicePath(first, "/settings"), ServerFixture.Json(new
        {
            maxDailyRequests = 4, alertIntervals = " 10, 2 ,", languagePreset = "en",
            msgBreakWarn = "Gleich ist Pause.", msgBreakStart = germanBreakStart,
        }));
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        var settings = AdminSide.NewestDocument(server, second).Policy.Settings;
        Assert.Equal("4", settings["max_daily_requests"]);
        Assert.Equal("10,2", settings["alert_intervals"]);
        Assert.Equal("en", settings["language_preset"]);
        // The preset switch keeps the edited text and gives each unedited text the English default.
        Assert.Equal("Gleich ist Pause.", settings[ChildMessageKeys.BreakWarn]);
        Assert.Equal(MessageCatalog.Defaults("en")[ChildMessageKeys.BreakStart], settings[ChildMessageKeys.BreakStart]);
        Assert.Equal(MessageCatalog.Defaults("en")[ChildMessageKeys.LimitReached], settings[ChildMessageKeys.LimitReached]);
        Assert.All(settings.Keys, k => Assert.True(PolicySettings.IsAllowed(k)));

        var after = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(second, "/settings"));
        Assert.Equal(4, after.GetProperty("maxDailyRequests").GetInt32());
        Assert.Equal("10,2", after.GetProperty("alertIntervals").GetString());
        Assert.Equal("en", after.GetProperty("languagePreset").GetString());
        Assert.Equal(MessageCatalog.Defaults("en")[ChildMessageKeys.BreakStart], after.GetProperty("msgBreakStart").GetString());

        // The same preset again changes no text and makes no revision.
        var revision = AdminSide.NewestRevision(server, first);
        var same = await admin.PostAsync(AdminSide.DevicePath(first, "/settings"), ServerFixture.Json(new { languagePreset = "en" }));
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(revision, AdminSide.NewestRevision(server, first));
    }

    [Theory]
    [InlineData("""{"maxDailyRequests":-1,"telegramNotifySignIn":false}""", PolicySettingValues.MaxDailyRequestsError)]
    [InlineData("""{"maxDailyRequests":101}""", PolicySettingValues.MaxDailyRequestsError)]
    [InlineData("""{"maxDailyRequests":1.5}""", PolicySettingValues.MaxDailyRequestsError)]
    [InlineData("""{"maxDailyRequests":"3"}""", PolicySettingValues.MaxDailyRequestsError)]
    [InlineData("""{"alertIntervals":"15,abc"}""", PolicySettingValues.AlertIntervalsError)]
    [InlineData("""{"alertIntervals":"0"}""", PolicySettingValues.AlertIntervalsError)]
    [InlineData("""{"alertIntervals":15}""", PolicySettingValues.AlertIntervalsError)]
    [InlineData("""{"languagePreset":"id"}""", PolicySettingValues.LanguagePresetError)]
    [InlineData("""{"languagePreset":null}""", PolicySettingValues.LanguagePresetError)]
    public async Task A_bad_value_of_the_three_settings_is_refused_and_changes_nothing(string body, string error)
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var response = await admin.PostAsync(AdminSide.DevicePath(pc, "/settings"),
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(error, (await ServerFixture.ReadJsonAsync(response)).GetProperty("error").GetString());
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
        Assert.Equal(0, AdminSide.AuditCount(server, "settings"));
    }

    [Fact]
    public async Task A_change_without_an_Admin_Session_gets_401_and_the_policy_does_not_change()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        using var stranger = server.Client(remoteIp: "192.168.1.66");

        var response = await stranger.PutAsync(AdminSide.DevicePath(pc, "/categories"),
            ServerFixture.Json(new { category = "Games", weekdayMinutes = 600, weekendMinutes = 600 }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task A_write_to_a_removed_device_is_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        await admin.DeleteAsync(AdminSide.DevicePath(pc));

        Assert.Equal(HttpStatusCode.Gone, (await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"),
            ServerFixture.Json(new { userId = kid, minutes = 30 }))).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { kind = "sign_out", userId = kid }))).StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
    }
}
