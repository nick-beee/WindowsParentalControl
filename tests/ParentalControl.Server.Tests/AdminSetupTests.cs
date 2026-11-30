using System.Diagnostics;
using System.Net;
using Microsoft.Data.Sqlite;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Data;
using ParentalControl.Server.Hosting;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>Task 3.1, spec "Admin setup with a one-time Setup Token".</summary>
public class AdminSetupTests
{
    [Fact]
    public async Task The_first_start_writes_a_Setup_Token_and_the_page_shows_the_setup()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();

        var token = Assert.Single(server.Tokens.Tokens);
        Assert.Equal(32, token.Length);
        Assert.True(TotpSecret.TryDecode(token, out var bytes) && bytes.Length == SetupToken.Bytes);
        var page = await client.GetStringAsync(ServerRoutes.AdminPage);
        Assert.Contains("<meta name=\"pc-admin-view\" content=\"setup\" />", page);
        Assert.Contains("<meta name=\"pc-admin-host\" content=\"server\" />", page);
        // The database keeps only the hash of the token.
        var row = server.Database.Read(AdminRepository.Get);
        Assert.Equal(SetupToken.Hash(token), row.SetupTokenHash);
    }

    [Fact]
    public async Task First_setup_saves_the_secret_uses_up_the_token_and_signs_the_parent_in()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        var token = server.Tokens.Last;

        var start = await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token = SetupToken.Display(token).ToLowerInvariant() }));
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var body = await ServerFixture.ReadJsonAsync(start);
        var secret = body.GetProperty("secret").GetString()!;
        Assert.True(TotpSecret.IsValid(secret));
        Assert.StartsWith("otpauth://totp/Parental%20Control%20Server:Admin?secret=" + secret, body.GetProperty("otpauthUri").GetString());
        Assert.StartsWith("data:image/png;base64,", body.GetProperty("qrCode").GetString());
        Assert.False(server.Database.Read(AdminRepository.Get).IsSetUp);

        var complete = await client.PostAsync(ServerRoutes.SetupComplete,
            ServerFixture.Json(new { token, code = ServerFixture.CodeFor(secret, server.Time.GetUtcNow()) }));

        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        AssertSessionCookie(complete);
        var row = server.Database.Read(AdminRepository.Get);
        Assert.Equal(secret, row.TotpSecret);
        Assert.Null(row.SetupTokenHash);
        Assert.Null(row.PendingSecret);
        // Signed in: the admin route and the app view.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
        Assert.Contains("content=\"app\"", await client.GetStringAsync(ServerRoutes.AdminPage));
        // The token is no longer valid.
        var again = await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token }));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains(server.Database.Read(db => AuditLog.Recent(db)), e => e.Action == "setup_completed");
    }

    [Theory]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("")]
    public async Task Setup_with_a_wrong_token_is_refused_and_saves_no_secret(string wrongToken)
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        var start = await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token = server.Tokens.Last }));
        var secret = (await ServerFixture.ReadJsonAsync(start)).GetProperty("secret").GetString()!;

        var wrongStart = await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token = wrongToken }));
        var wrongComplete = await client.PostAsync(ServerRoutes.SetupComplete,
            ServerFixture.Json(new { token = wrongToken, code = ServerFixture.CodeFor(secret, server.Time.GetUtcNow()) }));

        Assert.Equal(HttpStatusCode.Unauthorized, wrongStart.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongComplete.StatusCode);
        Assert.Equal("invalidToken", (await ServerFixture.ReadJsonAsync(wrongComplete)).GetProperty("error").GetString());
        Assert.Null(server.Database.Read(AdminRepository.Get).TotpSecret);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
    }

    [Fact]
    public async Task Setup_with_a_used_token_is_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var first = server.Client();
        await server.SetUpAsync(first);
        // reset-admin makes a new token; the used one stays invalid.
        var used = server.Tokens.Last;
        ServerAdminAccess.ResetAdmin(server.Database, server.Time, server.Tokens);
        using var client = server.Client(remoteIp: "192.168.1.30");

        var response = await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token = used }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(server.Database.Read(AdminRepository.Get).PendingSecret);
    }

    [Fact]
    public async Task A_token_is_valid_for_24_hours_only()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();

        server.Time.Advance(SetupToken.Lifetime);
        var response = await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token = server.Tokens.Last }));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_wrong_code_of_the_new_secret_saves_no_secret()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        var token = server.Tokens.Last;
        var start = await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token }));
        var secret = (await ServerFixture.ReadJsonAsync(start)).GetProperty("secret").GetString()!;
        var wrong = ServerFixture.CodeFor(secret, server.Time.GetUtcNow().AddMinutes(10));

        var complete = await client.PostAsync(ServerRoutes.SetupComplete, ServerFixture.Json(new { token, code = wrong }));

        Assert.Equal(HttpStatusCode.Unauthorized, complete.StatusCode);
        Assert.Equal("invalidCode", (await ServerFixture.ReadJsonAsync(complete)).GetProperty("error").GetString());
        Assert.Null(server.Database.Read(AdminRepository.Get).TotpSecret);
    }

    [Fact]
    public async Task A_restart_before_the_setup_writes_a_new_token_and_the_old_one_is_invalid()
    {
        await using var server = await ServerFixture.StartAsync();
        var old = server.Tokens.Last;

        await server.RestartAsync();

        Assert.Equal(2, server.Tokens.Tokens.Count);
        using var client = server.Client();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token = old }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync(ServerRoutes.SetupStart, ServerFixture.Json(new { token = server.Tokens.Last }))).StatusCode);
    }

    [Fact]
    public async Task A_restart_after_the_setup_writes_no_token_and_keeps_the_sign_in()
    {
        await using var server = await ServerFixture.StartAsync();
        using (var client = server.Client())
            await server.SetUpAsync(client);

        await server.RestartAsync();

        Assert.Single(server.Tokens.Tokens);
        using var again = server.Client();
        Assert.Contains("content=\"login\"", await again.GetStringAsync(ServerRoutes.AdminPage));
        var login = await again.PostAsync(ServerRoutes.Login, ServerFixture.Json(new { code = server.CurrentCode() }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
    }

    [Fact]
    public async Task Reset_admin_writes_a_new_token_deletes_the_secret_and_ends_all_sessions()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        await server.SetUpAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ServerRoutes.Session)).StatusCode);

        // The command runs in another process; it reaches the server only through the database.
        var database = new ServerDatabase(new ServerOptions { DataDir = server.DataDir, SpaDir = server.SpaDir });
        ServerAdminAccess.ResetAdmin(database, server.Time, server.Tokens);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
        Assert.Contains("content=\"setup\"", await client.GetStringAsync(ServerRoutes.AdminPage));
        Assert.Null(server.Database.Read(AdminRepository.Get).TotpSecret);
        Assert.Equal(2, server.Tokens.Tokens.Count);
        Assert.Contains(server.Database.Read(db => AuditLog.Recent(db)), e => e.Action == "reset_admin" && e.Actor == AuditLog.CliActor);

        // The new token sets up a new secret.
        await server.SetUpAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
    }

    [Fact]
    public async Task The_reset_admin_command_runs_as_its_own_process()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();
        await server.SetUpAsync(client);

        var dll = typeof(ServerApp).Assembly.Location;
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(dll);
        start.ArgumentList.Add("reset-admin");
        start.Environment[ServerOptions.DataDirKey] = server.DataDir;
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        var errors = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.True(process.ExitCode == 0, output + errors);
        Assert.Contains("Setup Token", output);
        SqliteConnection.ClearAllPools();
        Assert.Null(server.Database.Read(AdminRepository.Get).TotpSecret);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(ServerRoutes.Session)).StatusCode);
    }

    internal static void AssertSessionCookie(HttpResponseMessage response)
    {
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith(ServerAdminAccess.CookieName + "=", StringComparison.Ordinal));
        var attributes = cookie.ToLowerInvariant();
        Assert.Contains("secure", attributes);
        Assert.Contains("httponly", attributes);
        Assert.Contains("samesite=strict", attributes);
        Assert.Contains("path=/", attributes);
        Assert.DoesNotContain("expires", attributes);
    }
}
