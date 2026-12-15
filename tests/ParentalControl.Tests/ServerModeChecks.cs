using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ParentalControl.Core.Data;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Models;
using ParentalControl.Core.Security;
using ParentalControl.Core.Services;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Service;
using ParentalControl.Service.ServerSync;
using ParentalControl.Service.Web;

/// <summary>
/// The Windows checks of central-policy-server on the PC: the tables (task 6.1), the apply of a revision (6.2), the
/// sync with a fake Policy Server (6.3), the local web admin in Server Mode (7.1) and the Server Commands (13.3). The
/// pure checks have xUnit tests in ParentalControl.Domain.Tests.
/// </summary>
static class ServerModeChecks
{
    private const string DeviceId = "dev-test-1";
    private const string ServerUrl = "https://pcs.test";
    private const string KidSid = "S-1-5-21-424242-1-1-1001";
    private const string OtherSid = "S-1-5-21-424242-1-1-1002";
    private const string RemovedSid = "S-1-5-21-424242-1-1-1003";
    private static readonly DateOnly Day = new(2031, 3, 10);

    private static readonly Serilog.ILogger Logger = new Serilog.LoggerConfiguration().CreateLogger();

    public static async Task RunAsync()
    {
        Console.WriteLine("\nTesting Server Mode on the PC (central-policy-server)...");
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var deviceEcdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var deviceKey = new EcdsaDeviceKey(deviceEcdsa);
        var link = new ServerLink(ServerUrl, DeviceId, serverKey.ExportSubjectPublicKeyInfo(), null);

        var kid = UserRepository.Upsert(KidSid, "ServerKid", true);
        var other = UserRepository.Upsert(OtherSid, "OtherKid", true);
        var removed = UserRepository.Upsert(RemovedSid, "RemovedKid", true);
        try
        {
            CheckTables();
            CheckApply(serverKey, link, kid, other, removed);
            await CheckSyncAsync(serverKey, deviceKey, link, kid);
            await CheckCommandsAsync(serverKey, deviceKey, link, kid);
            await CheckPinAsync(deviceKey, link);
            await CheckWebAdminAsync(link, kid);
            await CheckWorkerAsync(deviceKey, link);
        }
        finally
        {
            PolicyRevisionStore.InsideTransactionForTest = null;
            ServerLinkRepository.Delete();
            foreach (var sid in new[] { KidSid, OtherSid, RemovedSid })
                UserRepository.DeleteBySid(sid);
        }
        Console.WriteLine("✅ Server Mode on the PC Passed.");
    }

    // ── 6.1 The tables ──

    private static void CheckTables()
    {
        var tables = new[] { "server_link", "bonus_grants", "server_commands" };
        Debug.Assert(tables.All(TableExists), "6.1: a fresh database should have the Server Mode tables");
        Debug.Assert(ServerLinkRepository.Get() is null && !ServerMode.IsServerMode, "6.1: Local Mode should need no server_link row");

        // An upgraded database: the tables of an older release, then Initialize() of this release.
        using (var connection = DatabaseManager.CreateConnection())
        using (var drop = connection.CreateCommand())
        {
            drop.CommandText = "DROP TABLE server_link; DROP TABLE bonus_grants; DROP TABLE server_commands;";
            drop.ExecuteNonQuery();
        }
        Debug.Assert(!tables.Any(TableExists), "6.1: the drop should remove the tables");
        DatabaseManager.Initialize();
        Debug.Assert(tables.All(TableExists), "6.1: an upgraded database should get the Server Mode tables");
        Debug.Assert(ServerMode.Refresh() is null, "6.1: an upgrade should stay in Local Mode");

        // At most one row.
        var secondRowRefused = false;
        try
        {
            using var connection = DatabaseManager.CreateConnection();
            using var insert = connection.CreateCommand();
            insert.CommandText = "INSERT INTO server_link (id, server_url, device_id, server_key) VALUES (2, 'https://x', 'd', x'00')";
            insert.ExecuteNonQuery();
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { secondRowRefused = true; }
        Debug.Assert(secondRowRefused, "6.1: server_link should refuse a row with an id other than 1");
    }

    private static bool TableExists(string name)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @n";
        cmd.Parameters.AddWithValue("@n", name);
        return Convert.ToInt32(cmd.ExecuteScalar()) == 1;
    }

    // ── 6.2 The apply ──

    private static PolicyContent Policy(int limitMinutes, PolicyBreakRule? breakRule, IReadOnlyList<PolicyBonusGrant> grants,
        int gamesMinutes = 60, bool removeUser = false, IReadOnlyList<PolicyAppRule>? rules = null, string startTime = "08:00")
    {
        var users = new List<PolicyUser>
        {
            new(KidSid, "ServerKid", true, new PolicyLimit(limitMinutes, startTime, "20:00"),
                [new PolicyScheduleDay(6, 150, "09:00", "21:00")],
                [new PolicyScheduleException(Day.AddDays(14), 240, "07:00", "22:00")],
                breakRule),
        };
        if (removeUser)
            users.Add(new PolicyUser(RemovedSid, "RemovedKid", false, null, [], [], null, Removed: true));
        return new PolicyContent(users,
            [new PolicyAppCategory("Games", gamesMinutes, 90), new PolicyAppCategory("System", null, null)],
            rules ?? [new PolicyAppRule("file", "servergame.exe", "Games", 20, null, IsDefault: false, IsBlocked: false)],
            new Dictionary<string, string> { ["alert_intervals"] = "10,5,1" },
            grants);
    }

    private static PolicyRevisionDocument Document(long number, PolicyContent policy, string deviceId = DeviceId) =>
        new(deviceId, number, DateTimeOffset.UtcNow, policy);

    private static SignedDocument Sign(ECDsa key, object document)
    {
        var bytes = document is PolicyRevisionDocument revision ? PolicyJson.Serialize(revision) : PolicyJson.Serialize((ServerCommandDocument)document);
        return new SignedDocument(bytes, P256Signature.Sign(key, bytes));
    }

    private static int Bonus(User user) => UsageRepository.GetUsage(user.Id, Day)?.BonusMinutes ?? 0;

    private static long Applied() => ServerLinkRepository.Get()?.AppliedRevision ?? -1;

    private static void CheckApply(ECDsa serverKey, ServerLink link, User kid, User other, User removed)
    {
        var sync = new ServerPolicySync(new BreakEnforcer(Logger), Logger);

        // Without a server_link row the apply refuses (Local Mode).
        var refused = Refusal(() => sync.Apply(Document(1, Policy(90, null, []))));
        Debug.Assert(refused == PolicyApplyRefusal.NotPaired, "6.2: an apply in Local Mode should be refused: " + refused);

        ServerLinkRepository.Save(link);
        Debug.Assert(ServerMode.IsServerMode && Applied() == 0, "6.2: the saved row should start at revision 0");

        // The state before: usage, Category Usage, local Bonus Minutes and a secret.
        UsageRepository.AddMinutes(kid.Id, Day, 50);
        CategoryUsageRepository.AddMinutes(kid.Id, Day, AppCategory.Games, 50);
        UsageRepository.AddBonusMinutes(kid.Id, Day, 15); // the parent in the Admin app
        SettingsRepository.Set(SettingsRepository.KeyTotpSecret, "LOCALSECRETVALUE");
        SettingsRepository.Set("internal_flag_test", "keep");

        var bonusEvents = 0;
        var cacheEvents = 0;
        Action onBonus = () => bonusEvents++;
        Action onCache = () => cacheEvents++;
        UsageRepository.BonusMinutesAdded += onBonus;
        CategoryConfigCache.Changed += onCache;
        try
        {
            var g1 = new PolicyBonusGrant("G1", KidSid, Day, 30);
            var result = sync.Apply(Document(1, Policy(90, new PolicyBreakRule(true, 30, 10), [g1])));
            Debug.Assert(result.GrantsApplied == 1 && Applied() == 1, "6.2: revision 1 should apply with one grant");
            Debug.Assert(bonusEvents == 1 && cacheEvents >= 1, $"6.2: the apply should raise the bonus and the cache events ({bonusEvents}, {cacheEvents})");

            var limit = LimitRepository.GetByUserId(kid.Id);
            Debug.Assert(limit is { DailyMinutes: 90 } && limit.ScheduleStart == new TimeOnly(8, 0), "6.2: the limit should apply");
            Debug.Assert(ScheduleRepository.GetWeeklySchedule(kid.Id).Single() is { DayOfWeek: DayOfWeek.Saturday, DailyMinutes: 150 },
                "6.2: the day schedule should apply with day_of_week 6 = Saturday");
            Debug.Assert(ScheduleExceptionRepository.GetForDate(kid.Id, Day.AddDays(14)) is { DailyMinutes: 240 }, "6.2: the exception should apply");
            Debug.Assert(BreakRepository.GetRule(kid.Id) == new BreakRule(true, 30, 10), "6.2: the Break Rule should apply");
            var limits = CategoryRepository.GetLimits();
            Debug.Assert(limits[AppCategory.Games] == new DailyLimit(60, 90) && limits[AppCategory.Video].IsNone, "6.2: the Category Limits should apply");
            var rules = AppRuleRepository.GetAllRows();
            Debug.Assert(rules.Count == 1 && rules[0].Rule.Pattern == "servergame.exe" && rules[0].Rule.AppLimit == new DailyLimit(20, null),
                "6.2: app_rules should equal the rules of the revision: " + rules.Count);
            var ruleId = rules[0].Rule.Id;
            Debug.Assert(SettingsRepository.Get(SettingsRepository.KeyAlertIntervals) == "10,5,1", "6.2: an allowlisted setting should apply");
            Debug.Assert(SettingsRepository.Get(SettingsRepository.KeyTotpSecret) == "LOCALSECRETVALUE"
                         && SettingsRepository.Get("internal_flag_test") == "keep", "6.2: the apply should not write another key");

            // Usage and Category Usage survive; local bonus and server grant add up.
            Debug.Assert(UsageRepository.GetUsage(kid.Id, Day)!.MinutesUsed == 50, "6.2: usage should survive the apply");
            Debug.Assert(CategoryUsageRepository.GetForUserAndDate(kid.Id, Day)[AppCategory.Games] == 50, "6.2: Category Usage should survive the apply");
            Debug.Assert(Bonus(kid) == 45, "6.2: local bonus 15 and server grant 30 should add up to 45: " + Bonus(kid));

            // The same grant in revision 2: no second add. The Break Rule changes; the App Rule keeps its id.
            result = sync.Apply(Document(2, Policy(100, new PolicyBreakRule(true, 60, 10), [g1], removeUser: true)));
            Debug.Assert(result.GrantsApplied == 0 && Bonus(kid) == 45, "6.2: a Bonus Grant should apply one time: " + Bonus(kid));
            Debug.Assert(result.BreakRuleChanges.Single() == new BreakRuleChange(kid.Id, new BreakRule(true, 30, 10), new BreakRule(true, 60, 10)),
                "6.2: the apply should report the changed Break Rule");
            Debug.Assert(AppRuleRepository.GetAllRows().Single().Rule.Id == ruleId, "6.2: an unchanged App Rule should keep its id");
            Debug.Assert(UserRepository.GetById(removed.Id) is { IsRestricted: false }, "6.2: a removed user should get is_restricted = 0");
            Debug.Assert(UserRepository.GetById(other.Id) is { IsRestricted: true }, "6.2: a user that the revision does not name keeps its flag");

            // Older and equal revisions are refused inside the transaction.
            Debug.Assert(Refusal(() => sync.Apply(Document(2, Policy(10, null, [])))) == PolicyApplyRefusal.NotNewer, "6.2: an equal revision should be refused");
            Debug.Assert(Refusal(() => sync.Apply(Document(1, Policy(10, null, [])))) == PolicyApplyRefusal.NotNewer, "6.2: an older revision should be refused");
            Debug.Assert(Refusal(() => sync.Apply(Document(3, Policy(10, null, []), "dev-other"))) == PolicyApplyRefusal.OtherDevice,
                "6.2: another Device ID should be refused");

            // A bad value refuses the whole revision before the transaction.
            Debug.Assert(Refusal(() => sync.Apply(Document(3, Policy(10, null, [], startTime: "8:00")))) == PolicyApplyRefusal.InvalidContent,
                "6.2: a bad time should refuse the revision");
            Debug.Assert(LimitRepository.GetByUserId(kid.Id)!.DailyMinutes == 100 && Applied() == 2, "6.2: a refused revision should change nothing");

            // An exception inside the transaction rolls everything back.
            PolicyRevisionStore.InsideTransactionForTest = () => throw new InvalidOperationException("test failure inside the apply");
            var threw = false;
            try { sync.Apply(Document(3, Policy(10, null, [new PolicyBonusGrant("G2", KidSid, Day, 20)], gamesMinutes: 5, rules: []))); }
            catch (InvalidOperationException) { threw = true; }
            finally { PolicyRevisionStore.InsideTransactionForTest = null; }
            Debug.Assert(threw, "6.2: the test failure should reach the caller");
            Debug.Assert(Applied() == 2 && LimitRepository.GetByUserId(kid.Id)!.DailyMinutes == 100, "6.2: a failed apply should keep revision 2");
            Debug.Assert(Bonus(kid) == 45 && BreakRepository.GetRule(kid.Id) == new BreakRule(true, 60, 10), "6.2: a failed apply should keep the bonus and the rule");
            Debug.Assert(CategoryRepository.GetLimits()[AppCategory.Games] == new DailyLimit(60, 90) && AppRuleRepository.GetAll().Count == 1,
                "6.2: a failed apply should keep the categories and the rules");

            // The same grant after the rollback applies one time. A handler of CategoryConfigCache.Changed that throws after
            // the commit does not hide the commit: the result comes back and the break rule path runs.
            Action throwing = () => throw new InvalidOperationException("test handler failure");
            CategoryConfigCache.Changed += throwing;
            try
            {
                BreakRepository.SaveState(kid.Id, new BreakState(40, DateTime.UtcNow, null, null, true, false));
                result = sync.Apply(Document(3, Policy(100, new PolicyBreakRule(true, 20, 10), [g1, new PolicyBonusGrant("G2", KidSid, Day, 20)])));
            }
            finally { CategoryConfigCache.Changed -= throwing; }
            Debug.Assert(result.GrantsApplied == 1 && Bonus(kid) == 65, "6.2: a new grant after the rollback should apply one time: " + Bonus(kid));
            Debug.Assert(Applied() == 3 && result.NoticeErrors.Count == 1 && result.NoticeErrors[0].Contains("test handler failure"),
                "6.2: a failed notice after the commit should be reported, not thrown: " + string.Join("; ", result.NoticeErrors));
            Debug.Assert(BreakRepository.GetState(kid.Id) is { ContinuousUseMinutes: 15, Warned5: false },
                "6.2: the break rule path should run after a failed notice (Continuous Use capped at N - 5 = 15): " + BreakRepository.GetState(kid.Id));

            // 2. A revision that another process applied (the Admin app at a Pairing): the break rule path of the worker
            // start compares the rule of the last step of the service with the stored rule.
            var breaks = new BreakEnforcer(Logger);
            breaks.GetStatus(); // a step: the enforcer sees the rule (true, 20, 10)
            BreakRepository.SetRule(kid.Id, new BreakRule(false, 20, 10)); // the other process writes a new rule
            BreakRepository.SaveState(kid.Id, new BreakState(12, DateTime.UtcNow, null, null, false, false));
            var cacheBefore = cacheEvents;
            new ServerPolicySync(breaks, Logger).OnAppliedElsewhere();
            Debug.Assert(cacheEvents == cacheBefore + 1, "6.3: a revision of another process should reset the category cache");
            Debug.Assert(BreakRepository.GetState(kid.Id).ContinuousUseMinutes == 0, "6.3: the break rule path should run for a rule of another process (off resets the cycle)");
            Debug.Assert(breaks.RecheckStoredRules() == 0, "6.3: a second check should find no change");
            BreakRepository.SetRule(kid.Id, new BreakRule(true, 20, 10));

            CheckCategoryBreakApply(sync, kid);
        }
        finally
        {
            UsageRepository.BonusMinutesAdded -= onBonus;
            CategoryConfigCache.Changed -= onCache;
        }
    }

    /// <summary>
    /// category-breaks 4.7: the apply of categoryBreakRules. A list replaces the rules, an empty list removes them, null
    /// (an older server) keeps them, a bad rule refuses the revision, the guard key is never stored, and the Category Play
    /// Time survives an apply with the same rule.
    /// </summary>
    private static void CheckCategoryBreakApply(ServerPolicySync sync, User kid)
    {
        PolicyContent WithRules(IReadOnlyList<PolicyCategoryBreakRule>? rules, bool guard = true)
        {
            var policy = Policy(100, new PolicyBreakRule(true, 20, 10), []);
            policy = policy with { Users = [policy.Users[0] with { CategoryBreakRules = rules }] };
            return guard ? PolicyFeatures.WithGuard(policy) : policy;
        }
        var revision = Applied();

        sync.Apply(Document(++revision, WithRules([new PolicyCategoryBreakRule("Games", true, 60, 15)])));
        Debug.Assert(CategoryBreakRepository.GetRules(kid.Id).Single() is { Key: AppCategory.Games, Value: { Enabled: true, UseMinutes: 60, BreakMinutes: 15 } },
            "4.7: revision with a Games rule should store it (spec \"Games rule from the server\")");
        Debug.Assert(SettingsRepository.Get(PolicySettings.RequiresKey, "none") == "none", "4.7: the guard key should never be stored");

        // Spec "Category Play Time survives an apply": the same rule keeps the play time.
        CategoryBreakRepository.SaveState(kid.Id, AppCategory.Games, CategoryBreakState.Empty with { PlayMinutes = 40, LastPlayUtc = DateTime.UtcNow });
        sync.Apply(Document(++revision, WithRules([new PolicyCategoryBreakRule("Games", true, 60, 15)])));
        Debug.Assert(CategoryBreakRepository.GetState(kid.Id, AppCategory.Games).PlayMinutes == 40, "4.7: an apply should not change the Category Play Time");

        // Spec "Revision of an older server": no field keeps the rules.
        sync.Apply(Document(++revision, WithRules(null, guard: false)));
        Debug.Assert(CategoryBreakRepository.GetRule(kid.Id, AppCategory.Games) is { Enabled: true }, "4.7: a revision without the field should keep the rules");

        // Spec "Rule out of range": the whole revision is refused and the rules stay.
        Debug.Assert(Refusal(() => sync.Apply(Document(revision + 1, WithRules([new PolicyCategoryBreakRule("Games", true, 60, 2)])))) == PolicyApplyRefusal.InvalidContent,
            "4.7: a rule out of range should refuse the revision");
        Debug.Assert(Refusal(() => sync.Apply(Document(revision + 1, WithRules([new PolicyCategoryBreakRule("System", false, 60, 15)])))) == PolicyApplyRefusal.InvalidContent,
            "4.7: a rule for System should refuse the revision");
        Debug.Assert(Applied() == revision && CategoryBreakRepository.GetRule(kid.Id, AppCategory.Games) is { UseMinutes: 60 }, "4.7: a refused revision should keep the rules");

        // An empty list removes the rules. A running Category Break of a removed rule ends ("rule off") at the next step of
        // the enforcer, which saw the rule before the apply.
        var enforcer = new CategoryBreakEnforcer(new SessionTracker(Logger), new BreakEnforcer(Logger), Logger);
        var cbStart = DateTime.UtcNow.AddMinutes(-2);
        CategoryBreakRepository.SaveState(kid.Id, AppCategory.Games, new CategoryBreakState(0, cbStart, cbStart, cbStart.AddMinutes(15), true, true, true));
        enforcer.GetStatus(kid.Id);
        Debug.Assert(enforcer.IsRunning(kid.Id, AppCategory.Games), "4.7: the enforcer should see the running Category Break");
        sync.Apply(Document(++revision, WithRules([])));
        Debug.Assert(CategoryBreakRepository.GetRules(kid.Id).Count == 0, "4.7: an empty list should remove the rules");
        enforcer.Tick();
        Debug.Assert(!enforcer.IsRunning(kid.Id, AppCategory.Games)
            && !CategoryBreakRepository.GetState(kid.Id, AppCategory.Games).IsBreakRunning(DateTime.UtcNow),
            "4.7: a rule that an apply removed should end its running Category Break");
        Debug.Assert(EventRepository.GetEvents(userSid: KidSid).Any(e => e.EventType == EventType.CATEGORY_BREAK_ENDED && e.Details.Contains("rule off")),
            "4.7: the end should write CATEGORY_BREAK_ENDED with rule off");

        // The PC sends its rules in its policy (the Pairing), also as an empty list.
        CategoryBreakRepository.SetRule(kid.Id, AppCategory.Video, new CategoryBreakRule(false, 45, 10));
        var read = PolicyContentReader.Read(Day).Users.Single(u => u.Sid == KidSid).CategoryBreakRules;
        Debug.Assert(read is [{ Category: "Video", Enabled: false, UseMinutes: 45, BreakMinutes: 10 }], "4.7: the reader should send the stored rules");
        CategoryBreakRepository.DeleteRule(kid.Id, AppCategory.Video);
        CategoryBreakRepository.SaveState(kid.Id, AppCategory.Games, CategoryBreakState.Empty);
    }

    private static PolicyApplyRefusal? Refusal(Action apply)
    {
        try { apply(); return null; }
        catch (PolicyApplyException ex) { return ex.Refusal; }
    }

    // ── 6.3 The sync with a fake server ──

    private sealed class TestClock
    {
        public DateTimeOffset System = DateTimeOffset.UtcNow;
        public long Mono = 1_000_000;
        public DeviceRequestClock Create() => new(() => System, () => Mono);
    }

    private sealed class NonceStore : IRequestNonceStore
    {
        private readonly HashSet<string> _seen = [];
        public bool TryRecord(string deviceId, string nonce, DateTimeOffset serverNow) => _seen.Add(deviceId + "/" + nonce);
    }

    /// <summary>A fake Policy Server in memory: it records each request, checks its signature, and gives the set answer.</summary>
    private sealed class FakeServer(byte[] devicePublicKey) : HttpMessageHandler
    {
        private readonly NonceStore _nonces = new();
        public readonly List<(string Method, string Path, DeviceAuthorization? Auth, byte[] Body, bool SignatureValid)> Requests = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Poll = _ => Answer(204, DateTimeOffset.UtcNow);
        public int ResultStatus = 204;
        public TimeSpan Hold = TimeSpan.Zero;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Hold > TimeSpan.Zero)
                await Task.Delay(Hold, cancellationToken);
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            var header = request.Headers.TryGetValues("Authorization", out var values) ? values.First() : null;
            DeviceAuthorization.TryParse(header, out var auth);
            var path = request.RequestUri!.PathAndQuery;
            var valid = auth is not null && DeviceRequestVerifier.Verify(auth, devicePublicKey, request.Method.Method, path, body,
                DateTimeOffset.FromUnixTimeSeconds(auth.UnixSeconds), _nonces) == DeviceRequestVerdict.Valid;
            lock (Requests)
                Requests.Add((request.Method.Method, path, auth, body, valid));
            if (path.StartsWith("/api/device/commands/", StringComparison.Ordinal))
                return Answer(ResultStatus, DateTimeOffset.UtcNow);
            return Poll(request);
        }
    }

    private static HttpResponseMessage Answer(int status, DateTimeOffset date, byte[]? json = null)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(json ?? []) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        response.Headers.Date = date;
        return response;
    }

    private static HttpResponseMessage PollAnswer(DateTimeOffset date, SignedDocument? revision, params SignedDocument[] commands) =>
        Answer(200, date, PolicyJson.Serialize(new PollResponse(revision, commands)));

    private static int SyncEvents() => EventRepository.GetEvents().Count(e => e.EventType == EventType.SERVER_SYNC);

    private sealed class CountingRunner(IServerCommandRunner inner) : IServerCommandRunner
    {
        public readonly List<ServerCommand> Runs = [];

        public Task<ServerCommandResult> RunAsync(ServerCommand command, CancellationToken cancellationToken)
        {
            Runs.Add(command);
            return inner.RunAsync(command, cancellationToken);
        }
    }

    private static (ServerSyncSession Session, FakeServer Server, ServerSyncReporter Reporter, CountingRunner Runner) NewSession(
        IDeviceKey deviceKey, ServerLink link, DeviceRequestClock clock)
    {
        var server = new FakeServer(deviceKey.PublicKey);
        var client = new ServerDeviceClient(link, deviceKey, clock, server);
        var tracker = new SessionTracker(Logger); // no session: each user is "not signed in"
        var locker = new SessionLocker(Logger);
        var breaks = new BreakEnforcer(Logger);
        var telegram = new TelegramBotService(Logger);
        var enforcer = new CategoryEnforcer(tracker, new ForegroundHistory(), telegram, Logger);
        var runner = new CountingRunner(new ServerCommandRunner(new ParentActions(tracker, locker, enforcer, breaks, Logger), Logger));
        var reporter = new ServerSyncReporter(Logger);
        return (new ServerSyncSession(client, new ServerPolicySync(breaks, Logger), runner, reporter, Logger), server, reporter, runner);
    }

    private static async Task CheckSyncAsync(ECDsa serverKey, IDeviceKey deviceKey, ServerLink link, User kid)
    {
        var clock = new TestClock();
        var (session, server, reporter, _) = NewSession(deviceKey, link, clock.Create());
        var applied = Applied();
        var limitBefore = LimitRepository.GetByUserId(kid.Id)!.DailyMinutes;
        bool PolicyKept() => Applied() == applied && LimitRepository.GetByUserId(kid.Id)!.DailyMinutes == limitBefore;

        // Before the first answer the request time is the system clock.
        server.Poll = _ => Answer(204, clock.System);
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.Ok, "6.3: a 204 answer should be a valid answer");
        var first = server.Requests.Last();
        Debug.Assert(first.SignatureValid && first.Path == $"/api/device/poll?after={applied}&features=breaks_off_today%2Ccategory_breaks%2Ccategory_modes",
            "6.3 and category-breaks 4.7: the poll should be signed and name the features of the PC: " + first.Path);
        Debug.Assert(first.Auth!.UnixSeconds == clock.System.ToUnixTimeSeconds(), "6.3: before the first answer the request time is the system clock");

        // A clock change after the first answer does not change the request time (design D5).
        var serverDate = new DateTimeOffset(2031, 3, 10, 12, 0, 0, TimeSpan.Zero);
        server.Poll = _ => Answer(204, serverDate);
        await session.PollOnceAsync(CancellationToken.None);
        clock.System = serverDate.AddHours(-1); // the child sets the clock back
        clock.Mono += 10_000;                    // 10 seconds pass
        await session.PollOnceAsync(CancellationToken.None);
        var afterChange = server.Requests.Last();
        Debug.Assert(afterChange.Auth!.UnixSeconds == serverDate.AddSeconds(10).ToUnixTimeSeconds(),
            $"6.3: the request time should be the server Date plus the monotonic time: {afterChange.Auth.UnixSeconds} vs {serverDate.AddSeconds(10).ToUnixTimeSeconds()}");
        Debug.Assert(afterChange.SignatureValid, "6.3: the request after the clock change should be signed");

        // A PC that starts with a wrong system clock: the server refuses the request time (401) with its Date, and the
        // next request uses the server time and passes (fail closed at first, then recovery).
        var startClock = new TestClock { System = serverDate.AddHours(-1) };
        var (startSession, startServer, _, _) = NewSession(deviceKey, link, startClock.Create());
        startServer.Poll = request =>
        {
            DeviceAuthorization.TryParse(request.Headers.GetValues("Authorization").First(), out var auth);
            return Math.Abs(auth!.UnixSeconds - serverDate.ToUnixTimeSeconds()) > 300 ? Answer(401, serverDate) : Answer(204, serverDate);
        };
        Debug.Assert(await startSession.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.Failed, "6.3: a request with a wrong system clock should be refused");
        startClock.Mono += 2_000;
        Debug.Assert(await startSession.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.Ok, "6.3: the next request should use the server time of the refusal");
        Debug.Assert(startServer.Requests.Last().Auth!.UnixSeconds == serverDate.AddSeconds(2).ToUnixTimeSeconds(),
            "6.3: the request time after the refusal should be the server Date plus the monotonic time");

        // Bad signature, older revision, another Device ID: each keeps the applied policy and writes an event.
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var eventsBefore = SyncEvents();
        server.Poll = _ => PollAnswer(serverDate, Sign(otherKey, Document(applied + 1, Policy(5, null, []))));
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.RevisionRefused && reporter.LastKind == "BadSignature" && PolicyKept(),
            "6.3: a bad signature should keep the policy: " + reporter.LastKind);
        Debug.Assert(SyncEvents() == eventsBefore + 1, "6.3: a bad signature should write an event");
        Debug.Assert(ServerLinkRepository.Get()!.LastError?.StartsWith("BadSignature") == true, "6.3: the error should be in last_error");
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.RevisionRefused && SyncEvents() == eventsBefore + 1,
            "6.3: the same kind of failure should write at most one event per hour");

        server.Poll = _ => PollAnswer(serverDate, Sign(serverKey, Document(applied - 1, Policy(5, null, []))));
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.RevisionRefused && reporter.LastKind == "NotNewer" && PolicyKept(),
            "6.3: an older revision should keep the policy: " + reporter.LastKind);
        Debug.Assert(SyncEvents() == eventsBefore + 2, "6.3: an older revision should write an event");

        server.Poll = _ => PollAnswer(serverDate, Sign(serverKey, Document(applied + 1, Policy(5, null, []), "dev-other")));
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.RevisionRefused && reporter.LastKind == "OtherDevice" && PolicyKept(),
            "6.3: another Device ID should keep the policy: " + reporter.LastKind);

        // A secret in the settings refuses the revision.
        var secretPolicy = Policy(5, null, []) with { Settings = new Dictionary<string, string> { ["telegram_bot_token"] = "x" } };
        server.Poll = _ => PollAnswer(serverDate, Sign(serverKey, Document(applied + 1, secretPolicy)));
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.RevisionRefused && reporter.LastKind == "SettingNotAllowed" && PolicyKept(),
            "6.3: a secret in the settings should keep the policy: " + reporter.LastKind);

        // category-breaks 4.7, spec "Unknown feature": a revision that needs a later feature is refused, with an event and
        // the text of the Admin app.
        var laterPolicy = Policy(5, null, []) with
        {
            Settings = new Dictionary<string, string> { [PolicySettings.RequiresKey] = "category_breaks,later_feature" },
        };
        var unknownEvents = SyncEvents();
        server.Poll = _ => PollAnswer(serverDate, Sign(serverKey, Document(applied + 1, laterPolicy)));
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.RevisionRefused && reporter.LastKind == "UnknownFeature" && PolicyKept(),
            "4.7: a revision with an unknown feature should keep the policy: " + reporter.LastKind);
        Debug.Assert(SyncEvents() == unknownEvents + 1, "4.7: the refusal should write a SERVER_SYNC event");
        Debug.Assert(ServerLinkStatus.FeatureWarnings(ServerLinkRepository.Get(), [], false) == ServerLinkStatus.RevisionNeedsNewerVersion,
            "4.7: the Admin app should show that the revision needs a newer version");

        // 410: the server removed the Device. The PC keeps the policy and stays in Server Mode.
        server.Poll = _ => Answer(410, serverDate);
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.Failed && PolicyKept(), "6.3: 410 should keep the policy");
        Debug.Assert(ServerLinkRepository.Get() is { RemovedByServer: true } && ServerMode.IsServerMode, "6.3: 410 should set removed_by_server and keep Server Mode");

        // A network error keeps the policy.
        server.Poll = _ => throw new HttpRequestException("no route to host");
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.Failed && reporter.LastKind == "connection" && PolicyKept(), "6.3: a network error should keep the policy");

        // A valid newer revision applies, and the status is clean again.
        server.Poll = _ => PollAnswer(serverDate, Sign(serverKey, Document(applied + 1, Policy(110, new PolicyBreakRule(true, 60, 10), []))));
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.Ok, "6.3: a valid newer revision should apply");
        Debug.Assert(Applied() == applied + 1 && LimitRepository.GetByUserId(kid.Id)!.DailyMinutes == 110, "6.3: the new limit should apply");
        var status = ServerLinkRepository.Get()!;
        Debug.Assert(!status.RemovedByServer && status.LastError is null && status.LastContactUtc is not null, "6.3: a valid answer should clear the status");
        Debug.Assert(server.Requests.Last().Path == DeviceRoutes.PollAfter(applied, PolicyFeatures.PollQueryValue), "6.3: the poll should name the applied revision");
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(server.Requests.Last().Path == DeviceRoutes.PollAfter(applied + 1, PolicyFeatures.PollQueryValue), "6.3: the next poll should name the new revision");
        Debug.Assert(server.Requests.All(r => r.SignatureValid), "6.3: each request should be signed with the Device Key");
    }

    // ── 13.3 Server Commands ──

    private static async Task CheckCommandsAsync(ECDsa serverKey, IDeviceKey deviceKey, ServerLink link, User kid)
    {
        var clock = new TestClock();
        var (session, server, reporter, runner) = NewSession(deviceKey, link, clock.Create());
        var serverDate = new DateTimeOffset(2031, 3, 10, 13, 0, 0, TimeSpan.Zero);
        clock.System = serverDate;

        ServerCommandDocument Command(string kind, DateTimeOffset notAfter, ServerCommandParameters? parameters = null) =>
            new(ServerCommandCheck.NewCommandId(), DeviceId, kind, KidSid, parameters, notAfter);

        // A lock for a user without a session: not_signed_in, sent to the server.
        var lockCommand = Command(ServerCommandCheck.KindLock, serverDate.AddMinutes(2), new ServerCommandParameters(15, "Abendessen"));
        var signedLock = Sign(serverKey, lockCommand);
        server.Poll = _ => PollAnswer(serverDate, null, signedLock);
        Debug.Assert(await session.PollOnceAsync(CancellationToken.None) == ServerPollOutcome.Ok, "13.3: a poll with a command should be a valid answer");
        Debug.Assert(runner.Runs.Count == 1 && ServerCommandRepository.Contains(lockCommand.CommandId), "13.3: the lock should run one time and its id be recorded");
        var resultPost = server.Requests.Single(r => r.Path == DeviceRoutes.CommandResult(lockCommand.CommandId));
        var sentResult = PolicyJson.Deserialize<ServerCommandResult>(resultPost.Body);
        Debug.Assert(sentResult.Result == ServerCommandResult.NotSignedIn && resultPost.SignatureValid, "13.3: a user without a session should give not_signed_in: " + sentResult.Result);
        Debug.Assert(ServerCommandRepository.GetUnsentResults().Count == 0, "13.3: the sent result should be marked");

        // The same command again (a replay or a second delivery): it does not run again.
        server.Poll = _ => PollAnswer(serverDate.AddSeconds(5), null, signedLock);
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(runner.Runs.Count == 1, "13.3: a replayed command should not run again");

        // An expired command does not run, also with the system clock set back by one hour.
        var later = serverDate.AddMinutes(10);
        clock.System = later.AddHours(-1);
        var expired = Command(ServerCommandCheck.KindLock, later.AddSeconds(-30), new ServerCommandParameters(15, null));
        server.Poll = _ => PollAnswer(later, null, Sign(serverKey, expired));
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(runner.Runs.Count == 1 && reporter.LastKind == "command_Expired", "13.3: an expired command should not run: " + reporter.LastKind);
        Debug.Assert(!ServerCommandRepository.Contains(expired.CommandId), "13.3: an expired command should not be recorded");

        // A refused revision does not stop a command of the same answer (design D18).
        using (var badRevisionKey = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var withRefused = Command(ServerCommandCheck.KindLock, later.AddMinutes(2), new ServerCommandParameters(10, null));
            server.Poll = _ => PollAnswer(later, Sign(badRevisionKey, Document(Applied() + 1, Policy(5, null, []))), Sign(serverKey, withRefused));
            var outcome = await session.PollOnceAsync(CancellationToken.None);
            Debug.Assert(outcome == ServerPollOutcome.RevisionRefused, "13.3: a refused revision should give RevisionRefused: " + outcome);
            Debug.Assert(runner.Runs.Count == 2 && runner.Runs[1].CommandId == withRefused.CommandId,
                "13.3: the command of an answer with a refused revision should run");
        }

        // A command signed by another key does not run.
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        server.Poll = _ => PollAnswer(later, null, Sign(otherKey, Command(ServerCommandCheck.KindSignOut, later.AddMinutes(2))));
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(runner.Runs.Count == 2 && reporter.LastKind == "command_BadSignature", "13.3: a bad signature should not run: " + reporter.LastKind);

        // end_break without a running Break: no_break (it needs no session). The result send fails first and is retried.
        BreakRepository.SaveState(kid.Id, BreakState.Empty);
        server.ResultStatus = 500;
        // The SID in lower case: the lookup ignores the letter case, as for the sessions.
        var endBreak = new ServerCommandDocument(ServerCommandCheck.NewCommandId(), DeviceId, ServerCommandCheck.KindEndBreak,
            KidSid.ToLowerInvariant(), null, later.AddMinutes(2));
        server.Poll = _ => PollAnswer(later, null, Sign(serverKey, endBreak));
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(runner.Runs.Count == 3, "13.3: end_break should run");
        Debug.Assert(ServerCommandRepository.GetUnsentResults().SingleOrDefault() is { Result: ServerCommandResult.NoBreak },
            "13.3: end_break without a Break should give no_break, kept for a later send");
        server.ResultStatus = 204;
        server.Poll = _ => Answer(204, later);
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(ServerCommandRepository.GetUnsentResults().Count == 0, "13.3: the next poll should send the kept result");
        Debug.Assert(server.Requests.Count(r => r.Path == DeviceRoutes.CommandResult(endBreak.CommandId)) == 2, "13.3: the result should be sent again");

        // category-breaks 4.7: end_category_break. Without a running Category Break: no_break; with one: done, and only the
        // Games Category Break ends (spec "The session Break stays").
        CategoryBreakRepository.SetRule(kid.Id, AppCategory.Games, new CategoryBreakRule(true, 60, 15));
        var cbStart = DateTime.UtcNow.AddMinutes(-2);
        CategoryBreakRepository.SaveState(kid.Id, AppCategory.Games, CategoryBreakState.Empty);
        string? ResultOf(string commandId) => server.Requests.Where(r => r.Path == DeviceRoutes.CommandResult(commandId))
            .Select(r => PolicyJson.Deserialize<ServerCommandResult>(r.Body).Result).LastOrDefault();
        ServerCommandDocument EndCategoryBreak(DateTimeOffset? start) => new(ServerCommandCheck.NewCommandId(), DeviceId,
            ServerCommandCheck.KindEndCategoryBreak, KidSid, new ServerCommandParameters(BreakStartedUtc: start, Category: "Games"), later.AddMinutes(2));
        var noCategoryBreak = EndCategoryBreak(null);
        server.Poll = _ => PollAnswer(later, null, Sign(serverKey, noCategoryBreak));
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(ResultOf(noCategoryBreak.CommandId) == ServerCommandResult.NoBreak,
            "4.7: end_category_break without a running Category Break should give no_break");

        CategoryBreakRepository.SaveState(kid.Id, AppCategory.Games,
            new CategoryBreakState(0, cbStart, cbStart, cbStart.AddMinutes(15), true, true, true));
        var sessionBreakStart = DateTime.UtcNow.AddMinutes(-1);
        BreakRepository.SaveState(kid.Id, new BreakState(0, sessionBreakStart, sessionBreakStart, sessionBreakStart.AddMinutes(10), true, true));
        var oldButton = EndCategoryBreak(new DateTimeOffset(cbStart.AddMinutes(-30)));
        server.Poll = _ => PollAnswer(later, null, Sign(serverKey, oldButton));
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(ResultOf(oldButton.CommandId) == ServerCommandResult.NoBreak
            && CategoryBreakRepository.GetState(kid.Id, AppCategory.Games).IsBreakRunning(DateTime.UtcNow),
            "4.7: end_category_break with the start of an ended break should change nothing (spec \"Break already over\")");
        var rightButton = EndCategoryBreak(new DateTimeOffset(cbStart));
        server.Poll = _ => PollAnswer(later, null, Sign(serverKey, rightButton));
        await session.PollOnceAsync(CancellationToken.None);
        Debug.Assert(ResultOf(rightButton.CommandId) == ServerCommandResult.Done
            && !CategoryBreakRepository.GetState(kid.Id, AppCategory.Games).IsBreakRunning(DateTime.UtcNow),
            "4.7: end_category_break should end the Games Category Break");
        Debug.Assert(BreakRepository.GetState(kid.Id).IsBreakRunning(DateTime.UtcNow), "4.7: end_category_break should not end the session Break");
        BreakRepository.SaveState(kid.Id, BreakState.Empty);
        CategoryBreakRepository.DeleteRule(kid.Id, AppCategory.Games);

        // A command with an id but without a result (the service stopped) never runs again and gets "failed".
        using (var connection = DatabaseManager.CreateConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "UPDATE server_commands SET result = NULL, result_sent = 0 WHERE command_id = @id";
            cmd.Parameters.AddWithValue("@id", endBreak.CommandId);
            cmd.ExecuteNonQuery();
        }
        Debug.Assert(ServerCommandRepository.FailUnfinished(ServerCommandResult.Failed, "stopped") == 1, "13.3: an unfinished command should get failed");
        Debug.Assert(ServerCommandRepository.DeleteExpired(later.AddDays(8)) >= 3 && !ServerCommandRepository.Contains(lockCommand.CommandId),
            "13.3: the ids should go after 7 days");
    }

    // ── 6.3 The TLS pin, with a real HTTPS server on the loopback ──

    private static async Task CheckPinAsync(IDeviceKey deviceKey, ServerLink link)
    {
        using var certKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=pcs-test", certKey, HashAlgorithmName.SHA256);
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        // SslStream on Windows needs a key that is not ephemeral: export and load it again.
        // An SSH session can have no access to the key store of the user profile; the machine store works for an administrator.
        var pfx = ephemeral.Export(X509ContentType.Pfx);
        X509Certificate2 loaded;
        try { loaded = X509CertificateLoader.LoadPkcs12(pfx, null); }
        catch (CryptographicException) { loaded = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.MachineKeySet); }
        using var certificate = loaded;
        var pin = ServerDeviceClient.SpkiPin(certificate);

        Debug.Assert(ServerDeviceClient.IsTrustedCertificate(certificate, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, pin),
            "6.3: a certificate with the pin should pass");
        Debug.Assert(!ServerDeviceClient.IsTrustedCertificate(certificate, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, new byte[32]),
            "6.3: a certificate with another pin should fail");
        Debug.Assert(!ServerDeviceClient.IsTrustedCertificate(certificate, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors, null),
            "6.3: an untrusted certificate without a pin should fail");
        Debug.Assert(ServerDeviceClient.IsTrustedCertificate(certificate, System.Net.Security.SslPolicyErrors.None, null),
            "6.3: a certificate that the OS trusts should pass");

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)));
        await using var app = builder.Build();
        app.MapGet("/api/device/poll", (HttpContext ctx) => Results.StatusCode(204));
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var port = new Uri(address).Port;
        var url = $"https://127.0.0.1:{port}";

        var clock = new DeviceRequestClock(() => DateTimeOffset.UtcNow, () => Environment.TickCount64);
        using (var pinned = new ServerDeviceClient(link with { ServerUrl = url, TlsPin = pin }, deviceKey, clock))
        {
            var answer = await pinned.PollAsync(0, CancellationToken.None);
            Debug.Assert(answer.Status == 204 && answer.Date is not null, "6.3: the pinned server should answer: " + answer.Status);
            Debug.Assert(clock.HasServerTime, "6.3: the Date of a valid answer should go into the clock");
        }

        foreach (var badPin in new[] { null, new byte[32] })
        {
            using var unpinned = new ServerDeviceClient(link with { ServerUrl = url, TlsPin = badPin }, deviceKey, clock);
            var failed = false;
            try { await unpinned.PollAsync(0, CancellationToken.None); }
            catch (HttpRequestException) { failed = true; }
            Debug.Assert(failed, "6.3: a self-signed certificate without the right pin should be a connection error");
        }

        var httpRefused = false;
        try { _ = new ServerDeviceClient(link with { ServerUrl = "http://127.0.0.1:1" }, deviceKey, clock); }
        catch (ArgumentException) { httpRefused = true; }
        Debug.Assert(httpRefused, "6.3: a plain http address should be refused");
        await app.StopAsync();
    }

    // ── 7.1 The local web admin in Server Mode ──

    private static async Task CheckWebAdminAsync(ServerLink link, User kid)
    {
        var tracker = new SessionTracker(Logger);
        var telegram = new TelegramBotService(Logger);
        var history = new ForegroundHistory();
        var enforcer = new CategoryEnforcer(tracker, history, telegram, Logger);
        var agents = new ParentalControl.Domain.Sessions.AgentLaunchRegistry();
        var launch = new ParentalControl.Domain.Sessions.AgentLaunchRecord(88, new ParentalControl.Domain.Sessions.ProcessIdentity(8888, DateTime.UtcNow), kid.Sid);
        agents.Record(launch);
        var tokens = new ParentalControl.Domain.Requests.RequestTokenStore(agents);
        var locker = new SessionLocker(Logger);
        var breaks = new BreakEnforcer(Logger);
        var requests = new AgentRequests(tracker, enforcer, breaks, locker, telegram, Logger, tokens);
        var host = new WebServerHost(tracker, telegram, Logger, history, enforcer, breaks, sessionLocker: locker, agentRequests: requests);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        host.ConfigureApp(app);
        await app.StartAsync();
        var baseUrl = app.Urls.First().TrimEnd('/');
        using var http = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });

        // A set-up sign-in with a known secret.
        var secret = TotpService.GenerateSecret();
        TotpSecret.TryDecode(secret, out var secretKey);
        var now = DateTimeOffset.UtcNow;
        AdminAccessRepository.CompleteSetup(secret, Totp.StepAt(now) - 3, now);
        string Code() => Totp.ComputeCode(secretKey, Totp.StepAt(DateTimeOffset.UtcNow));
        HttpContent Json(string json) => new StringContent(json, Encoding.UTF8, "application/json");
        bool HasSessionCookie(HttpResponseMessage r) =>
            r.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith(AdminAccessService.CookieName + "=", StringComparison.Ordinal)
                && !c.StartsWith(AdminAccessService.CookieName + "=;", StringComparison.Ordinal));

        try
        {
            ServerLinkRepository.Save(link);
            var expected = ServerModeTexts.Managed(ServerUrl);

            // The login with a valid code: 403 with the server text, no Admin Session.
            var login = await http.PostAsync(baseUrl + "/api/admin/login", Json($$"""{"code":"{{Code()}}"}"""));
            var loginBody = await login.Content.ReadAsStringAsync();
            Debug.Assert((int)login.StatusCode == 403 && !HasSessionCookie(login), "7.1: the login should answer 403 without an Admin Session: " + login.StatusCode);
            Debug.Assert(JsonDocument.Parse(loginBody).RootElement.GetProperty("message").GetString() == expected, "7.1: the login should give the server text: " + loginBody);

            // A policy route: 403, and the limit does not change.
            var gamesBefore = CategoryRepository.GetLimits()[AppCategory.Games];
            var put = await http.PutAsync(baseUrl + "/api/admin/categories", Json("""{"category":"Games","weekdayMinutes":999,"weekendMinutes":999}"""));
            Debug.Assert((int)put.StatusCode == 403 && CategoryRepository.GetLimits()[AppCategory.Games] == gamesBefore, "7.1: a policy route should answer 403 and change nothing");
            foreach (var path in new[] { "/api/admin/dashboard", "/api/admin/settings", "/api/admin/breaks", "/api/admin/category-breaks" })
                Debug.Assert((int)(await http.GetAsync(baseUrl + path)).StatusCode == 403, "7.1: each admin route should answer 403: " + path);
            // category-breaks 4.5, spec "Local change in Server Mode": the PUT answers 403 and keeps the old rule.
            var cbPut = await http.PutAsync(baseUrl + "/api/admin/category-breaks/1/Games", Json("""{"enabled":true,"useMinutes":60,"breakMinutes":15}"""));
            Debug.Assert((int)cbPut.StatusCode == 403 && CategoryBreakRepository.GetRule(1, AppCategory.Games) is null,
                "category-breaks 4.5: a local PUT in Server Mode should answer 403 and store nothing");
            Debug.Assert((int)(await http.PostAsync(baseUrl + "/api/admin/logout", Json("{}"))).StatusCode == 403, "7.1: the logout should answer 403");

            // /admin serves the view "managed".
            var page = await (await http.GetAsync(baseUrl + "/admin")).Content.ReadAsStringAsync();
            Debug.Assert(page.Contains("content=\"managed\"", StringComparison.Ordinal) || page.Contains("web admin is not part of this build", StringComparison.Ordinal),
                "7.1: /admin should serve the view managed");

            // The child routes stay: /request and /api/request pass the token check.
            var token = requests.IssueRequestToken(launch)!;
            var withToken = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/api/request") { Content = Json("""{"requestType":"extension","minutes":0,"reason":"x"}""") };
            withToken.Headers.Add("Cookie", $"{ParentalControl.Domain.Requests.RequestTokenStore.CookieName}={token}");
            var apiRequest = await http.SendAsync(withToken);
            Debug.Assert((int)apiRequest.StatusCode == 400, "7.1: /api/request should run its handler in Server Mode (400 for 0 minutes): " + apiRequest.StatusCode);
            var noToken = await http.PostAsync(baseUrl + "/api/request", Json("{}"));
            Debug.Assert((int)noToken.StatusCode == 401, "7.1: /api/request without a token should still give 401: " + noToken.StatusCode);

            // After the unpair the local login works again with the same secret.
            ServerLinkRepository.Delete();
            var loginAgain = await http.PostAsync(baseUrl + "/api/admin/login", Json($$"""{"code":"{{Code()}}"}"""));
            Debug.Assert((int)loginAgain.StatusCode == 302 && HasSessionCookie(loginAgain), "7.1: after the unpair the login should work: " + loginAgain.StatusCode);
            var adminPage = await (await http.GetAsync(baseUrl + "/admin")).Content.ReadAsStringAsync();
            Debug.Assert(!adminPage.Contains("content=\"managed\"", StringComparison.Ordinal), "7.1: after the unpair /admin should not be managed");
        }
        finally
        {
            ServerLinkRepository.Delete();
            await app.StopAsync();
        }
    }

    // ── 6.3 The start and the stop of the worker from the read of server_link ──

    private static async Task CheckWorkerAsync(IDeviceKey deviceKey, ServerLink link)
    {
        var keyOpens = 0;
        var server = new FakeServer(deviceKey.PublicKey) { Hold = TimeSpan.FromMilliseconds(200) };
        var breaks = new BreakEnforcer(Logger);
        var worker = new ServerSyncWorker(new ServerPolicySync(breaks, Logger), new NoCommands(), new NoServerUsageUploader(), Logger)
        {
            OpenDeviceKey = _ => { Interlocked.Increment(ref keyOpens); return new DeviceKeyHandle(deviceKey, null); },
            CreateHandler = _ => server,
        };
        using var cts = new CancellationTokenSource();

        ServerLinkRepository.Delete();
        await worker.CheckModeAsync(cts.Token);
        Debug.Assert(!worker.IsConnectionRunning && keyOpens == 0 && server.Requests.Count == 0, "6.3: Local Mode should open no key and send no request");

        ServerLinkRepository.Save(link);
        await worker.CheckModeAsync(cts.Token);
        Debug.Assert(worker.IsConnectionRunning && keyOpens == 1 && worker.CurrentClient is not null, "6.3: a server_link row should start the sync");
        var wait = Stopwatch.StartNew();
        while (server.Requests.Count == 0 && wait.Elapsed < TimeSpan.FromSeconds(10))
            await Task.Delay(50);
        Debug.Assert(server.Requests.Count > 0, "6.3: the started sync should poll the server");
        await worker.CheckModeAsync(cts.Token);
        Debug.Assert(worker.IsConnectionRunning && keyOpens == 1, "6.3: the same row should keep the running sync");

        ServerLinkRepository.Delete();
        await worker.CheckModeAsync(cts.Token);
        Debug.Assert(!worker.IsConnectionRunning && worker.CurrentClient is null, "6.3: a deleted row should stop the sync");
        var count = server.Requests.Count;
        await Task.Delay(600);
        Debug.Assert(server.Requests.Count == count, "6.3: a stopped sync should send no request");
        cts.Cancel();
    }

    private sealed class NoCommands : IServerCommandRunner
    {
        public Task<ServerCommandResult> RunAsync(ServerCommand command, CancellationToken cancellationToken) =>
            Task.FromResult(new ServerCommandResult(ServerCommandResult.Failed, "test"));
    }
}
