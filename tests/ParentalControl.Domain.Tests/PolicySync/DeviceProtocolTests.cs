using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>The bodies of the device routes: wire names, Base64url bytes and round trips through PolicyJson.</summary>
public class DeviceProtocolTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 18, 0, 0, TimeSpan.FromHours(1));

    private static T RoundTrip<T>(T value)
    {
        var bytes = PolicyJson.Serialize(value);
        var parsed = PolicyJson.Deserialize<T>(bytes);
        Assert.Equal(bytes, PolicyJson.Serialize(parsed));
        return parsed;
    }

    private static string Json<T>(T value) => Encoding.UTF8.GetString(PolicyJson.Serialize(value));

    [Fact]
    public void Routes_have_the_paths_of_the_design()
    {
        Assert.Equal("/api/pair", DeviceRoutes.Pair);
        Assert.Equal("/api/pair/dev-7Kq2", DeviceRoutes.PairCancel(DeviceId));
        Assert.Equal("/api/device/poll?after=7", DeviceRoutes.PollAfter(7));
        Assert.Equal("/api/device/usage", DeviceRoutes.Usage);
        Assert.Equal("/api/device", DeviceRoutes.Device);
        Assert.Equal("/api/device/commands/AQIDBAUGBwgJCgsMDQ4PEA/result", DeviceRoutes.CommandResult("AQIDBAUGBwgJCgsMDQ4PEA"));
        Assert.Equal("Authorization", DeviceRoutes.AuthorizationHeader);
        Assert.Equal(410, DeviceRoutes.RemovedStatus);
        Assert.Equal(204, DeviceRoutes.NothingNewStatus);
    }

    [Fact]
    public void Signed_document_is_Base64url_without_padding()
    {
        var signed = new SignedDocument([0xFB, 0xFF], [0x01]);

        Assert.Equal("""{"document":"-_8","signature":"AQ"}""", Json(signed));
        var parsed = RoundTrip(signed);
        Assert.Equal(signed.Document, parsed.Document);
        Assert.Equal(signed.Signature, parsed.Signature);
    }

    [Theory]
    [InlineData("""{"document":"+/8=","signature":"AQ"}""")] // standard Base64 with padding
    [InlineData("""{"document":"-_8=","signature":"AQ"}""")] // padding
    [InlineData("""{"document":"-_9","signature":"AQ"}""")] // not canonical
    [InlineData("""{"document":"a b","signature":"AQ"}""")] // a character outside the alphabet
    [InlineData("""{"document":null,"signature":"AQ"}""")]
    [InlineData("""{"document":12,"signature":"AQ"}""")]
    [InlineData("""{"signature":"AQ"}""")]
    public void Bad_bytes_do_not_parse(string json)
    {
        Assert.ThrowsAny<JsonException>(() => PolicyJson.Deserialize<SignedDocument>(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Poll_answer_carries_the_exact_signed_bytes()
    {
        using var server = NewP256Key();
        var revision = PolicyJson.Serialize(Revision(8));
        var command = PolicyJson.Serialize(new ServerCommandDocument(ServerCommandCheck.NewCommandId(), DeviceId, "end_break",
            "S-1-5-21-1-2-3-1001", null, Now.AddMinutes(2)));
        var poll = new PollResponse(new SignedDocument(revision, Sign(server, revision)), [new SignedDocument(command, Sign(server, command))]);

        var parsed = RoundTrip(poll);

        var key = server.ExportSubjectPublicKeyInfo();
        Assert.True(PolicyRevisionCheck.Check(parsed.Revision!.Document, parsed.Revision.Signature, key, DeviceId, 7).IsValid);
        var commandResult = ServerCommandCheck.Check(parsed.Commands[0].Document, parsed.Commands[0].Signature, key, DeviceId, Now,
            new NoLog());
        Assert.True(commandResult.IsValid);
    }

    [Fact]
    public void Poll_answer_with_commands_only()
    {
        var poll = RoundTrip(new PollResponse(null, []));

        Assert.Null(poll.Revision);
        Assert.Empty(poll.Commands);
        Assert.Equal("""{"revision":null,"commands":[]}""", Json(poll));
    }

    [Fact]
    public void Pair_request_and_response_round_trip()
    {
        using var device = NewP256Key();
        var request = new PairRequest("ABCDEFGHJK", device.ExportSubjectPublicKeyInfo(), "KINDER-PC", "W. Europe Standard Time",
            [new DeviceUser("S-1-5-21-1-2-3-1001", "Kid", true), new DeviceUser("S-1-5-21-1-2-3-500", "Papa", false)],
            Revision(1).Policy);

        var parsedRequest = RoundTrip(request);

        Assert.Equal(request.DevicePublicKey, parsedRequest.DevicePublicKey);
        Assert.Equal(request.Users, parsedRequest.Users);
        Assert.Equal(request.Policy.AppRules, parsedRequest.Policy.AppRules);
        Assert.StartsWith("""{"pairingCode":"ABCDEFGHJK","devicePublicKey":"MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE""", Json(request));

        var response = new PairResponse(DeviceId, device.ExportSubjectPublicKeyInfo(), new SignedDocument([1, 2, 3], new byte[64]));
        var parsedResponse = RoundTrip(response);
        Assert.Equal(DeviceId, parsedResponse.DeviceId);
        Assert.Equal(response.ServerSigningKey, parsedResponse.ServerSigningKey);
        Assert.Equal(64, parsedResponse.FirstRevision.Signature.Length);
    }

    [Fact]
    public void Pair_request_without_a_time_zone_parses()
    {
        var request = new PairRequest("ABCDEFGHJK", [1], "PC", null, [], Revision(1).Policy);

        Assert.Null(RoundTrip(request).ControlTimeZone);
    }

    [Fact]
    public void Usage_upload_round_trips_with_fixed_names()
    {
        var day = new UsageDay("S-1-5-21-1-2-3-1001", new DateOnly(2026, 11, 30), 95, 30,
            new Dictionary<string, int> { ["Games"] = 50, ["School"] = 20 },
            [new AppActivityHour("RobloxPlayerBeta.exe", 16, 45),
             new AppActivityHour("Game_x64.exe", 17, 20, "Beach Buggy Racing 2", @"C:\Games\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe")],
            [new BlockedStartSummary("chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", 2, 0, Now, Now.AddMinutes(9))],
            [new GraceRequestSummary(12, "schedule_change", "APPROVED", 60, new DateOnly(2026, 12, 1), "09:00", "18:00", Now, Now.AddMinutes(3)),
             new GraceRequestSummary(13, "extension", "PENDING", 15, null, null, null, Now, null)]);
        var upload = new UsageUpload("W. Europe Standard Time", [day]);

        var parsed = RoundTrip(upload);

        var parsedDay = Assert.Single(parsed.Days);
        Assert.Equal(day.CategoryUsage, parsedDay.CategoryUsage);
        Assert.Equal(day.AppActivity, parsedDay.AppActivity);
        Assert.Equal(day.BlockedStarts, parsedDay.BlockedStarts);
        Assert.Equal(day.GraceRequests, parsedDay.GraceRequests);
        var json = Json(upload);
        Assert.Contains("""{"sid":"S-1-5-21-1-2-3-1001","date":"2026-11-30","minutesUsed":95,"bonusMinutes":30,"categoryUsage":{"Games":50,"School":20},"appActivity":[{"processName":"RobloxPlayerBeta.exe","hour":16,"minutes":45,"appName":null,"exePath":null},{"processName":"Game_x64.exe","hour":17,"minutes":20,"appName":"Beach Buggy Racing 2","exePath":"C:\\Games\\Steam\\steamapps\\common\\Beach Buggy Racing 2\\Game_x64.exe"}]""", json);
        Assert.Contains(""""closedCount":2,"suspendedCount":0,"firstAt":"2026-11-30T18:00:00+01:00","lastAt":"2026-11-30T18:09:00+01:00"}"""", json);
        Assert.Contains("""{"id":13,"kind":"extension","status":"PENDING","requestedMinutes":15,"targetDate":null,"requestedStart":null,"requestedEnd":null,"createdAt":"2026-11-30T18:00:00+01:00","resolvedAt":null}""", json);

        Assert.Equal("""{"confirmedThrough":"2026-11-29"}""", Json(new UsageUploadResult(new DateOnly(2026, 11, 29))));
        Assert.Equal(new DateOnly(2026, 11, 29), RoundTrip(new UsageUploadResult(new DateOnly(2026, 11, 29))).ConfirmedThrough);
    }

    [Theory]
    [InlineData("done", true)]
    [InlineData("not_signed_in", true)]
    [InlineData("no_break", true)]
    [InlineData("failed", true)]
    [InlineData("expired", false)]
    public void Command_result_round_trips(string result, bool known)
    {
        var report = RoundTrip(new ServerCommandResult(result, "Kein Break"));

        Assert.Equal(result, report.Result);
        Assert.Equal(known, report.IsKnownResult);
        Assert.Null(PolicyJson.Deserialize<ServerCommandResult>(Encoding.UTF8.GetBytes("""{"result":"done"}""")).Detail);
    }

    // app-identity task 1.3: the App Name and the exe path of an App Activity row (design D5).
    [Fact]
    public void App_activity_of_an_older_PC_parses_without_App_Name_and_path()
    {
        var parsed = PolicyJson.Deserialize<AppActivityHour>("""{"processName":"Game_x64.exe","hour":15,"minutes":30}"""u8);

        Assert.Equal(new AppActivityHour("Game_x64.exe", 15, 30), parsed);
        Assert.Null(parsed.AppName);
        Assert.Null(parsed.ExePath);
    }

    [Fact]
    public void A_full_app_activity_row_round_trips_and_has_no_window_title()
    {
        var row = new AppActivityHour("Game_x64.exe", 15, 30, "Beach Buggy Racing 2",
            @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe");

        Assert.Equal(row, RoundTrip(row));
        var names = JsonDocument.Parse(PolicyJson.Serialize(row)).RootElement.EnumerateObject().Select(p => p.Name);
        Assert.Equal(["processName", "hour", "minutes", "appName", "exePath"], names);
    }

    private sealed class NoLog : IServerCommandLog
    {
        public bool TryRecord(ServerCommand command) => true;
    }

    // Review of app-identity: the PC never sends an exe path or an App Name over the limits of the server, because one
    // such value refuses the whole upload, and the PC sends the same batch again and again.
    [Fact]
    public void ForUpload_sends_a_long_path_as_null_and_cuts_a_long_App_Name()
    {
        Assert.Equal(1024, AppActivityHour.MaxExePathLength);
        Assert.Equal(128, AppActivityHour.MaxAppNameLength);

        var longest = @"C:\" + new string('a', AppActivityHour.MaxExePathLength - 3);
        Assert.Equal(longest, AppActivityHour.ForUpload("x.exe", 3, 7, "X", longest).ExePath);
        var tooLong = AppActivityHour.ForUpload("x.exe", 3, 7, new string('N', 300), longest + "a");
        Assert.Null(tooLong.ExePath);
        Assert.Equal(new string('N', AppActivityHour.MaxAppNameLength), tooLong.AppName);
        Assert.Equal(("x.exe", 3, 7), (tooLong.ProcessName, tooLong.Hour, tooLong.Minutes));

        var empty = AppActivityHour.ForUpload("x.exe", 3, 7, "", "");
        Assert.Null(empty.AppName);
        Assert.Null(empty.ExePath);
        Assert.Equal(new AppActivityHour("x.exe", 3, 7, "Game", @"C:\Games\x.exe"), AppActivityHour.ForUpload("x.exe", 3, 7, "Game", @"C:\Games\x.exe"));
    }
    // #128: a Blocked Start with a path over the limit keeps the end of the path, and the server takes the batch.
    [Fact]
    public void BlockedStart_ForUpload_keeps_the_end_of_a_long_path()
    {
        var at = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(1));
        var path = @"C:\" + new string('d', 1990) + @"\msedge.exe";
        Assert.Equal(2004, path.Length);
        var row = BlockedStartSummary.ForUpload("msedge.exe", path, 2, 1, at, at.AddMinutes(5));
        Assert.Equal(AppActivityHour.MaxExePathLength, row.ExePath.Length);
        Assert.StartsWith("…", row.ExePath);
        Assert.EndsWith(@"\msedge.exe", row.ExePath);
        Assert.Equal(("msedge.exe", 2, 1, at, at.AddMinutes(5)), (row.FileName, row.ClosedCount, row.SuspendedCount, row.FirstAt, row.LastAt));

        var longest = @"C:\" + new string('d', AppActivityHour.MaxExePathLength - 3);
        Assert.Equal(longest, BlockedStartSummary.ForUpload("x.exe", longest, 1, 0, at, at).ExePath);
        Assert.Equal(BlockedStartSummary.MaxFileNameLength,
            BlockedStartSummary.ForUpload(new string('f', 300), @"C:\x.exe", 1, 0, at, at).FileName.Length);
    }
}
