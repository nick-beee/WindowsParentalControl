using System.Text.Json;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Change even-break-pacing, task 3.1: the field <c>todayPlan</c> of the break routes of the Policy Server, from the policy
/// of the device for today and the usage of today that the PC sent (design D8).
/// </summary>
public class TodayBreakPlanServerTests
{
    private static DateOnly Today(ServerFixture server) => DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow());

    /// <summary>The policy user of the Kid: clean schedule days and exceptions, and the given base limit.</summary>
    private static PolicyUserRow SetUp(ServerFixture server, FakePc pc, int dailyMinutes, string start = "08:00", string end = "20:00")
    {
        return server.Database.Write(db =>
        {
            var user = PolicyRepository.GetUserBySid(db, pc.DeviceId, FakePc.KidSid)!;
            db.Execute("DELETE FROM schedule_days WHERE user_id = $id", ("$id", user.Id));
            db.Execute("DELETE FROM schedule_exceptions WHERE user_id = $id", ("$id", user.Id));
            PolicyRepository.SetLimit(db, user.Id, new PolicyLimit(dailyMinutes, start, end));
            return user;
        });
    }

    private static async Task<JsonElement> SessionPlanAsync(HttpClient admin, FakePc pc) =>
        Assert.Single((await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/breaks"))).EnumerateArray())
            .GetProperty("todayPlan");

    private static void AssertPlan(JsonElement plan, int blocks, int blockMinutes, int playMinutes, int bonusMinutes = 0)
    {
        Assert.Equal(blocks, plan.GetProperty("blocks").GetInt32());
        Assert.Equal(blockMinutes, plan.GetProperty("blockMinutes").GetInt32());
        Assert.Equal(blocks - 1, plan.GetProperty("breaks").GetInt32());
        Assert.Equal(playMinutes, plan.GetProperty("playMinutes").GetInt32());
        Assert.Equal(bonusMinutes, plan.GetProperty("bonusMinutes").GetInt32());
    }

    [Fact]
    public async Task The_plan_of_180_minutes_with_45_10_has_4_blocks_of_45()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        SetUp(server, pc, 180);

        AssertPlan(await SessionPlanAsync(admin, pc), 4, 45, 180);
    }

    [Fact]
    public async Task A_schedule_exception_for_today_wins()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var user = SetUp(server, pc, 180);
        var today = Today(server);
        server.Database.Write(db =>
        {
            PolicyRepository.SetScheduleDay(db, user.Id, new PolicyScheduleDay((int)today.DayOfWeek, 90, "08:00", "20:00"));
            PolicyRepository.UpsertScheduleException(db, user.Id, new PolicyScheduleException(today, 120, "08:00", "20:00"), server.Time.GetUtcNow());
        });

        AssertPlan(await SessionPlanAsync(admin, pc), 3, 40, 120);
    }

    [Fact]
    public async Task The_day_schedule_of_the_weekday_wins_over_the_base_limit()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var user = SetUp(server, pc, 180);
        server.Database.Write(db =>
            PolicyRepository.SetScheduleDay(db, user.Id, new PolicyScheduleDay((int)Today(server).DayOfWeek, 90, "08:00", "20:00")));

        AssertPlan(await SessionPlanAsync(admin, pc), 2, 45, 90);
    }

    [Fact]
    public async Task The_Bonus_Minutes_of_the_usage_day_count()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        SetUp(server, pc, 120);
        server.Database.Write(db => UsageRepository.Replace(db, pc.DeviceId,
            new UsageDay(FakePc.KidSid, Today(server), 10, 15, new Dictionary<string, int>(), [], [], []), server.Time.GetUtcNow()));

        // bonus-into-current-block, design D5: the Bonus Minutes add no block and no Break.
        AssertPlan(await SessionPlanAsync(admin, pc), 3, 40, 135, bonusMinutes: 15);
    }

    [Fact]
    public async Task The_bonus_of_the_user_case_adds_no_Break()
    {
        // The report of 2026-12-29: 120 minutes, 60/15, +15. The plan is 2 × 60 and 15 Bonus Minutes, with 1 Break.
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var user = SetUp(server, pc, 120);
        server.Database.Write(db =>
        {
            PolicyRepository.SetBreakRule(db, user.Id, new PolicyBreakRule(true, 60, 15), server.Time.GetUtcNow());
            UsageRepository.Replace(db, pc.DeviceId,
                new UsageDay(FakePc.KidSid, Today(server), 2, 15, new Dictionary<string, int>(), [], [], []), server.Time.GetUtcNow());
        });

        AssertPlan(await SessionPlanAsync(admin, pc), 2, 60, 135, bonusMinutes: 15);
    }

    [Fact]
    public async Task An_evening_window_caps_the_plan()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        SetUp(server, pc, 120, "18:00", "20:00");

        AssertPlan(await SessionPlanAsync(admin, pc), 3, 34, 100);
    }

    [Fact]
    public async Task A_rule_that_is_off_or_an_allowance_of_1440_gives_no_plan()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        SetUp(server, pc, 1440);
        Assert.Equal(JsonValueKind.Null, (await SessionPlanAsync(admin, pc)).ValueKind);

        SetUp(server, pc, 120);
        var set = await admin.PutAsync(AdminSide.DevicePath(pc, $"/breaks/{kid}"),
            ServerFixture.Json(new { enabled = false, useMinutes = 45, breakMinutes = 10 }));
        Assert.Equal(JsonValueKind.Null, (await ServerFixture.ReadJsonAsync(set)).GetProperty("todayPlan").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await SessionPlanAsync(admin, pc)).ValueKind);
    }

    [Fact]
    public async Task The_set_route_answers_with_the_new_plan()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        SetUp(server, pc, 100);

        var set = await admin.PutAsync(AdminSide.DevicePath(pc, $"/breaks/{kid}"),
            ServerFixture.Json(new { enabled = true, useMinutes = 30, breakMinutes = 10 }));
        AssertPlan((await ServerFixture.ReadJsonAsync(set)).GetProperty("todayPlan"), 4, 25, 100);
    }

    [Fact]
    public async Task A_category_with_a_limit_gets_a_plan()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);
        server.Database.Write(db =>
        {
            PolicyRepository.SetCategoryLimit(db, AppCategory.Games, new DailyLimit(90, 90));
            PolicyRepository.SetCategoryLimit(db, AppCategory.Video, DailyLimit.None);
            var user = PolicyRepository.GetUserBySid(db, pc.DeviceId, FakePc.KidSid)!;
            PolicyRepository.SetCategoryBreakRule(db, user.Id, AppCategory.Games, new Domain.Breaks.CategoryBreakRule(true, 45, 10));
            PolicyRepository.SetCategoryBreakRule(db, user.Id, AppCategory.Video, new Domain.Breaks.CategoryBreakRule(true, 30, 10));
        });

        var list = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/category-breaks"));
        var user = Assert.Single(list.EnumerateArray());
        Assert.Equal(kid, user.GetProperty("userId").GetInt64());
        var categories = user.GetProperty("categories").EnumerateArray().ToDictionary(c => c.GetProperty("category").GetString()!);
        AssertPlan(categories["Games"].GetProperty("todayPlan"), 2, 45, 90);
        Assert.Equal(JsonValueKind.Null, categories["Video"].GetProperty("todayPlan").ValueKind);
        Assert.Equal(JsonValueKind.Null, categories["Social"].GetProperty("todayPlan").ValueKind);
    }

    [Fact]
    public async Task The_bonus_adds_no_block_to_a_category_plan()
    {
        // bonus-into-current-block, design D5: Games 90 with 45/10 and 30 Bonus Minutes is 2 × 45 and the bonus on top.
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        server.Database.Write(db =>
        {
            PolicyRepository.SetCategoryLimit(db, AppCategory.Games, new DailyLimit(90, 90));
            var user = PolicyRepository.GetUserBySid(db, pc.DeviceId, FakePc.KidSid)!;
            PolicyRepository.SetCategoryBreakRule(db, user.Id, AppCategory.Games, new Domain.Breaks.CategoryBreakRule(true, 45, 10));
            UsageRepository.Replace(db, pc.DeviceId,
                new UsageDay(FakePc.KidSid, Today(server), 10, 30, new Dictionary<string, int>(), [], [], []), server.Time.GetUtcNow());
        });

        var list = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/category-breaks"));
        var categories = Assert.Single(list.EnumerateArray()).GetProperty("categories").EnumerateArray()
            .ToDictionary(c => c.GetProperty("category").GetString()!);
        AssertPlan(categories["Games"].GetProperty("todayPlan"), 2, 45, 120, bonusMinutes: 30);
    }
}
