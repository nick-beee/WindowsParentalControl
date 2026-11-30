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
        using var pc = await AdminSide.PairAsync(server, admin);
        var basePath = AdminSide.DevicePath(pc);
        var variables = new Dictionary<string, string>
        {
            ["userId"] = (await AdminSide.UserIdAsync(admin, pc)).ToString(CultureInfo.InvariantCulture),
            ["tomorrow"] = DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow()).AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["run"] = Guid.NewGuid().ToString("N")[..8],
        };

        var errors = await AdminApiParity.RunAsync(async (method, path, body) =>
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), basePath + path);
            if (body is not null)
                request.Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
            using var response = await admin.SendAsync(request);
            return new ParityAnswer((int)response.StatusCode, await response.Content.ReadAsStringAsync());
        }, variables);

        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        Assert.True(AdminApiParity.LoadCases().Count >= 30);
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
