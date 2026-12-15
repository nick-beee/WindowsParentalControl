using System.Net;
using System.Text.Json;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Tests;

/// <summary>
/// category-allow-deny, task group 4: the Category Modes and the Rule Exceptions on the server, the shape of the revision
/// per device, the 409 for an older PC, the Pairing and the usage of Browser.
/// </summary>
public class CategoryModeServerTests
{
    private const string Modes = PolicyFeatures.CategoryModes;
    private const string Minecraft = "Microsoft.MinecraftUWP_8wekyb3d8bbwe";

    private static PolicyAppRule Rule(string pattern, string category, string? exception, string type = "file") =>
        new(type, pattern, category, null, null, false, exception == "block", exception);

    /// <summary>The policy of a PC with v1.7.4: the default browsers in Unknown with the block on, and a game.</summary>
    private static PolicyContent OldPolicy(params PolicyAppRule[] moreRules)
    {
        var policy = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));
        return policy with
        {
            AppRules = [.. policy.AppRules.Where(r => r.Pattern != "chrome.exe"),
                .. CategoryDefaults.BlockedBrowsers.Select(b => new PolicyAppRule("file", b, "Unknown", null, null, true, true)), .. moreRules],
        };
    }

    private static async Task<(ServerFixture Server, HttpClient Admin)> StartAsync()
    {
        var server = await ServerFixture.StartAsync();
        return (server, await AdminSide.SignInAsync(server));
    }

    private static Task<HttpResponseMessage> SetModeAsync(HttpClient admin, FakePc pc, string category, string mode) =>
        admin.PutAsync(AdminSide.DevicePath(pc, $"/categories/{category}/mode"), ServerFixture.Json(new { mode }));

    private static async Task<string> ErrorAsync(HttpResponseMessage response) =>
        (await ServerFixture.ReadJsonAsync(response)).GetProperty("error").GetString()!;

    private static async Task<string> ModeAsync(HttpClient admin, FakePc pc, string category) =>
        (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/categories"))).GetProperty("categories").EnumerateArray()
        .Single(c => c.GetProperty("category").GetString() == category).GetProperty("mode").GetString()!;

    private static async Task<JsonElement> RuleAsync(HttpClient admin, FakePc pc, string pattern) =>
        (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/app-rules"))).GetProperty("rules").EnumerateArray()
        .Single(r => r.GetProperty("pattern").GetString() == pattern);

    private static PolicyAppRule RevisionRule(ServerFixture server, FakePc pc, string pattern) =>
        AdminSide.NewestDocument(server, pc).Policy.AppRules.Single(r => r.Pattern == pattern);

    /// <summary>The check that a PC with category_breaks, but without category_modes, runs on the newest revision.</summary>
    private static PolicyRevisionCheckResult CheckAsOldPc(ServerFixture server, FakePc pc)
    {
        var signed = server.Database.Read(db => RevisionBuilder.NewestAfter(db, pc.DeviceId, 0))!;
        return PolicyRevisionCheck.Check(signed.Document, signed.Signature, pc.ServerKey, pc.DeviceId, 0,
            new HashSet<string> { PolicyFeatures.CategoryBreaks, PolicyFeatures.BreaksOffToday });
    }

    // ── 4.5 Pairing ──

    [Fact]
    public async Task Pairing_of_an_older_PC_migrates_its_rules_and_answers_with_its_own_policy()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        var sent = OldPolicy(new PolicyAppRule("file", "vlc.exe", "Video", null, null, false, true));
        using var pc = await AdminSide.PairAsync(server, admin, policy: sent);

        // The server has the truth: Chrome in Browser with inherit, and VLC keeps its block.
        var chrome = await RuleAsync(admin, pc, "chrome.exe");
        Assert.Equal(("Browser", "inherit", true), (chrome.GetProperty("category").GetString(), chrome.GetProperty("exception").GetString(), chrome.GetProperty("blocked").GetBoolean()));
        Assert.True(chrome.GetProperty("isDefault").GetBoolean());
        var vlc = await RuleAsync(admin, pc, "vlc.exe");
        Assert.Equal(("Video", "block"), (vlc.GetProperty("category").GetString(), vlc.GetProperty("exception").GetString()));
        Assert.Equal("blocked", await ModeAsync(admin, pc, "Browser"));

        // Revision 1 is the Legacy Shape. The PC compares it with the policy that it sent.
        var first = AdminSide.NewestDocument(server, pc);
        Assert.Equal(1, first.Revision);
        Assert.Null(PolicyContentComparer.FirstDifference(sent, first.Policy));
        Assert.DoesNotContain(first.Policy.AppCategories, c => c.Category == "Browser" || c.Mode is not null);
        Assert.All(first.Policy.AppRules, r => Assert.Null(r.Exception));
        Assert.Equal(("Unknown", true), (RevisionRule(server, pc, "chrome.exe").Category, RevisionRule(server, pc, "chrome.exe").IsBlocked));
        Assert.DoesNotContain(PolicySettings.RequiresKey, first.Policy.Settings.Keys);
        Assert.True(CheckAsOldPc(server, pc).IsValid);
    }

    [Fact]
    public async Task Pairing_of_a_PC_of_this_version_keeps_its_modes_and_exceptions_in_revision_1()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        var sent = FakePc.FullPolicy("allowed", Rule("chess.exe", "Games", "allow"), Rule("firefox.exe", "Browser", "inherit"), Rule(Minecraft, "Games", "block", "package"));
        using var pc = await AdminSide.PairAsync(server, admin, policy: sent);

        // Spec "Pairing with a server of this version": before the first poll, the server knows the feature from the policy.
        var first = AdminSide.NewestDocument(server, pc);
        Assert.Null(PolicyContentComparer.FirstDifference(sent, first.Policy));
        Assert.Equal("allowed", first.Policy.AppCategories.Single(c => c.Category == "Browser").Mode);
        Assert.Equal("allow", first.Policy.AppRules.Single(r => r.Pattern == "chess.exe").Exception);
        Assert.DoesNotContain(PolicySettings.RequiresKey, first.Policy.Settings.Keys);
        // The first poll names the features; the shape stays, so no second revision comes.
        await pc.PollAsync(0, Modes);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task Pairing_of_an_older_PC_while_Browser_is_Allowed_keeps_the_block_of_its_browsers()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var first = await AdminSide.PairAsync(server, admin, "PC-1", FakePc.FullPolicy("allowed"));
        using var old = new FakePc(server, "Alter-PC");
        await old.PairAsync(await AdminSide.NewCodeAsync(admin), OldPolicy());

        var chrome = await RuleAsync(admin, old, "firefox.exe");
        Assert.Equal(("Unknown", "block"), (chrome.GetProperty("category").GetString(), chrome.GetProperty("exception").GetString()));
        Assert.True(RevisionRule(server, old, "firefox.exe").IsBlocked);
        Assert.True(CheckAsOldPc(server, old).IsValid);
    }

    // ── 4.2 The shape per device ──

    [Fact]
    public async Task A_mode_change_makes_the_shape_of_each_device()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, "PC-1", FakePc.FullPolicy("blocked", Rule("chess.exe", "Games", "allow")));
        using var old = await AdminSide.PairAsync(server, admin, "Alter-PC", OldPolicy());

        // Spec "Exact change with an older PC": no Package Rule in Games.
        Assert.Equal(HttpStatusCode.OK, (await SetModeAsync(admin, pc, "Games", "blocked")).StatusCode);
        Assert.Equal((2L, 2L), (AdminSide.NewestRevision(server, pc), AdminSide.NewestRevision(server, old)));

        var full = AdminSide.NewestDocument(server, pc).Policy;
        Assert.Equal(8, full.AppCategories.Count);
        Assert.Equal("blocked", full.AppCategories.Single(c => c.Category == "Games").Mode);
        Assert.Equal((true, "inherit"), (RevisionRule(server, pc, "game.exe").IsBlocked, RevisionRule(server, pc, "game.exe").Exception));
        Assert.Equal((false, "allow"), (RevisionRule(server, pc, "chess.exe").IsBlocked, RevisionRule(server, pc, "chess.exe").Exception));

        var legacy = AdminSide.NewestDocument(server, old).Policy;
        Assert.Equal(7, legacy.AppCategories.Count);
        Assert.Equal(("Games", true, (string?)null), (RevisionRule(server, old, "game.exe").Category, RevisionRule(server, old, "game.exe").IsBlocked, RevisionRule(server, old, "game.exe").Exception));
        Assert.True(CheckAsOldPc(server, old).IsValid);
        Assert.Equal("blocked", await ModeAsync(admin, old, "Games"));
    }

    [Fact]
    public async Task An_updated_PC_gets_the_full_shape_at_its_first_poll()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, policy: OldPolicy());
        await pc.PollAsync(0, PolicyFeatures.CategoryBreaks);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));

        // The PC installs this version. It applied revision 1 already, so the server must build revision 2 at once.
        var poll = await FakePc.ReadPollAsync(await pc.PollAsync(1, PolicyFeatures.CategoryBreaks + "," + Modes));
        var revision = pc.Open(poll.Revision!, 1);
        Assert.Equal(2, revision.Revision);
        Assert.Contains(Modes, poll.Features!);
        Assert.Equal("blocked", revision.Policy.AppCategories.Single(c => c.Category == "Browser").Mode);
        Assert.Equal(("Browser", "inherit"), (RevisionRule(server, pc, "chrome.exe").Category, RevisionRule(server, pc, "chrome.exe").Exception));
        // The next poll makes no further revision.
        await pc.PollAsync(1, PolicyFeatures.CategoryBreaks + "," + Modes);
        Assert.Equal(2, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task A_downgraded_PC_gets_the_exact_Legacy_Shape()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, policy: FakePc.FullPolicy());
        Assert.Equal("inherit", RevisionRule(server, pc, "game.exe").Exception);

        var poll = await FakePc.ReadPollAsync(await pc.PollAsync(1, PolicyFeatures.CategoryBreaks));
        Assert.Null(pc.Open(poll.Revision!, 1).Policy.AppRules.First().Exception);
        Assert.True(CheckAsOldPc(server, pc).IsValid);
        var device = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.Equal(JsonValueKind.Null, device.GetProperty("categoryModesWarning").ValueKind);
    }

    [Fact]
    public async Task A_downgraded_PC_without_an_exact_shape_gets_the_guard_key_and_a_warning()
    {
        // Spec "PC downgraded": Browser is Allowed.
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, policy: FakePc.FullPolicy("allowed", Rule("firefox.exe", "Browser", "inherit")));
        var device = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.Equal(JsonValueKind.Null, device.GetProperty("categoryModesWarning").ValueKind);

        await pc.PollAsync(0, PolicyFeatures.CategoryBreaks);

        device = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc));
        Assert.Equal(ServerTexts.CategoryModesNotKnown, device.GetProperty("categoryModesWarning").GetString());
        var signed = server.Database.Read(db => RevisionBuilder.NewestAfter(db, pc.DeviceId, 0))!;
        Assert.Equal(Modes, PolicyJson.Deserialize<PolicyRevisionDocument>(signed.Document).Policy.Settings[PolicySettings.RequiresKey]);
        Assert.Equal(PolicyRevisionRefusal.UnknownFeature, CheckAsOldPc(server, pc).Refusal);
        // Another poll of the same PC makes no further revision.
        var newest = AdminSide.NewestRevision(server, pc);
        await pc.PollAsync(0, PolicyFeatures.CategoryBreaks);
        Assert.Equal(newest, AdminSide.NewestRevision(server, pc));
        // The PC gets this version again: it knows the key, and the revision is in the full shape already.
        await pc.PollAsync(0, PolicyFeatures.CategoryBreaks + "," + Modes);
        Assert.Equal(newest, AdminSide.NewestRevision(server, pc));
    }

    // ── 4.3 The 409 check ──

    [Fact]
    public async Task Browsers_allowed_with_an_older_PC_is_refused_and_nothing_changes()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, "PC-1", FakePc.FullPolicy());
        using var old = await AdminSide.PairAsync(server, admin, "Alter-PC", OldPolicy());

        var refused = await SetModeAsync(admin, pc, "Browser", "allowed");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Diese Einstellung kennen diese PCs noch nicht: Alter-PC. Aktualisiere zuerst Parental Control auf diesen PCs.", await ErrorAsync(refused));
        Assert.Equal("blocked", await ModeAsync(admin, pc, "Browser"));
        Assert.Equal((1L, 1L), (AdminSide.NewestRevision(server, pc), AdminSide.NewestRevision(server, old)));
        Assert.Equal(0, AdminSide.AuditCount(server, "category_mode"));

        // Spec "All PCs updated".
        await old.PollAsync(0, Modes);
        Assert.Equal(HttpStatusCode.OK, (await SetModeAsync(admin, pc, "Browser", "allowed")).StatusCode);
        Assert.Equal((2L, 3L), (AdminSide.NewestRevision(server, pc), AdminSide.NewestRevision(server, old)));
        Assert.Equal(1, AdminSide.AuditCount(server, "category_mode"));
    }

    [Fact]
    public async Task A_removed_older_PC_does_not_stop_a_change()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, "PC-1", FakePc.FullPolicy());
        using var old = await AdminSide.PairAsync(server, admin, "Alter-PC", OldPolicy());
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(AdminSide.DevicePath(old))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SetModeAsync(admin, pc, "Browser", "allowed")).StatusCode);
    }

    [Fact]
    public async Task A_rule_for_one_device_checks_only_that_device()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, "PC-1", FakePc.FullPolicy());
        using var old = await AdminSide.PairAsync(server, admin, "Alter-PC", OldPolicy());
        Task<HttpResponseMessage> AddAsync(FakePc target, string pattern, string exception, bool deviceScope) => admin.PostAsync(
            AdminSide.DevicePath(target, "/app-rules"), ServerFixture.Json(new { matchType = "file", pattern, category = "Browser", exception, deviceScope }));

        Assert.Equal(HttpStatusCode.OK, (await AddAsync(pc, "newbrowser.exe", "allow", true)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AddAsync(pc, "newbrowser.exe", "allow", false)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AddAsync(old, "newbrowser.exe", "allow", true)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AddAsync(old, "newbrowser.exe", "block", true)).StatusCode);

        // A rule update and a delete: the older PC has a rule in Browser after its Pairing.
        var chrome = await RuleAsync(admin, old, "chrome.exe");
        var path = AdminSide.DevicePath(old, "/app-rules/" + chrome.GetProperty("id").GetInt64());
        var refused = await admin.PutAsync(path, ServerFixture.Json(new { matchType = "file", pattern = "chrome.exe", category = "Browser", exception = "allow" }));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Alter-PC", await ErrorAsync(refused));
        Assert.Equal("inherit", (await RuleAsync(admin, old, "chrome.exe")).GetProperty("exception").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync(path)).StatusCode);
    }

    [Fact]
    public async Task A_blocked_Store_game_is_refused_with_an_older_PC()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var old = await AdminSide.PairAsync(server, admin, "Alter-PC", OldPolicy(Rule(Minecraft, "Games", null, "package")));
        var refused = await SetModeAsync(admin, old, "Games", "blocked");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("allowed", await ModeAsync(admin, old, "Games"));
        Assert.Equal(HttpStatusCode.OK, (await SetModeAsync(admin, old, "Video", "blocked")).StatusCode);
    }

    [Fact]
    public async Task A_Category_Break_Rule_of_Browser_needs_category_modes()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var old = await AdminSide.PairAsync(server, admin, "Alter-PC", OldPolicy());
        await old.PollAsync(0, PolicyFeatures.CategoryBreaks);
        var kid = await AdminSide.UserIdAsync(admin, old);
        Task<HttpResponseMessage> SetAsync(bool enabled) => admin.PutAsync(AdminSide.DevicePath(old, $"/category-breaks/{kid}/Browser"),
            ServerFixture.Json(new { enabled, useMinutes = 60, breakMinutes = 15 }));

        var refused = await SetAsync(true);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Alter-PC", await ErrorAsync(refused));
        Assert.Equal(HttpStatusCode.OK, (await SetAsync(false)).StatusCode);
        Assert.Empty(AdminSide.NewestDocument(server, old).Policy.Users.Single(u => u.Sid == FakePc.KidSid).CategoryBreakRules!);
        Assert.True(CheckAsOldPc(server, old).IsValid);
    }

    // ── 4.4 The routes ──

    [Fact]
    public async Task The_mode_route_refuses_bad_values_and_needs_an_Admin_Session()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, policy: FakePc.FullPolicy());
        var unknown = await SetModeAsync(admin, pc, "Unknown", "blocked");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(ServerTexts.ModeNotAllowed, await ErrorAsync(unknown));
        Assert.Equal(HttpStatusCode.BadRequest, (await SetModeAsync(admin, pc, "System", "blocked")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetModeAsync(admin, pc, "Games", "off")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SetModeAsync(admin, pc, "School", "blocked")).StatusCode);
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));

        using var guest = server.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await SetModeAsync(guest, pc, "Games", "blocked")).StatusCode);
        Assert.Equal("allowed", await ModeAsync(admin, pc, "Games"));
    }

    [Fact]
    public async Task The_server_names_category_modes()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, policy: FakePc.FullPolicy());
        var response = await pc.PollAsync(0, Modes);
        Assert.Contains(Modes, TelegramRoutes.ParseFeatures(response.Headers.GetValues(TelegramRoutes.FeaturesHeader).Single()));
        Assert.Contains(Modes, (await FakePc.ReadPollAsync(response)).Features!);
    }

    // ── 4.6 Usage ──

    [Fact]
    public async Task A_summary_with_Browser_usage_is_stored()
    {
        var (server, admin) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var pc = await AdminSide.PairAsync(server, admin, policy: FakePc.FullPolicy());
        var today = DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow());
        var upload = new UsageUpload(FakePc.Zone, [new UsageDay(FakePc.KidSid, today, 30, 0, new Dictionary<string, int> { ["Browser"] = 20, ["Unknown"] = 10 }, [], [], [])]);
        Assert.True((await pc.PostAsync(DeviceRoutes.Usage, upload)).IsSuccessStatusCode);
        var usage = (await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/categories"))).GetProperty("usageToday").EnumerateArray()
            .ToDictionary(u => u.GetProperty("category").GetString()!, u => u.GetProperty("minutes").GetInt32());
        Assert.Equal(new Dictionary<string, int> { ["Browser"] = 20, ["Unknown"] = 10 }, usage);
    }
}
