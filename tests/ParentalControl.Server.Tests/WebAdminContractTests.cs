using System.Net;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Tasks 10.1 and 13.4: the answers of the server routes that only the server host of the web admin reads (the device
/// list, "PC hinzufügen", the Server Commands, the usage summaries). The key sets are the fields of the TypeScript types
/// in <c>web/admin/src/api/types.ts</c> (Device, DeviceUser, PairingCodeInfo, ServerCommand, UsageRange, UsageDayItem,
/// EndBreakResult). Change both together.
/// </summary>
public class WebAdminContractTests
{
    private static void AssertKeys(JsonElement element, params string[] keys) =>
        Assert.Equal(keys.Order(StringComparer.Ordinal), element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    [Fact]
    public async Task The_device_list_and_PC_hinzufuegen_have_the_fields_of_the_web_admin()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        var list = await AdminSide.GetJsonAsync(admin, "/api/admin/devices");
        var device = list.GetProperty("devices").EnumerateArray().Single();
        AssertKeys(device, "deviceId", "name", "pairedAt", "confirmed", "lastContact", "appliedRevision", "newestRevision", "revisionBehind",
            "removed", "removedAt", "controlTimeZone", "timeZoneWarning", "policyFeatures", "categoryBreaksWarning",
            "categoryModesWarning", "users");
        AssertKeys(device.GetProperty("users").EnumerateArray().First(), "userId", "sid", "username", "isRestricted", "removed");

        var code = await admin.PostAsync("/api/admin" + AdminDevicesApi.PairingCodes, null);
        Assert.Equal(HttpStatusCode.OK, code.StatusCode);
        var info = await ServerFixture.ReadJsonAsync(code);
        AssertKeys(info, "code", "expiresAt", "serverUrl", "signingKeyFingerprint", "tlsFingerprint");
        // The 4×8 format of the Admin app (KeyFingerprint).
        Assert.Matches("^[A-Z2-7]{8}( [A-Z2-7]{8}){3}$", info.GetProperty("signingKeyFingerprint").GetString());
        Assert.Matches("^[A-Z2-7]{8}( [A-Z2-7]{8}){3}$", info.GetProperty("tlsFingerprint").GetString());
        Assert.True(info.GetProperty("expiresAt").GetDateTimeOffset() > server.Time.GetUtcNow());
    }

    [Fact]
    public async Task A_command_and_the_end_of_a_Break_have_the_fields_of_the_web_admin()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var userId = await AdminSide.UserIdAsync(admin, pc);

        var sent = await admin.PostAsync(AdminSide.DevicePath(pc, "/commands"),
            ServerFixture.Json(new { kind = "lock", userId, seconds = 20, message = "Essen" }));
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        var command = await ServerFixture.ReadJsonAsync(sent);
        AssertKeys(command, "commandId", "kind", "userId", "username", "parameters", "createdAt", "notAfter", "state", "deliveredAt",
            "result", "resultDetail", "resultAt");
        Assert.Equal("waiting", command.GetProperty("state").GetString());
        // The command list shows the countdown from parameters.lockSeconds.
        Assert.Equal(20, command.GetProperty("parameters").GetProperty("lockSeconds").GetInt32());

        var end = await admin.PostAsync(AdminSide.DevicePath(pc, $"/breaks/{userId}/end"), null);
        Assert.Equal(HttpStatusCode.Accepted, end.StatusCode);
        var queued = await ServerFixture.ReadJsonAsync(end);
        AssertKeys(queued, "ended", "queued", "commandId", "state");
        Assert.True(queued.GetProperty("queued").GetBoolean());

        var list = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/commands"));
        Assert.Equal(2, list.GetProperty("commands").GetArrayLength());
    }

    [Fact]
    public async Task A_usage_range_has_the_fields_of_the_web_admin()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);
        var day = new UsageDay(FakePc.KidSid, new DateOnly(2026, 12, 1), 30, 5, new Dictionary<string, int> { ["Games"] = 30 },
            [new AppActivityHour("x.exe", 15, 30, "X Game", @"C:\Games\X\x.exe")],
            [new BlockedStartSummary("y.exe", @"C:\y.exe", 1, 0, server.Time.GetUtcNow(), server.Time.GetUtcNow())],
            [new GraceRequestSummary(1, "extension", "PENDING", 15, null, null, null, server.Time.GetUtcNow(), null)]);
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsync(DeviceRoutes.Usage, new UsageUpload(FakePc.Zone, [day]))).StatusCode);

        var usage = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/usage?from=2026-11-25&to=2026-12-01"));
        AssertKeys(usage, "deviceId", "from", "to", "timeZoneWarning", "days");
        var item = usage.GetProperty("days").EnumerateArray().Single();
        AssertKeys(item, "sid", "userId", "username", "date", "minutesUsed", "bonusMinutes", "receivedAt", "summary");
        var summary = item.GetProperty("summary");
        foreach (var key in new[] { "categoryUsage", "appActivity", "blockedStarts", "graceRequests" })
            Assert.True(summary.TryGetProperty(key, out _), "the summary has no " + key);
        // app-identity, design D5: the App Name and the exe path, never a window title.
        AssertKeys(summary.GetProperty("appActivity")[0], "processName", "hour", "minutes", "appName", "exePath");
        AssertKeys(summary.GetProperty("blockedStarts")[0], "fileName", "exePath", "closedCount", "suspendedCount", "firstAt", "lastAt");
        AssertKeys(summary.GetProperty("graceRequests")[0], "id", "kind", "status", "requestedMinutes", "targetDate", "requestedStart",
            "requestedEnd", "createdAt", "resolvedAt");
    }
}
