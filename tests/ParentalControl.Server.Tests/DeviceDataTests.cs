using System.Net;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Task 4.4 (Device Policy Edits, removed by server-telegram), task 4.5 (dates in the Control Time Zone, design D8) and task 9.2 (the
/// usage summaries, design D14).
/// </summary>
public class DeviceDataTests
{
    // ── 4.4: server-telegram task 5.5 removed the Device Policy Edits ──

    [Fact]
    public async Task The_route_of_the_Device_Policy_Edits_answers_404_and_changes_nothing()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var response = await pc.SendAsync(HttpMethod.Post, "/api/device/edits",
            """{"kind":"schedule_exception","sid":"S-1","date":"2026-12-05","dayOfWeek":null,"dailyMinutes":200,"scheduleStart":"09:00","scheduleEnd":"21:00","graceRequestId":17}"""u8.ToArray());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
    }

    // ── 4.5 ──

    [Fact]
    public async Task A_grant_at_00_30_local_time_on_2_December_is_for_2_December_on_a_UTC_server()
    {
        await using var server = await ServerFixture.StartAsync();
        // 00:30 on 2 December in "W. Europe Standard Time" (UTC+1 in winter) is 23:30 UTC on 1 December.
        server.Time.SetUtcNow(new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin,
            policy: FakePc.SamplePolicy(new DateOnly(2026, 12, 3)) with { Users = [KidWithExceptions(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2))] });
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var grant = await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"), ServerFixture.Json(new { userId = kid, minutes = 30 }));

        Assert.Equal("2026-12-02", (await ServerFixture.ReadJsonAsync(grant)).GetProperty("date").GetString());
        var policy = AdminSide.NewestDocument(server, pc).Policy;
        Assert.Equal(new DateOnly(2026, 12, 2), Assert.Single(policy.BonusGrants).Date);
        // The schedule exceptions from today on, in the Control Time Zone: 1 December is past there.
        Assert.Equal([new DateOnly(2026, 12, 2)], policy.Users.Single().ScheduleExceptions.Select(e => e.Date));
        var schedule = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, $"/schedule?userId={kid}"));
        Assert.Equal("2026-12-02", Assert.Single(schedule.GetProperty("upcomingExceptions").EnumerateArray()).GetProperty("date").GetString());
        Assert.Equal(JsonValueKind.Null, (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc))).GetProperty("timeZoneWarning").ValueKind);
    }

    [Fact]
    public async Task Without_a_Control_Time_Zone_the_server_uses_UTC_and_the_device_list_shows_a_warning()
    {
        await using var server = await ServerFixture.StartAsync();
        server.Time.SetUtcNow(new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin, zone: null);
        using var unknown = await AdminSide.PairAsync(server, admin, "PC-2", zone: "Mars Standard Time");
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var grant = await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"), ServerFixture.Json(new { userId = kid, minutes = 30 }));

        Assert.Equal("2026-12-01", (await ServerFixture.ReadJsonAsync(grant)).GetProperty("date").GetString());
        var devices = (await AdminSide.GetJsonAsync(admin, "/api/admin/devices")).GetProperty("devices").EnumerateArray().ToList();
        Assert.All(devices, d => Assert.Equal(ServerTexts.TimeZoneMissing, d.GetProperty("timeZoneWarning").GetString()));
    }

    [Fact]
    public async Task A_grant_stays_in_the_revisions_for_today_and_yesterday_only()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"), ServerFixture.Json(new { userId = kid, minutes = 30 }));

        server.Time.Advance(TimeSpan.FromDays(1));
        using var admin2 = server.Client(); // the Admin Session of the first client is older than 12 hours
        await SignInAgainAsync(server, admin2);
        await admin2.PutAsync(AdminSide.DevicePath(pc, "/categories"), ServerFixture.Json(new { category = "Video", weekdayMinutes = 50, weekendMinutes = 50 }));
        Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);

        server.Time.Advance(TimeSpan.FromDays(1));
        await SignInAgainAsync(server, admin2);
        await admin2.PutAsync(AdminSide.DevicePath(pc, "/categories"), ServerFixture.Json(new { category = "Video", weekdayMinutes = 55, weekendMinutes = 55 }));
        Assert.Empty(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);
    }

    // ── 9.2 ──

    private const string Markup = "<img src=x onerror=alert(1)>.exe";

    [Fact]
    public async Task A_day_summary_is_replaced_and_its_markup_comes_back_as_plain_JSON_text()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin, zone: null);

        var first = new UsageUpload("W. Europe Standard Time", [Day(new DateOnly(2026, 11, 30), 40), Day(new DateOnly(2026, 12, 1), 10)]);
        var upload = await pc.PostAsync(DeviceRoutes.Usage, first);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        Assert.Equal(new DateOnly(2026, 12, 1), PolicyJson.Deserialize<UsageUploadResult>(await upload.Content.ReadAsByteArrayAsync()).ConfirmedThrough);

        // The PC sends today again: the server replaces it.
        await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload("W. Europe Standard Time", [Day(new DateOnly(2026, 12, 1), 25)]));

        var response = await admin.GetAsync(AdminSide.DevicePath(pc, "/usage?from=2026-11-30&to=2026-12-01"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var raw = await response.Content.ReadAsStringAsync();
        // The markup is a JSON string value of an application/json answer, never HTML of the server.
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var usage = JsonDocument.Parse(raw).RootElement;
        var days = usage.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(2, days.Count);
        var today = days.Single(d => d.GetProperty("date").GetString() == "2026-12-01");
        Assert.Equal(25, today.GetProperty("minutesUsed").GetInt32());
        Assert.Equal("Kid", today.GetProperty("username").GetString());
        var summary = today.GetProperty("summary");
        Assert.Equal(Markup, summary.GetProperty("appActivity")[0].GetProperty("processName").GetString());
        Assert.Equal(Markup, summary.GetProperty("blockedStarts")[0].GetProperty("fileName").GetString());
        Assert.Equal(@"C:\Users\Kid\<b>x</b>\" + Markup, summary.GetProperty("blockedStarts")[0].GetProperty("exePath").GetString());
        Assert.Equal(1, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM usage_days WHERE date = '2026-12-01'")));

        // The upload set the Control Time Zone: the warning is gone.
        var device = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.Equal("W. Europe Standard Time", device.GetProperty("controlTimeZone").GetString());
        Assert.Equal(JsonValueKind.Null, device.GetProperty("timeZoneWarning").ValueKind);

        // The dashboard and the blocked starts of the device show the same strings.
        var dashboard = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/dashboard?date=2026-12-01"));
        var app = Assert.Single(dashboard.GetProperty("appUsage").EnumerateArray());
        Assert.Equal(Markup, app.GetProperty("processName").GetString());
        Assert.Equal(25, dashboard.GetProperty("totalMinutes").GetInt32());
        Assert.Equal(25, dashboard.GetProperty("hourlyTimeline")[15].GetInt32());
        Assert.Empty(dashboard.GetProperty("sessions").EnumerateArray());
        var blocked = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/blocked-starts?date=2026-12-01"));
        Assert.Equal(Markup, Assert.Single(blocked.GetProperty("starts").EnumerateArray()).GetProperty("fileName").GetString());
        var categories = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/categories"));
        Assert.Contains(categories.GetProperty("usageToday").EnumerateArray(), u => u.GetProperty("category").GetString() == "Games"
                                                                                     && u.GetProperty("minutes").GetInt32() == 25);
    }

    [Fact]
    public async Task A_usage_upload_that_is_not_valid_is_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        Assert.Equal(HttpStatusCode.BadRequest, (await pc.SendAsync(HttpMethod.Post, DeviceRoutes.Usage, """{"days":[null]}"""u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await pc.SendAsync(HttpMethod.Post, DeviceRoutes.Usage, """{"controlTimeZone":null}"""u8.ToArray())).StatusCode);
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM usage_days")));
    }

    // ── app-identity task 3.2: the dashboard rows per exe name and App Name (design D6) ──

    private const string SteamBeachBuggy = @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe";
    private const string AppMarkup = "<img src=x onerror=alert(1)>";

    [Fact]
    public async Task The_dashboard_shows_the_App_Name_with_the_exe_name_and_the_rule_of_the_row()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var date = new DateOnly(2026, 12, 1);

        // Scenario "Generic exe on the Policy Server": 76 minutes over two hours, and two games with the same exe name.
        // The older day has no App Names (scenario "Summary of an older PC"). An App Name with markup comes back as text.
        var older = UsageWith(date.AddDays(-1), new AppActivityHour("game_x64.exe", 9, 5));
        var today = UsageWith(date,
            new AppActivityHour("Game_x64.exe", 15, 40, "Beach Buggy Racing 2", null),
            new AppActivityHour("GAME_X64.EXE", 16, 36, "Beach Buggy Racing 2", SteamBeachBuggy),
            new AppActivityHour("Game_x64.exe", 17, 10, "OtherGame", @"C:\Program Files\Epic Games\OtherGame\Game_x64.exe"),
            new AppActivityHour("x.exe", 18, 3, AppMarkup, @"C:\Users\Kid\Downloads\x.exe"),
            new AppActivityHour("Minecraft.Windows.exe", 19, 2, "Minecraft",
                @"C:\Program Files\WindowsApps\Microsoft.MinecraftUWP_1.21.4401.0_x64__8wekyb3d8bbwe\Minecraft.Windows.exe"));
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, [older, today]))).StatusCode);
        // A folder rule for the game folder: the row shows its category.
        var rule = await admin.PostAsync(AdminSide.DevicePath(pc, "/app-rules"), ServerFixture.Json(new
        {
            matchType = "folder", pattern = @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\", category = "Video",
        }));
        Assert.True(rule.IsSuccessStatusCode, await rule.Content.ReadAsStringAsync());

        var dashboard = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/dashboard?date=2026-12-01&range=week"));
        var rows = dashboard.GetProperty("appUsage").EnumerateArray().ToList();
        Assert.Equal(5, rows.Count);

        var beach = rows[0];
        Assert.Equal("Beach Buggy Racing 2", beach.GetProperty("appName").GetString());
        Assert.Equal("Game_x64.exe", beach.GetProperty("processName").GetString());
        Assert.Equal(76, beach.GetProperty("minutes").GetInt32());
        Assert.Equal(SteamBeachBuggy, beach.GetProperty("exePath").GetString());
        Assert.Equal(JsonValueKind.Null, beach.GetProperty("windowTitle").ValueKind);
        Assert.Equal("folder", beach.GetProperty("ruleTarget").GetProperty("matchType").GetString());
        Assert.Equal(@"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\", beach.GetProperty("ruleTarget").GetProperty("pattern").GetString());
        Assert.Equal("Video", beach.GetProperty("ruleCategory").GetString());
        Assert.False(beach.TryGetProperty("fileRuleCategory", out _));

        var other = rows.Single(r => r.GetProperty("appName").GetString() == "OtherGame");
        Assert.Equal(10, other.GetProperty("minutes").GetInt32());
        Assert.Equal(@"C:\Program Files\Epic Games\OtherGame\", other.GetProperty("ruleTarget").GetProperty("pattern").GetString());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("ruleCategory").ValueKind);

        var old = rows.Single(r => r.GetProperty("appName").ValueKind == JsonValueKind.Null);
        Assert.Equal("game_x64.exe", old.GetProperty("processName").GetString());
        Assert.Equal(5, old.GetProperty("minutes").GetInt32());
        Assert.Equal(JsonValueKind.Null, old.GetProperty("exePath").ValueKind);
        Assert.Equal("file", old.GetProperty("ruleTarget").GetProperty("matchType").GetString());
        Assert.Equal("game_x64.exe", old.GetProperty("ruleTarget").GetProperty("pattern").GetString());

        var markup = rows.Single(r => r.GetProperty("processName").GetString() == "x.exe");
        Assert.Equal(AppMarkup, markup.GetProperty("appName").GetString());
        var store = rows.Single(r => r.GetProperty("processName").GetString() == "Minecraft.Windows.exe");
        Assert.Equal("package", store.GetProperty("ruleTarget").GetProperty("matchType").GetString());
        Assert.Equal("Microsoft.MinecraftUWP_8wekyb3d8bbwe", store.GetProperty("ruleTarget").GetProperty("pattern").GetString());
        Assert.Equal(76 + 10 + 5 + 3 + 2, dashboard.GetProperty("totalMinutes").GetInt32());

        // Scenario "A file-name rule for the exe exists": a file rule decides before each folder and Package Rule, so it
        // is the target of each row with that exe name, and the rows show its category.
        foreach (var pattern in new[] { "game_x64.exe", "Minecraft.Windows.exe" })
        {
            var fileRule = await admin.PostAsync(AdminSide.DevicePath(pc, "/app-rules"), ServerFixture.Json(new { matchType = "file", pattern, category = "Study" }));
            Assert.True(fileRule.IsSuccessStatusCode, await fileRule.Content.ReadAsStringAsync());
        }
        var after = (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/dashboard?date=2026-12-01&range=week")))
            .GetProperty("appUsage").EnumerateArray().ToList();
        foreach (var row in after.Where(r => r.GetProperty("processName").GetString()!.Equals("game_x64.exe", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.Equal("file", row.GetProperty("ruleTarget").GetProperty("matchType").GetString());
            Assert.Equal("game_x64.exe", row.GetProperty("ruleTarget").GetProperty("pattern").GetString());
            Assert.Equal("Study", row.GetProperty("ruleCategory").GetString());
        }
        Assert.Equal(3, after.Count(r => r.GetProperty("processName").GetString()!.Equals("game_x64.exe", StringComparison.OrdinalIgnoreCase)));
        var minecraft = after.Single(r => r.GetProperty("processName").GetString() == "Minecraft.Windows.exe");
        Assert.Equal("file", minecraft.GetProperty("ruleTarget").GetProperty("matchType").GetString());
        Assert.Equal("Minecraft.Windows.exe", minecraft.GetProperty("ruleTarget").GetProperty("pattern").GetString());
        Assert.Equal("Study", minecraft.GetProperty("ruleCategory").GetString());
    }

    private static UsageDay UsageWith(DateOnly date, params AppActivityHour[] rows) => new(
        FakePc.KidSid, date, rows.Sum(r => r.Minutes), 0, new Dictionary<string, int> { ["Games"] = rows.Sum(r => r.Minutes) }, rows, [], []);

    private static UsageDay Day(DateOnly date, int minutes) => new(
        FakePc.KidSid, date, minutes, 0,
        new Dictionary<string, int> { ["Games"] = minutes },
        [new AppActivityHour(Markup, 15, minutes)],
        [new BlockedStartSummary(Markup, @"C:\Users\Kid\<b>x</b>\" + Markup, 1, 0,
            new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 1, 15, 5, 0, TimeSpan.Zero))],
        [new GraceRequestSummary(4, "extension", "PENDING", 15, null, null, null, new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero), null)]);

    private static PolicyUser KidWithExceptions(params DateOnly[] dates) => new(FakePc.KidSid, "Kid", true,
        new PolicyLimit(90, "08:00", "20:00"), [], dates.Select(d => new PolicyScheduleException(d, 120, "09:00", "21:00")).ToList(), null);

    private static async Task SignInAgainAsync(ServerFixture server, HttpClient client)
    {
        server.Time.Advance(TimeSpan.FromSeconds(30));
        var login = await client.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
    }
}
