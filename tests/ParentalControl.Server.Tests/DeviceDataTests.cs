using System.Net;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Task 4.4 (Device Policy Edits, design D13), task 4.5 (dates in the Control Time Zone, design D8) and task 9.2 (the
/// usage summaries, design D14).
/// </summary>
public class DeviceDataTests
{
    // ── 4.4 ──

    [Fact]
    public async Task An_approved_schedule_exception_and_a_day_schedule_are_accepted_with_a_new_revision()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var exception = new DevicePolicyEdit(DevicePolicyEdit.KindScheduleException, FakePc.KidSid, new DateOnly(2026, 12, 5), null,
            200, "09:00", "21:00", 17);
        var response = await pc.PostAsync(DeviceRoutes.Edits, exception);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = PolicyJson.Deserialize<DevicePolicyEditResult>(await response.Content.ReadAsByteArrayAsync());
        Assert.True(result.Accepted);
        Assert.Equal(2, result.Revision);
        var kid = AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid);
        Assert.Contains(new PolicyScheduleException(new DateOnly(2026, 12, 5), 200, "09:00", "21:00"), kid.ScheduleExceptions);

        var day = new DevicePolicyEdit(DevicePolicyEdit.KindScheduleDay, FakePc.KidSid, null, 3, 150, "10:00", "20:00", 18);
        var dayResult = PolicyJson.Deserialize<DevicePolicyEditResult>(await (await pc.PostAsync(DeviceRoutes.Edits, day)).Content.ReadAsByteArrayAsync());
        Assert.True(dayResult.Accepted);
        Assert.Equal(3, dayResult.Revision);
        Assert.Contains(new PolicyScheduleDay(3, 150, "10:00", "20:00"),
            AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid).ScheduleDays);
        Assert.Equal(1, AdminSide.AuditCount(server, "edit.schedule_exception"));
        Assert.Equal(1, AdminSide.AuditCount(server, "edit.schedule_day"));
    }

    [Fact]
    public async Task An_edit_of_another_kind_is_refused_and_the_policy_does_not_change()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin, "PC-1");
        using var other = await AdminSide.PairAsync(server, admin, "PC-2", FakePc.SamplePolicy(new DateOnly(2026, 12, 3)) with
        {
            Users = [new PolicyUser("S-1-5-21-9-9-9-1001", "Lena", true, new PolicyLimit(60, "08:00", "20:00"), [], [], null)],
        });

        DevicePolicyEdit[] refused =
        [
            new("category_limit", FakePc.KidSid, null, null, 0, "00:00", "00:00", 1),
            new(DevicePolicyEdit.KindScheduleException, FakePc.KidSid, new DateOnly(2026, 12, 5), 2, 100, "09:00", "21:00", 2),
            new(DevicePolicyEdit.KindScheduleDay, FakePc.KidSid, null, 7, 100, "09:00", "21:00", 3),
            new(DevicePolicyEdit.KindScheduleException, FakePc.KidSid, new DateOnly(2026, 11, 30), null, 100, "09:00", "21:00", 4),
            new(DevicePolicyEdit.KindScheduleException, FakePc.KidSid, new DateOnly(2026, 12, 5), null, 2000, "09:00", "21:00", 5),
            new(DevicePolicyEdit.KindScheduleException, FakePc.KidSid, new DateOnly(2026, 12, 5), null, 100, "9 Uhr", "21:00", 6),
            // A user of another device.
            new(DevicePolicyEdit.KindScheduleDay, "S-1-5-21-9-9-9-1001", null, 3, 100, "09:00", "21:00", 7),
        ];
        foreach (var edit in refused)
        {
            var response = await pc.PostAsync(DeviceRoutes.Edits, edit);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var result = PolicyJson.Deserialize<DevicePolicyEditResult>(await response.Content.ReadAsByteArrayAsync());
            Assert.False(result.Accepted, edit.ToString());
            Assert.Null(result.Revision);
        }
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
        Assert.Equal(1, AdminSide.NewestRevision(server, other));
        Assert.Equal(HttpStatusCode.BadRequest, (await pc.SendAsync(HttpMethod.Post, DeviceRoutes.Edits, "{"u8.ToArray())).StatusCode);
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
