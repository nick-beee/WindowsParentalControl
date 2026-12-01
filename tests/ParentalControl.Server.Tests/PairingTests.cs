using System.Net;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Security;
using ParentalControl.Server.Web;
using Microsoft.Extensions.DependencyInjection;

namespace ParentalControl.Server.Tests;

/// <summary>Task 5.1, spec "One-time Pairing Codes" and "The first policy comes from the PC" (design D7, D10).</summary>
public class PairingTests
{
    [Fact]
    public async Task PC_hinzufuegen_gives_a_code_and_the_two_fingerprints_in_the_format_of_the_Admin_app()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);

        var response = await admin.PostAsync("/api/admin" + AdminDevicesApi.PairingCodes, null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ServerFixture.ReadJsonAsync(response);
        Assert.True(PairingCode.TryNormalize(body.GetProperty("code").GetString(), out _));
        Assert.Equal(server.Time.GetUtcNow() + PairingCode.Lifetime, body.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal("https://localhost", body.GetProperty("serverUrl").GetString());
        var signingKey = server.App.Services.GetRequiredService<ServerSigningKey>();
        Assert.Equal(KeyFingerprint.Of(signingKey.PublicKey), body.GetProperty("signingKeyFingerprint").GetString());
        var tls = server.App.Services.GetRequiredService<TlsCertificateProvider>();
        Assert.Equal(KeyFingerprint.Of(tls.Current.PublicKey.ExportSubjectPublicKeyInfo()), body.GetProperty("tlsFingerprint").GetString());
        Assert.Equal(1, AdminSide.AuditCount(server, "pairing.code"));
    }

    [Fact]
    public async Task A_code_without_an_Admin_Session_is_not_made()
    {
        await using var server = await ServerFixture.StartAsync();
        using var client = server.Client();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/admin" + AdminDevicesApi.PairingCodes, null)).StatusCode);
    }

    [Fact]
    public async Task A_code_used_by_a_first_PC_is_refused_for_a_second_PC()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        var code = await AdminSide.NewCodeAsync(admin);
        using var first = new FakePc(server, "PC-1");
        using var second = new FakePc(server, "PC-2");

        await first.PairAsync(code);
        var refused = await second.PostPairAsync(second.PairRequest(code, FakePc.SamplePolicy(new DateOnly(2026, 12, 3))));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(ServerTexts.PairingCodeRefused, (await ServerFixture.ReadJsonAsync(refused)).GetProperty("message").GetString());
        Assert.Equal(1, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM devices")));
    }

    [Fact]
    public async Task A_code_11_minutes_after_it_was_made_is_refused()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        var code = await AdminSide.NewCodeAsync(admin);
        using var pc = new FakePc(server);

        server.Time.Advance(TimeSpan.FromMinutes(11));
        var refused = await pc.PostPairAsync(pc.PairRequest(code, FakePc.SamplePolicy(new DateOnly(2026, 12, 3))));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM devices")));
    }

    [Fact]
    public async Task A_code_in_lower_case_with_a_hyphen_is_accepted()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        var code = await AdminSide.NewCodeAsync(admin); // the display form ABCDE-FGHJK
        using var pc = new FakePc(server);

        await pc.PairAsync(code.ToLowerInvariant());

        Assert.False(string.IsNullOrEmpty(pc.DeviceId));
    }

    [Fact]
    public async Task Five_wrong_codes_make_the_open_code_invalid_also_when_it_is_correct()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        var code = await AdminSide.NewCodeAsync(admin);
        using var pc = new FakePc(server);
        var policy = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));

        for (var i = 0; i < PairingCode.MaxWrongTries; i++)
            Assert.Equal(HttpStatusCode.Forbidden, (await pc.PostPairAsync(pc.PairRequest(WrongCode(code, i), policy))).StatusCode);
        var refused = await pc.PostPairAsync(pc.PairRequest(code, policy));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        // A new code works: the limit of 20 per hour is not reached.
        await pc.PairAsync(await AdminSide.NewCodeAsync(admin));
    }

    [Fact]
    public async Task Twenty_wrong_codes_in_one_hour_block_each_Pairing_until_the_hour_is_over()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = new FakePc(server);
        var policy = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));

        for (var i = 0; i < PairingService.MaxFailuresPerHour; i++)
        {
            using var attacker = server.Client(remoteIp: $"192.168.1.{100 + i}");
            var request = pc.PairRequest(WrongCode("0000000000", i), policy);
            var response = await attacker.PostAsync(DeviceRoutes.Pair, new ByteArrayContent(PolicyJson.Serialize(request)));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        var code = await AdminSide.NewCodeAsync(admin);
        var blocked = await pc.PostPairAsync(pc.PairRequest(code, policy));

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal(ServerTexts.PairingTooManyTries, (await ServerFixture.ReadJsonAsync(blocked)).GetProperty("message").GetString());

        server.Time.Advance(TimeSpan.FromMinutes(61));
        await pc.PairAsync(await AdminSide.NewCodeAsync(admin));
    }

    [Fact]
    public async Task The_first_revision_equals_the_policy_that_the_PC_sent()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = new FakePc(server);
        var sent = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));

        var paired = await pc.PairAsync(await AdminSide.NewCodeAsync(admin), sent);

        Assert.Equal(server.App.Services.GetRequiredService<ServerSigningKey>().PublicKey, paired.ServerSigningKey);
        var document = pc.Open(paired.FirstRevision);
        Assert.Equal(1, document.Revision);
        Assert.Equal(pc.DeviceId, document.DeviceId);
        Assert.True(DeviceIds.IsValid(pc.DeviceId));
        var received = document.Policy;
        // A PC without the field gets it as an empty list (category-breaks, ADR 0017).
        Assert.Equal(Json(sent.Users.Select(u => u with { CategoryBreakRules = u.CategoryBreakRules ?? [] }).OrderBy(u => u.Sid, StringComparer.Ordinal)),
            Json(received.Users));
        Assert.Equal(Json(sent.AppCategories), Json(received.AppCategories));
        Assert.Equal(Json(sent.AppRules), Json(received.AppRules));
        Assert.Equal(sent.Settings.OrderBy(kv => kv.Key), received.Settings.OrderBy(kv => kv.Key));
        Assert.Empty(received.BonusGrants);
        // The confirmation of the Admin app (design D7, step 4) finds no difference.
        Assert.Null(PolicyContentComparer.FirstDifference(sent, received));
        // The PC applies only a policy that passes its own value check.
        Assert.True(PolicyContentValidator.Validate(received, null).IsValid);
    }

    [Fact]
    public async Task The_App_Rules_of_a_PC_are_for_that_PC_only_and_a_second_PC_keeps_the_categories_of_the_server()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var first = await AdminSide.PairAsync(server, admin, "PC-1");

        var secondPolicy = FakePc.SamplePolicy(new DateOnly(2026, 12, 3), @"D:\SteamLibrary\") with
        {
            AppCategories = [new PolicyAppCategory("Games", 15, 15)],
            Settings = new Dictionary<string, string> { ["language_preset"] = "en" },
        };
        using var second = await AdminSide.PairAsync(server, admin, "PC-2", secondPolicy);

        var scopes = server.Database.Read(db => db.Query("SELECT pattern, device_scope FROM app_rules ORDER BY id",
            r => (Pattern: r.GetString(0), Scope: r.IsDBNull(1) ? null : r.GetString(1))));
        Assert.All(scopes, s => Assert.NotNull(s.Scope));
        Assert.Contains(scopes, s => s.Pattern == @"C:\Games\" && s.Scope == first.DeviceId);
        Assert.Contains(scopes, s => s.Pattern == @"D:\SteamLibrary\" && s.Scope == second.DeviceId);

        var policy = second.Open(second.Paired!.FirstRevision).Policy;
        Assert.DoesNotContain(policy.AppRules, r => r.Pattern == @"C:\Games\");
        Assert.Contains(policy.AppRules, r => r.Pattern == @"D:\SteamLibrary\");
        Assert.Equal(60, policy.AppCategories.Single(c => c.Category == "Games").WeekdayMinutes);
        Assert.Equal("de", policy.Settings["language_preset"]);
        // The per-user policy is per PC and SID: the same SID on two PCs is two users.
        Assert.Equal(2, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM policy_users WHERE sid = $sid", ("$sid", FakePc.KidSid))));
    }

    [Fact]
    public async Task A_policy_with_a_secret_or_a_bad_value_is_refused_and_the_code_stays_valid()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        var code = await AdminSide.NewCodeAsync(admin);
        using var pc = new FakePc(server);
        var good = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));

        var secret = good with { Settings = new Dictionary<string, string> { ["telegram_bot_token"] = "123:abc" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await pc.PostPairAsync(pc.PairRequest(code, secret))).StatusCode);
        var badLimit = good with { AppCategories = [new PolicyAppCategory("Games", 2000, 60)] };
        Assert.Equal(HttpStatusCode.BadRequest, (await pc.PostPairAsync(pc.PairRequest(code, badLimit))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await pc.Client.PostAsync(DeviceRoutes.Pair, ServerFixture.Json(new { pairingCode = code }))).StatusCode);

        await pc.PairAsync(code, good);
    }

    [Fact]
    public async Task Cancel_at_the_fingerprint_removes_the_device_only_with_its_own_signature()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin, "PC-1");
        using var other = await AdminSide.PairAsync(server, admin, "PC-2");

        var foreign = await other.SendAsync(HttpMethod.Delete, DeviceRoutes.PairCancel(pc.DeviceId));
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);

        var cancel = await pc.SendAsync(HttpMethod.Delete, DeviceRoutes.PairCancel(pc.DeviceId));
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var device = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.True(device.GetProperty("removed").GetBoolean());
        Assert.False(device.GetProperty("confirmed").GetBoolean());
        Assert.False((await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(other))).GetProperty("removed").GetBoolean());
        // A second cancel counts as confirmed on the PC (410).
        Assert.Equal(HttpStatusCode.Gone, (await pc.SendAsync(HttpMethod.Delete, DeviceRoutes.PairCancel(pc.DeviceId))).StatusCode);
    }

    [Fact]
    public async Task Unpair_removes_the_device_and_the_device_list_shows_it()
    {
        await using var server = await ServerFixture.StartAsync();
        using var admin = await AdminSide.SignInAsync(server);
        using var pc = await AdminSide.PairAsync(server, admin);

        Assert.Equal(HttpStatusCode.OK, (await pc.SendAsync(HttpMethod.Delete, DeviceRoutes.Device)).StatusCode);

        var list = await AdminSide.GetJsonAsync(admin, "/api/admin/devices");
        var item = list.GetProperty("devices").EnumerateArray().Single();
        Assert.Equal("Kinder-PC", item.GetProperty("name").GetString());
        Assert.True(item.GetProperty("removed").GetBoolean());
        Assert.Equal(1, item.GetProperty("newestRevision").GetInt64());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("timeZoneWarning").ValueKind);
        Assert.Equal(1, AdminSide.AuditCount(server, "device.unpair"));
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    /// <summary>A valid code that differs from <paramref name="code"/> in its first character.</summary>
    private static string WrongCode(string code, int i)
    {
        PairingCode.TryNormalize(code, out var normal);
        var c = PairingCode.Alphabet[(PairingCode.Alphabet.IndexOf(normal[0]) + 1 + i) % PairingCode.Alphabet.Length];
        return c + normal[1..];
    }
}
