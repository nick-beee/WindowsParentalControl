using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>
/// A PC for the server tests: a real P-256 Device Key (<see cref="EcdsaDeviceKey"/>) and the signing helpers of the
/// Domain, as the sync worker of the PC uses them. The request time is the fake clock of the server.
/// </summary>
public sealed class FakePc : IDisposable
{
    public const string KidSid = "S-1-5-21-1000-2000-3000-1001";
    public const string ParentSid = "S-1-5-21-1000-2000-3000-1002";
    public const string Zone = "W. Europe Standard Time";

    private readonly ServerFixture _server;
    private readonly ECDsa _ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public FakePc(ServerFixture server, string machineName = "Kinder-PC")
    {
        _server = server;
        Key = new EcdsaDeviceKey(_ecdsa);
        MachineName = machineName;
        Client = server.Client();
    }

    public EcdsaDeviceKey Key { get; }
    public string MachineName { get; }
    public HttpClient Client { get; }
    public string DeviceId { get; set; } = "";
    public byte[] ServerKey { get; private set; } = [];
    public PairResponse? Paired { get; private set; }

    /// <summary>The policy of a PC in Local Mode: one Restricted User, all categories, three App Rules and two settings.</summary>
    public static PolicyContent SamplePolicy(DateOnly exceptionDate, string folderRule = @"C:\Games\") => new(
        [
            new PolicyUser(KidSid, "Kid", true, new PolicyLimit(90, "08:00", "20:00"),
                [new PolicyScheduleDay(6, 180, "09:00", "21:00")],
                [new PolicyScheduleException(exceptionDate, 150, "10:00", "21:30")],
                new PolicyBreakRule(true, 45, 10)),
            new PolicyUser(ParentSid, "Papa", false, null, [], [], null),
        ],
        [
            new PolicyAppCategory("Games", 60, 120),
            new PolicyAppCategory("Video", 45, 90),
            new PolicyAppCategory("Social", null, null),
            new PolicyAppCategory("Study", null, null),
            new PolicyAppCategory("Creative", null, null),
            new PolicyAppCategory("System", null, null),
            new PolicyAppCategory("Unknown", 30, 30),
        ],
        [
            new PolicyAppRule("file", "game.exe", "Games", null, null, false, false),
            new PolicyAppRule("folder", folderRule, "Games", 30, 60, true, false),
            new PolicyAppRule("file", "chrome.exe", "Video", null, null, true, true),
        ],
        new Dictionary<string, string> { ["language_preset"] = "de", ["alert_intervals"] = "15,5" },
        []);

    /// <summary>
    /// <see cref="SamplePolicy"/> as a PC with category-allow-deny sends it: each category with its mode, also Browser, and
    /// each rule with its Rule Exception. The server learns the feature <c>category_modes</c> from it.
    /// </summary>
    public static PolicyContent FullPolicy(string browserMode = "blocked", params PolicyAppRule[] moreRules)
    {
        var policy = SamplePolicy(new DateOnly(2026, 12, 3));
        return policy with
        {
            AppCategories = [.. policy.AppCategories.Select(c => c with { Mode = "allowed" }), new PolicyAppCategory("Browser", null, null, browserMode)],
            AppRules = [.. policy.AppRules.Select(r => r with { Exception = r.IsBlocked ? "block" : "inherit" }), .. moreRules],
        };
    }

    public PairRequest PairRequest(string code, PolicyContent policy, string? zone = Zone) => new(
        code, Key.PublicKey, MachineName, zone,
        [new DeviceUser(KidSid, "Kid", true), new DeviceUser(ParentSid, "Papa", false)],
        policy);

    public Task<HttpResponseMessage> PostPairAsync(PairRequest request) =>
        Client.PostAsync(Domain.PolicySync.DeviceRoutes.Pair, new ByteArrayContent(PolicyJson.Serialize(request)) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } });

    /// <summary>Pairs with the code and keeps the Device ID and the Server Signing Key. Asserts 200.</summary>
    public async Task<PairResponse> PairAsync(string code, PolicyContent? policy = null, string? zone = Zone)
    {
        var response = await PostPairAsync(PairRequest(code, policy ?? SamplePolicy(new DateOnly(2026, 12, 3)), zone));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var paired = PolicyJson.Deserialize<PairResponse>(await response.Content.ReadAsByteArrayAsync());
        DeviceId = paired.DeviceId;
        ServerKey = paired.ServerSigningKey;
        Paired = paired;
        return paired;
    }

    /// <summary>A signed request with the server time now and a new nonce.</summary>
    public HttpRequestMessage Signed(HttpMethod method, string pathAndQuery, byte[]? body = null, DateTimeOffset? at = null)
    {
        var request = new HttpRequestMessage(method, pathAndQuery);
        var content = body ?? [];
        request.Headers.TryAddWithoutValidation(Domain.PolicySync.DeviceRoutes.AuthorizationHeader,
            DeviceRequestSignature.CreateAuthorization(Key, DeviceId, method.Method, pathAndQuery, at ?? _server.Time.GetUtcNow(), content));
        if (body is not null)
            request.Content = new ByteArrayContent(body) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } };
        return request;
    }

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string pathAndQuery, byte[]? body = null) =>
        Client.SendAsync(Signed(method, pathAndQuery, body));

    public Task<HttpResponseMessage> PostAsync<T>(string path, T value) => SendAsync(HttpMethod.Post, path, PolicyJson.Serialize(value));

    public Task<HttpResponseMessage> PollAsync(long after, CancellationToken cancellationToken = default) =>
        Client.SendAsync(Signed(HttpMethod.Get, Domain.PolicySync.DeviceRoutes.PollAfter(after)), cancellationToken);

    /// <summary>A poll with the policy features of a PC of category-breaks (ADR 0017).</summary>
    public Task<HttpResponseMessage> PollAsync(long after, string features, CancellationToken cancellationToken = default) =>
        Client.SendAsync(Signed(HttpMethod.Get, Domain.PolicySync.DeviceRoutes.PollAfter(after, features)), cancellationToken);

    /// <summary>Waits until the server holds <paramref name="count"/> open polls, so the test can move the fake clock.</summary>
    public static async Task WaitForHoldAsync(ServerFixture server, int count = 1)
    {
        var signals = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<ParentalControl.Server.Devices.DeviceSignals>(server.App.Services);
        for (var i = 0; i < 500 && signals.Waiting < count; i++)
            await Task.Delay(10);
        Assert.True(signals.Waiting >= count, "The poll does not wait.");
    }

    public static async Task<PollResponse> ReadPollAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return PolicyJson.Deserialize<PollResponse>(await response.Content.ReadAsByteArrayAsync());
    }

    /// <summary>The check of the PC for a revision (design D6), with the key of the Pairing.</summary>
    public PolicyRevisionCheckResult Check(SignedDocument revision, long applied) =>
        PolicyRevisionCheck.Check(revision.Document, revision.Signature, ServerKey, DeviceId, applied);

    public PolicyRevisionDocument Open(SignedDocument revision, long applied = 0)
    {
        var check = Check(revision, applied);
        Assert.True(check.IsValid, check.Detail);
        return check.Document!;
    }

    public void Dispose()
    {
        Client.Dispose();
        _ecdsa.Dispose();
    }
}

/// <summary>The admin side of the tests: a signed-in client and the helpers for the device routes.</summary>
public static class AdminSide
{
    /// <summary>Sets up the sign-in and returns a client with an Admin Session.</summary>
    public static async Task<HttpClient> SignInAsync(ServerFixture server)
    {
        var client = server.Client();
        await server.SetUpAsync(client);
        return client;
    }

    public static async Task<string> NewCodeAsync(HttpClient admin)
    {
        var response = await admin.PostAsync("/api/admin" + AdminDevicesApi.PairingCodes, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ServerFixture.ReadJsonAsync(response)).GetProperty("code").GetString()!;
    }

    /// <summary>Pairs a new <see cref="FakePc"/> with a new code.</summary>
    public static async Task<FakePc> PairAsync(ServerFixture server, HttpClient admin, string name = "Kinder-PC", PolicyContent? policy = null,
        string? zone = FakePc.Zone)
    {
        var pc = new FakePc(server, name);
        await pc.PairAsync(await NewCodeAsync(admin), policy, zone);
        return pc;
    }

    public static string DevicePath(FakePc pc, string route = "") => $"/api/admin/devices/{pc.DeviceId}{route}";

    public static async Task<JsonElement> GetJsonAsync(HttpClient admin, string path)
    {
        var response = await admin.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ServerFixture.ReadJsonAsync(response);
    }

    /// <summary>The id of the user with the SID on the device.</summary>
    public static async Task<long> UserIdAsync(HttpClient admin, FakePc pc, string sid = FakePc.KidSid)
    {
        var device = await GetJsonAsync(admin, DevicePath(pc));
        return device.GetProperty("users").EnumerateArray().First(u => u.GetProperty("sid").GetString() == sid).GetProperty("userId").GetInt64();
    }

    public static long NewestRevision(ServerFixture server, FakePc pc) =>
        server.Database.Read(db => db.ScalarLong("SELECT MAX(revision) FROM revisions WHERE device_id = $id", ("$id", pc.DeviceId)) ?? 0);

    public static int AuditCount(ServerFixture server, string action) =>
        (int)server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM audit_log WHERE action = $a", ("$a", action)) ?? 0);

    /// <summary>The newest revision of the device as the PC opens it (signature check with the pinned key).</summary>
    public static PolicyRevisionDocument NewestDocument(ServerFixture server, FakePc pc)
    {
        var signed = server.Database.Read(db => ParentalControl.Server.Policy.RevisionBuilder.NewestAfter(db, pc.DeviceId, 0))!;
        return pc.Open(signed);
    }
}
