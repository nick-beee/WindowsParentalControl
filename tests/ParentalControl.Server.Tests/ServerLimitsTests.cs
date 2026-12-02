using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>
/// The limits of the device routes: null items, the body size, the values of a usage upload, and the retention of the
/// server tables.
/// </summary>
public class ServerLimitsTests
{
    [Theory]
    [InlineData("bonusGrants")]
    [InlineData("scheduleDays")]
    [InlineData("scheduleExceptions")]
    [InlineData("appRules")]
    public async Task A_Pairing_with_a_null_item_in_a_list_gets_400_and_the_code_stays_valid(string list)
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        var code = await AdminSide.NewCodeAsync(admin);
        using var pc = new FakePc(server);
        var json = JsonNode.Parse(PolicyJson.Serialize(pc.PairRequest(code, FakePc.SamplePolicy(new DateOnly(2026, 12, 3)))))!;
        var target = list is "bonusGrants" or "appRules" ? json["policy"]![list]! : json["policy"]!["users"]![0]![list]!;
        target.AsArray().Add(null);

        var response = await pc.Client.PostAsync(DeviceRoutes.Pair, new StringContent(json.ToJsonString(), Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await pc.PairAsync(code);
    }

    [Fact]
    public async Task A_chunked_body_above_4_MB_gets_413_on_the_Pairing_and_on_a_signed_route()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var big = new byte[DeviceAuthFilter.MaxBodyBytes + 1];

        var pair = new HttpRequestMessage(HttpMethod.Post, DeviceRoutes.Pair) { Content = new StreamContent(new NoLengthStream(big)) };
        var pairResponse = await pc.Client.SendAsync(pair);
        Assert.Null(pair.Content.Headers.ContentLength);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, pairResponse.StatusCode);

        var usage = pc.Signed(HttpMethod.Post, DeviceRoutes.Usage, big);
        usage.Content = new StreamContent(new NoLengthStream(big));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await pc.Client.SendAsync(usage)).StatusCode);
    }

    [Fact]
    public async Task A_usage_upload_with_a_null_item_a_long_name_or_too_many_rows_gets_400()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var date = new DateOnly(2026, 12, 1);
        var good = new UsageDay(FakePc.KidSid, date, 10, 0, new Dictionary<string, int> { ["Games"] = 10 },
            [new AppActivityHour("game.exe", 10, 10)], [], []);

        UsageDay[] bad =
        [
            good with { AppActivity = [null!] },
            good with { BlockedStarts = [null!] },
            good with { GraceRequests = [null!] },
            good with { AppActivity = [new AppActivityHour(new string('a', 261), 10, 10)] },
            good with { BlockedStarts = [new BlockedStartSummary("x.exe", @"C:\" + new string('a', 1030), 1, 0, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch)] },
            good with { AppActivity = Enumerable.Range(0, 5001).Select(_ => new AppActivityHour("a.exe", 1, 1)).ToList() },
            good with { AppActivity = [new AppActivityHour("game.exe", 24, 10)] },
            // app-identity task 3.1: scenario "App Name too long", and a path of 1025 characters.
            good with { AppActivity = [new AppActivityHour("Game_x64.exe", 10, 10, new string('a', 500), @"C:\Games\Game_x64.exe")] },
            good with { AppActivity = [new AppActivityHour("Game_x64.exe", 10, 10, new string('a', 129))] },
            good with { AppActivity = [new AppActivityHour("Game_x64.exe", 10, 10, "Game", @"C:\" + new string('a', 1022))] },
        ];
        foreach (var day in bad)
        {
            var response = await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, [day]));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM usage_days")));

        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, [good]))).StatusCode);
        // A usage upload is not a change of the parent: it writes no audit entry.
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM audit_log WHERE action LIKE 'usage%'")));
    }

    // app-identity task 3.1: the longest App Name and path pass; scenario "Summary of an older PC".
    [Fact]
    public async Task A_usage_upload_with_the_longest_App_Name_and_path_or_an_older_PC_is_saved()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var longest = new UsageDay(FakePc.KidSid, new DateOnly(2026, 12, 1), 10, 0, new Dictionary<string, int> { ["Games"] = 10 },
            [new AppActivityHour("Game_x64.exe", 10, 10, new string('a', 128), @"C:\" + new string('a', 1021))], [], []);
        Assert.Equal(1024, longest.AppActivity[0].ExePath!.Length);
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, [longest]))).StatusCode);

        // Review of app-identity: a row that the PC makes with ForUpload from a too long path and App Name passes the check.
        var capped = longest with { AppActivity = [AppActivityHour.ForUpload("Game_x64.exe", 11, 5, new string('b', 500), @"C:\" + new string('a', 2000))] };
        Assert.Null(Devices.UsageUploadCheck.Error(new UsageUpload(FakePc.Zone, [capped])));
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, [capped]))).StatusCode);

        // #128: a Blocked Start that the PC makes with ForUpload from a path of 2000 characters passes the check.
        var at = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(1));
        var blocked = longest with { BlockedStarts = [BlockedStartSummary.ForUpload("msedge.exe", @"C:\" + new string('a', 2000) + @"\msedge.exe", 1, 0, at, at)] };
        Assert.Null(Devices.UsageUploadCheck.Error(new UsageUpload(FakePc.Zone, [blocked])));
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, [blocked]))).StatusCode);

        // An older PC sends neither appName nor exePath.
        var older = """
            {"controlTimeZone":"W. Europe Standard Time","days":[{"sid":"S","date":"2026-12-02","minutesUsed":5,"bonusMinutes":0,
             "categoryUsage":{"Games":5},"appActivity":[{"processName":"Game_x64.exe","hour":9,"minutes":5}],"blockedStarts":[],"graceRequests":[]}]}
            """.Replace("\"S\"", "\"" + FakePc.KidSid + "\"");
        Assert.Equal(HttpStatusCode.OK, (await pc.SendAsync(HttpMethod.Post, DeviceRoutes.Usage, System.Text.Encoding.UTF8.GetBytes(older))).StatusCode);
        var stored = server.Database.Read(db => Devices.UsageRepository.Range(db, pc.DeviceId, new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 2)))
            .Single().Parse();
        Assert.Equal(new AppActivityHour("Game_x64.exe", 9, 5), Assert.Single(stored.AppActivity));
    }

    [Fact]
    public async Task The_retention_deletes_old_commands_summaries_and_past_exceptions_only()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin,
            policy: FakePc.SamplePolicy(new DateOnly(2026, 12, 3)) with
            {
                Users = [new PolicyUser(FakePc.KidSid, "Kid", true, null, [],
                    [new PolicyScheduleException(new DateOnly(2026, 12, 3), 60, "08:00", "20:00")], null)],
            });
        var kid = await AdminSide.UserIdAsync(admin, pc);
        await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"), ServerFixture.Json(new { kind = "sign_out", userId = kid }));
        await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone,
        [
            new UsageDay(FakePc.KidSid, new DateOnly(2025, 10, 1), 5, 0, new Dictionary<string, int>(), [], [], []),
            new UsageDay(FakePc.KidSid, new DateOnly(2026, 12, 1), 5, 0, new Dictionary<string, int>(), [], [], []),
        ]));
        var now = server.Time.GetUtcNow();

        // One day later nothing is old enough yet except the summary from more than 400 days ago.
        var first = Retention.Run(server.Database, now + TimeSpan.FromDays(1));
        Assert.Equal(0, first.Commands);
        Assert.Equal(1, first.UsageDays);
        Assert.Equal(0, first.ScheduleExceptions);

        // 40 days later: the command (30 days) and the exception of 3 December (30 days after its day) are gone.
        var later = Retention.Run(server.Database, now + TimeSpan.FromDays(40));
        Assert.Equal(1, later.Commands);
        Assert.Equal(1, later.ScheduleExceptions);
        Assert.Equal(0, later.UsageDays);
        Assert.Equal(1, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM usage_days")));
    }

    [Fact]
    public async Task A_Bonus_Grant_id_is_128_random_bits()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var kid = await AdminSide.UserIdAsync(admin, pc);

        var ids = new List<string>();
        for (var i = 0; i < 2; i++)
        {
            var grant = await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"), ServerFixture.Json(new { userId = kid, minutes = 5 }));
            ids.Add((await ServerFixture.ReadJsonAsync(grant)).GetProperty("grantId").GetString()!);
        }

        Assert.All(ids, id => Assert.Equal(16, Convert.FromBase64String(id.Replace('-', '+').Replace('_', '/') + "==").Length));
        Assert.NotEqual(ids[0], ids[1]);
    }

    /// <summary>A stream without a length, so the client sends the body chunked.</summary>
    private sealed class NoLengthStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}
