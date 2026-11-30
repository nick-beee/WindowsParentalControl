using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Data;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>Task 3.2, spec "Admin sign-in with TOTP" and "Admin routes need an Admin Session".</summary>
public class AdminSignInTests
{
    [Fact]
    public async Task A_valid_code_gives_an_Admin_Session_with_a_strict_cookie()
    {
        await using var server = await ServerFixture.StartAsync();
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using var client = server.Client();

        var login = await client.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }));

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal(ServerRoutes.AdminPage, login.Headers.Location?.OriginalString);
        AdminSetupTests.AssertSessionCookie(login);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
    }

    [Fact]
    public async Task A_code_works_one_time_only()
    {
        await using var server = await ServerFixture.StartAsync();
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        var code = server.CurrentCode();
        using var first = server.Client();
        using var second = server.Client(remoteIp: "192.168.1.21");

        Assert.Equal(HttpStatusCode.Redirect, (await first.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code }))).StatusCode);
        var replay = await second.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code }));

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(ServerRoutes.Session)).StatusCode);
    }

    [Fact]
    public async Task A_wrong_code_gets_401_with_the_German_text()
    {
        await using var server = await ServerFixture.StartAsync();
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using var client = server.Client();

        var login = await client.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = "000000" }));

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        var body = await ServerFixture.ReadJsonAsync(login);
        Assert.Equal("invalid", body.GetProperty("error").GetString());
        Assert.Equal(AdminAccessTexts.InvalidCode, body.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Ten_wrong_codes_from_one_source_block_it_also_for_a_valid_code()
    {
        await using var server = await ServerFixture.StartAsync();
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using var attacker = server.Client(remoteIp: "192.168.1.66");
        using var parent = server.Client(remoteIp: "192.168.1.20");

        for (var i = 0; i < LoginThrottle.MaxPerSource; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await attacker.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = "000000" }))).StatusCode);

        var blocked = await attacker.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }));
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        var body = await ServerFixture.ReadJsonAsync(blocked);
        Assert.Equal("blocked", body.GetProperty("error").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("blockedUntil").GetString()));
        // The refused login was not checked, so the code is still unused for the parent.
        Assert.Equal(HttpStatusCode.Redirect, (await parent.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }))).StatusCode);
        Assert.Equal(LoginThrottle.MaxPerSource, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM admin_login_failures")));
    }

    [Fact]
    public async Task Thirty_wrong_codes_from_all_sources_block_each_source()
    {
        await using var server = await ServerFixture.StartAsync();
        using (var setup = server.Client())
            await server.SetUpAsync(setup);

        for (var source = 0; source < 3; source++)
        {
            using var client = server.Client(remoteIp: $"192.168.2.{source}");
            for (var i = 0; i < LoginThrottle.MaxPerSource; i++)
                await client.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = "000000" }));
        }
        using var parent = server.Client(remoteIp: "192.168.1.20");

        var response = await parent.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }));
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);

        // The block ends 24 hours after the failures.
        server.Time.Advance(LoginThrottle.Window);
        Assert.Equal(HttpStatusCode.Redirect, (await parent.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }))).StatusCode);
    }

    [Fact]
    public async Task The_failures_survive_a_restart()
    {
        await using var server = await ServerFixture.StartAsync();
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using (var attacker = server.Client(remoteIp: "192.168.1.66"))
        {
            for (var i = 0; i < LoginThrottle.MaxPerSource; i++)
                await attacker.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = "000000" }));
        }

        await server.RestartAsync();

        using var again = server.Client(remoteIp: "192.168.1.66");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await again.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }))).StatusCode);
    }

    [Fact]
    public async Task An_Admin_Session_ends_after_12_hours()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        await server.SetUpAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ServerRoutes.Session)).StatusCode);

        server.Time.Advance(AdminSessionStore.Lifetime);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
        Assert.Contains("content=\"login\"", await client.GetStringAsync(ServerRoutes.AdminPage));
    }

    [Fact]
    public async Task A_logout_ends_the_Admin_Session()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        await server.SetUpAsync(client);

        var logout = await client.PostAsync(ServerRoutes.Logout, null);

        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
    }

    [Fact]
    public async Task A_logout_ends_the_session_also_for_a_copy_of_the_cookie()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        await server.SetUpAsync(client);
        var login = await client.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }));
        var token = SessionToken(login);

        await client.PostAsync(ServerRoutes.Logout, null);

        using var copy = server.Client();
        var request = new HttpRequestMessage(HttpMethod.Get, ServerRoutes.Session);
        request.Headers.Add("Cookie", $"{Admin.ServerAdminAccess.CookieName}={token}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await copy.SendAsync(request)).StatusCode);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("http://localhost")]
    [InlineData("null")]
    public async Task A_state_changing_request_with_a_foreign_Origin_is_refused(string origin)
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        var token = server.Tokens.Last;

        var setup = Post(ServerRoutes.SetupStart, new { token }, origin);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(setup)).StatusCode);
        Assert.Null(server.Database.Read(AdminRepository.Get).PendingSecret);

        await server.SetUpAsync(client);
        var login = Post(ServerRoutes.Login, new { code = server.CurrentCode() }, origin);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(login)).StatusCode);
        var logout = Post(ServerRoutes.Logout, new { }, origin);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(logout)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
    }

    [Fact]
    public async Task The_HTTPS_Origin_of_the_server_passes()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();

        var setup = Post(ServerRoutes.SetupStart, new { token = server.Tokens.Last }, "https://localhost");

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(setup)).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/admin/session")]
    [InlineData("POST", "/api/admin/devices/dev-1/schedule")]
    [InlineData("PUT", "/api/admin/devices/dev-1/categories/Games")]
    [InlineData("GET", "/api/admin/unknown/route")]
    [InlineData("GET", "/API/ADMIN/session")]
    public async Task An_admin_route_without_an_Admin_Session_gets_401(string method, string path)
    {
        await using var server = await ServerFixture.StartAsync();
        using (var setup = server.Client())
            await server.SetUpAsync(setup);
        using var client = server.Client(remoteIp: "192.168.1.99");

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = ServerFixture.Json(new { }) });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_limit_change_without_an_Admin_Session_gets_401_and_the_policy_does_not_change()
    {
        // A stand-in for a policy route of task 4.1 in the route group of one device.
        await using var server = await ServerFixture.StartAsync(routes: groups =>
            groups.AdminDevice.MapPost("/limit", (string deviceId, Data.ServerDatabase db) =>
            {
                db.Write(s => s.Execute("INSERT INTO settings (key, value) VALUES ('limit_changed', $device)", ("$device", deviceId)));
                return Results.Ok();
            }));
        using var signedIn = server.Client();
        await server.SetUpAsync(signedIn);
        using var other = server.Client(remoteIp: "192.168.1.99");

        var refused = await other.PostAsync("/api/admin/devices/dev-1/limit", ServerFixture.Json(new { dailyMinutes = 999 }));

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Null(server.Database.Read(db => db.Scalar("SELECT value FROM settings WHERE key = 'limit_changed'")));

        var allowed = await signedIn.PostAsync("/api/admin/devices/dev-1/limit", ServerFixture.Json(new { dailyMinutes = 90 }));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal("dev-1", server.Database.Read(db => db.Scalar("SELECT value FROM settings WHERE key = 'limit_changed'")));
    }

    [Fact]
    public async Task A_device_route_is_refused_until_the_device_signature_check_exists()
    {
        var called = false;
        await using var server = await ServerFixture.StartAsync(routes: groups =>
        {
            groups.Device.MapGet("/poll", () =>
            {
                called = true;
                return Results.Ok();
            });
            groups.Pair.MapPost("", () => Results.Ok("pair"));
            groups.Pair.MapDelete("/{deviceId}", (string deviceId) => Results.Ok()).RequireDeviceSignature();
        });
        using var client = server.Client();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/device/poll?after=0")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/api/pair/dev-1")).StatusCode);
        Assert.False(called);
        // POST /api/pair is not signed: the Pairing Code authorizes it (task 5.1).
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/pair", ServerFixture.Json(new { }))).StatusCode);
    }

    private static HttpRequestMessage Post(string path, object body, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = ServerFixture.Json(body) };
        request.Headers.Add("Origin", origin);
        return request;
    }

    private static string SessionToken(HttpResponseMessage response)
    {
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(Admin.ServerAdminAccess.CookieName + "=", StringComparison.Ordinal));
        return cookie.Split(';')[0].Split('=', 2)[1];
    }
}
