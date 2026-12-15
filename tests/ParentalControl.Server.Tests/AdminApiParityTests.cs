using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using ParentalControl.Server.Devices;
using ParentalControl.Tests.Shared;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Task 10.3 (spec "The same Admin API as the PC"): the shared cases of <c>tests/shared/AdminApiParity</c> against the
/// policy routes of one device. The PC runs the same cases in <c>tests/ParentalControl.Tests</c> (AdminApiParityChecks).
/// </summary>
public class AdminApiParityTests
{
    [Fact]
    public async Task The_policy_routes_of_a_device_fit_the_shared_cases()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin, policy: FakePc.FullPolicy());
        var basePath = AdminSide.DevicePath(pc);
        var variables = new Dictionary<string, string>
        {
            ["userId"] = (await AdminSide.UserIdAsync(admin, pc)).ToString(CultureInfo.InvariantCulture),
            ["today"] = DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow()).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["tomorrow"] = DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow()).AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["run"] = Guid.NewGuid().ToString("N")[..8],
        };

        // app-identity task 4.1: one App Activity row of today, so the dashboard cases compare the keys of an appUsage item.
        var today = DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow());
        var usage = await pc.PostAsync(ParentalControl.Domain.PolicySync.DeviceRoutes.Usage, new ParentalControl.Domain.PolicySync.UsageUpload(FakePc.Zone,
        [
            new ParentalControl.Domain.PolicySync.UsageDay(FakePc.KidSid, today, 10, 0, new Dictionary<string, int> { ["Games"] = 10 },
                [new ParentalControl.Domain.PolicySync.AppActivityHour("Game_x64.exe", 10, 10, "Parity Game",
                    @"C:\Program Files (x86)\Steam\steamapps\common\Parity Game\Game_x64.exe")], [], []),
        ]));
        Assert.True(usage.IsSuccessStatusCode);
        var dashboard = await AdminSide.GetJsonAsync(admin, basePath + "/dashboard?user=all&range=day");
        Assert.Equal("Parity Game", Assert.Single(dashboard.GetProperty("appUsage").EnumerateArray()).GetProperty("appName").GetString());

        var errors = await AdminApiParity.RunAsync(AdminApiParity.HostServer, async (method, path, body) =>
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), basePath + path);
            if (body is not null)
                request.Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
            using var response = await admin.SendAsync(request);
            return new ParityAnswer((int)response.StatusCode, await response.Content.ReadAsStringAsync());
        }, variables);

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        Assert.True(AdminApiParity.LoadCases().Count >= 78);
    }

    [Fact]
    public async Task An_empty_or_null_body_does_not_fit_a_shape_and_the_status_can_differ_per_host()
    {
        var cases = JsonNode.Parse("""
            [
              { "name": "empty", "method": "GET", "path": "/a", "status": 200, "response": { "success": true } },
              { "name": "null", "method": "GET", "path": "/b", "status": 200, "response": { "success": true } },
              { "name": "per host", "method": "POST", "path": "/c", "status": { "pc": [200, 409], "server": [202] },
                "responses": { "202": { "queued": true }, "409": { "error": "x" } } }
            ]
            """)!.AsArray();
        Task<ParityAnswer> Send(string method, string path, string? body) => Task.FromResult(path switch
        {
            "/a" => new ParityAnswer(200, ""),
            "/b" => new ParityAnswer(200, "null"),
            _ => new ParityAnswer(202, """{"queued":true}"""),
        });

        var server = await AdminApiParity.RunAsync(AdminApiParity.HostServer, Send, new Dictionary<string, string>(), cases);
        Assert.Equal(2, server.Count);
        Assert.All(server, e => Assert.Contains("empty or null", e, StringComparison.Ordinal));

        // The PC may not answer 202 for this case.
        var pc = await AdminApiParity.RunAsync(AdminApiParity.HostPc, Send, new Dictionary<string, string>(), cases);
        Assert.Contains(pc, e => e.StartsWith("per host: status 202, expected 200 or 409", StringComparison.Ordinal));
    }

    [Fact]
    public void The_shape_check_finds_a_missing_key_a_new_key_and_another_kind()
    {
        var errors = new List<string>();
        var expected = JsonNode.Parse("""{"a":1,"b":"x","c":[{"d":true}],"e":null}""");
        var actual = JsonNode.Parse("""{"a":"1","c":[{"d":true},{"d":3}],"e":5,"f":0}""");

        AdminApiParity.CompareShape(expected, actual, "$", new HashSet<string>(), errors, "t");

        Assert.Equal(4, errors.Count);
        Assert.Contains(errors, e => e.Contains("$.a is string", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("$.b is missing", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("$.c[1].d is number", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("$.f is not in the shape", StringComparison.Ordinal));
        errors.Clear();
        AdminApiParity.CompareShape(expected, actual, "$", new HashSet<string> { "f" }, errors, "t");
        Assert.Equal(3, errors.Count);
    }
}
