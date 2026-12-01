using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Services;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Service;
using ParentalControl.Service.ServerSync;

/// <summary>
/// The Windows checks of server-telegram on the PC: the tables (task 8.2), no Telegram in Server Mode (8.1), the Parent
/// Alerts through the server (8.3, 8.4), the Grace Requests (9.1), the Request Decisions (9.2) and the commands of the
/// buttons (10.1). The pure rules have xUnit tests in ParentalControl.Domain.Tests.
/// </summary>
static class ServerTelegramChecks
{
    private const string KidSid = "S-1-5-21-777777-1-1-1001";
    private static readonly Serilog.ILogger Logger = new Serilog.LoggerConfiguration().CreateLogger();

    public static async Task RunAsync()
    {
        Console.WriteLine("\nTesting Telegram through the Policy Server on the PC (server-telegram)...");
        using var serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var deviceEcdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var deviceKey = new EcdsaDeviceKey(deviceEcdsa);
        var link = new ServerLink("https://pcs-telegram.test", "dev-telegram-1", serverKey.ExportSubjectPublicKeyInfo(), null);
        var kid = UserRepository.Upsert(KidSid, "TelegramKid", true);
        var presetBefore = SettingsRepository.GetLanguagePreset();
        try
        {
            // The shared test database: other checks leave queue rows and requests. The outbox works on all of them.
            Sql("DELETE FROM pending_telegram_queue");
            Sql("UPDATE grace_requests SET server_sent_at_utc = '2000-01-01T00:00:00Z' WHERE server_sent_at_utc IS NULL");
            CheckTables();
            await CheckGateAsync(link);
            await CheckAlertsAsync(deviceKey, link);
            await CheckRequestsAsync(deviceKey, link, kid);
            await CheckDecisionsAsync(serverKey, deviceKey, link, kid);
            await CheckCommandsAsync();
            await CheckBotMoveAsync(deviceKey, link);
        }
        finally
        {
            ServerContact.Reset();
            TelegramServerModeGate.IsServerMode = ServerMode.IsServerModeNow;
            SettingsRepository.Set(SettingsRepository.KeyLanguagePreset, presetBefore);
            ServerLinkRepository.Delete();
            Sql("DELETE FROM pending_telegram_queue WHERE notification_type LIKE 'server:%'");
            Sql("DELETE FROM grace_requests WHERE user_id = @u", ("@u", kid.Id));
            Sql("DELETE FROM server_decisions");
            UserRepository.DeleteBySid(KidSid);
        }
        Console.WriteLine("✅ Telegram through the Policy Server on the PC Passed.");
    }

    private static void Sql(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    private static long Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static long ServerRows() => Scalar("SELECT COUNT(*) FROM pending_telegram_queue WHERE notification_type LIKE 'server:%'");

    // ── 8.2 ──

    private static void CheckTables()
    {
        foreach (var (table, column) in new[]
        {
            ("pending_telegram_queue", "alert_id"), ("grace_requests", "server_sent_at_utc"), ("server_link", "server_features"),
            ("server_decisions", "decision_id"), ("server_decisions", "ack_sent"),
        })
        {
            Debug.Assert(Scalar($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}'") == 1,
                $"8.2: the column {table}.{column} should exist after the upgrade");
        }
    }

    // ── 8.1 ──

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Count;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Count);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static async Task CheckGateAsync(ServerLink link)
    {
        // The gate lets nothing through in Server Mode, and everything in Local Mode.
        var inner = new CountingHandler();
        using var http = new HttpClient(new TelegramServerModeGate(inner));
        TelegramServerModeGate.IsServerMode = () => true;
        var refused = false;
        try { await http.GetAsync("https://api.telegram.org/bot1:x/getUpdates"); }
        catch (HttpRequestException) { refused = true; }
        Debug.Assert(refused && inner.Count == 0, "8.1: the gate should send nothing to Telegram in Server Mode");
        TelegramServerModeGate.IsServerMode = () => false;
        await http.GetAsync("https://api.telegram.org/bot1:x/getMe");
        Debug.Assert(inner.Count == 1, "8.1: the gate should send in Local Mode");
        TelegramServerModeGate.IsServerMode = ServerMode.IsServerModeNow;

        // In Server Mode the bot of the PC queues its alerts for the server and checks no internet at Telegram.
        ServerLinkRepository.Save(link);
        var bot = new TelegramBotService(Logger);
        var before = ServerRows();
        Debug.Assert(await bot.SendUserSignInNotificationAsync("TelegramKid", "PC", DateTime.Now, 45, new TimeOnly(8, 0), new TimeOnly(20, 0)),
            "8.1: a sign-in notice should wait for the server");
        Debug.Assert(ServerRows() == before + 1, "8.3: the sign-in notice should be a row of the database queue");
        Debug.Assert(!await TelegramBotService.CheckConnectivityAsync(), "8.1: in Server Mode the PC should not ask Telegram");
        Debug.Assert(await bot.ProcessPendingQueueAsync() == 0, "8.1: in Server Mode the PC should not drain the queue to Telegram");
        Debug.Assert(!await bot.SendGraceRequestAlertAsync(new GraceRequest { Id = 1, Reason = "x" }, "TelegramKid"),
            "8.1: in Server Mode the PC should send no request card to Telegram");
        ServerLinkRepository.Delete();
        Sql("DELETE FROM pending_telegram_queue WHERE notification_type LIKE 'server:%'");
    }

    // ── 8.3, 8.4 ──

    /// <summary>A fake Policy Server for the outbox: the paths it got, and the answer of each path.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public readonly List<(string Path, byte[] Body)> Requests = [];
        public bool Down;
        public string Features = "telegram";
        public int OfferStatus = 200;
        public TelegramBotOfferResult OfferResult = new(true);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            var path = request.RequestUri!.AbsolutePath;
            lock (Requests) Requests.Add((path, body));
            if (Down)
                throw new HttpRequestException("connection refused");
            byte[] json = [];
            if (path == TelegramRoutes.Alerts)
            {
                var batch = PolicyJson.Deserialize<ParentAlertBatch>(body);
                json = PolicyJson.Serialize(new ParentAlertBatchResult(batch.Alerts.Select(a => a.AlertId).ToList(), []));
            }
            else if (path == TelegramRoutes.GraceRequests)
            {
                json = PolicyJson.Serialize(new DeviceGraceRequestResult(true));
            }
            var status = HttpStatusCode.OK;
            if (path == TelegramRoutes.TelegramOffer)
            {
                status = (HttpStatusCode)OfferStatus;
                json = OfferStatus == 200 ? PolicyJson.Serialize(OfferResult) : [];
            }
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(json) };
            response.Headers.Date = DateTimeOffset.UtcNow;
            response.Headers.TryAddWithoutValidation(TelegramRoutes.FeaturesHeader, Features);
            return response;
        }

        public int Count(string path) { lock (Requests) return Requests.Count(r => r.Path == path); }
    }

    private static async Task CheckAlertsAsync(IDeviceKey deviceKey, ServerLink link)
    {
        ServerLinkRepository.Save(link);
        var server = new FakeServer();
        using var client = new ServerDeviceClient(link, deviceKey, DeviceRequestClock.CreateDefault(), server);
        var sync = new ServerTelegramSync(Logger);
        try
        {
            // The Storage Lockdown alert in Server Mode: memory only, no database row (design D6).
            var outbox = new ParentAlertOutbox((_, _) => Task.FromResult(false), () => "1", Logger) { IsServerMode = () => true };
            var rows = Scalar("SELECT COUNT(*) FROM pending_telegram_queue");
            outbox.Post("Speicher voll");
            var held = ServerAlertQueue.PeekTexts(ServerAlertQueue.MaxTextsInMemory).LastOrDefault();
            Debug.Assert(Scalar("SELECT COUNT(*) FROM pending_telegram_queue") == rows && held is { Payload.Text: "Speicher voll" },
                "8.3: the Storage Lockdown alert should write no row and wait in memory");

            ServerAlertQueue.Enqueue(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: "TelegramKid", RemainingMinutes: 30), DateTime.Now);

            // 8.4: a server without the feature "telegram": the alerts wait.
            ServerContact.Reset();
            await sync.SendPendingAsync(client, CancellationToken.None);
            Debug.Assert(server.Count(TelegramRoutes.Alerts) == 0 && ServerRows() == 1, "8.4: without the feature the alerts should wait");

            // The server is down: the alert waits.
            ServerContact.RecordFeatures("telegram");
            server.Down = true;
            try { await sync.SendPendingAsync(client, CancellationToken.None); }
            catch (HttpRequestException) { }
            Debug.Assert(ServerRows() == 1, "8.3: the alert should wait while the server is down");

            // The server is back: the alert goes, with its id, and the row goes away; the text alert goes too.
            server.Down = false;
            await sync.SendPendingAsync(client, CancellationToken.None);
            Debug.Assert(ServerRows() == 0, "8.3: the server confirmed the alert, so its row should be gone");
            var sent = server.Requests.Where(r => r.Path == TelegramRoutes.Alerts).Select(r => PolicyJson.Deserialize<ParentAlertBatch>(r.Body))
                .SelectMany(b => b.Alerts).ToList();
            Debug.Assert(sent.Any(a => a.Kind == ParentAlertKinds.UserSignIn && a.Payload.Username == "TelegramKid" && ParentAlertCheck.IsAlertId(a.AlertId)),
                "8.3: the server should get the typed sign-in alert with an id");
            Debug.Assert(sent.Any(a => a.AlertId == held!.AlertId && a.Payload.Text == "Speicher voll")
                         && ServerAlertQueue.PeekTexts(ServerAlertQueue.MaxTextsInMemory).All(a => a.AlertId != held!.AlertId),
                "8.3: the text alert should go as plain text and leave the memory queue");

            // category-breaks 4.7: the Category Break notice goes to the server only if it names category_breaks.
            var bot = new TelegramBotService(Logger);
            var kid = UserRepository.GetBySid(KidSid)!;
            var start = DateTime.UtcNow;
            ServerContact.RecordFeatures("telegram");
            Debug.Assert(!await bot.SendCategoryBreakStartedNoticeAsync(kid.Id, kid.Username, AppCategory.Games, start, start.AddMinutes(15))
                && ServerRows() == 0, "4.7: a server without category_breaks should get no Category Break notice");
            ServerContact.RecordFeatures("telegram,category_breaks");
            Debug.Assert(await bot.SendCategoryBreakStartedNoticeAsync(kid.Id, kid.Username, AppCategory.Games, start, start.AddMinutes(15))
                && ServerRows() == 1, "4.7: a server with category_breaks should get the Category Break notice");
            await sync.SendPendingAsync(client, CancellationToken.None);
            var notice = server.Requests.Where(r => r.Path == TelegramRoutes.Alerts).Select(r => PolicyJson.Deserialize<ParentAlertBatch>(r.Body))
                .SelectMany(b => b.Alerts).LastOrDefault(a => a.Kind == ParentAlertKinds.CategoryBreakStarted);
            Debug.Assert(notice is { Payload.Category: "Games", Payload.Sid: KidSid } && ParentAlertCheck.Error(notice) is null,
                "4.7: the alert should carry the SID, the category, the start and the end");
            ServerContact.RecordFeatures("telegram");
        }
        finally
        {
            ServerLinkRepository.Delete();
        }
    }

    // ── 9.1 ──

    private static async Task CheckRequestsAsync(IDeviceKey deviceKey, ServerLink link, User kid)
    {
        ServerLinkRepository.Save(link);
        var server = new FakeServer();
        using var client = new ServerDeviceClient(link, deviceKey, DeviceRequestClock.CreateDefault(), server);
        var sync = new ServerTelegramSync(Logger);
        try
        {
            // Without a server contact in the last 2 minutes the request page answers as without internet.
            ServerContact.Reset();
            Debug.Assert(!ServerContact.CanSendRequests, "9.1: without a server contact the PC should take no request");
            var ticks = 0L;
            ServerContact.Ticks = () => ticks;
            ServerContact.RecordContact();
            ServerContact.RecordFeatures("telegram");
            Debug.Assert(ServerContact.CanSendRequests, "9.1: a fresh contact with the bot should allow a request");
            ticks = (long)TimeSpan.FromMinutes(10).TotalMilliseconds;
            Debug.Assert(!ServerContact.CanSendRequests, "9.1: a contact 10 minutes ago should not allow a request");
            ServerContact.Ticks = () => Environment.TickCount64;

            var request = GraceRequestRepository.Create(kid.Id, ControlTime.Current.Today, 30, "<b>Bitte</b>");
            server.Down = true;
            try { await sync.SendPendingAsync(client, CancellationToken.None); }
            catch (HttpRequestException) { }
            Debug.Assert(GraceRequestRepository.GetUnsentToServer(100).Any(r => r.Id == request.Id), "9.1: the request should wait while the server is down");

            server.Down = false;
            List<DeviceGraceRequest> Posts() => server.Requests.Where(r => r.Path == TelegramRoutes.GraceRequests)
                .Select(r => PolicyJson.Deserialize<DeviceGraceRequest>(r.Body)).Where(r => r.LocalId == request.Id).ToList();
            await sync.SendPendingAsync(client, CancellationToken.None);
            var afterConfirm = Posts().Count;
            await sync.SendPendingAsync(client, CancellationToken.None);
            Debug.Assert(afterConfirm >= 1 && Posts().Count == afterConfirm, "9.1: a confirmed request should not go again");
            var wire = Posts()[^1];
            Debug.Assert(wire is { Kind: DeviceGraceRequest.KindExtension, Minutes: 30, Sid: KidSid, Reason: "<b>Bitte</b>" } && wire.LocalId == request.Id,
                "9.1: the server should get the request with its local id");
            Debug.Assert(GraceRequestRepository.GetById(request.Id)!.Status == "PENDING", "9.1: the request should stay pending on the PC");
            GraceRequestRepository.Resolve(request.Id, "DECLINED");
        }
        finally
        {
            ServerContact.Ticks = () => Environment.TickCount64;
            ServerLinkRepository.Delete();
        }
    }

    // ── 9.2 ──

    private sealed class RecordingNotifier : IChildNotifier
    {
        public readonly List<(string Sid, string Title, string Body)> Shown = [];

        public int Show(string userSid, string title, string body, bool isWarning)
        {
            Shown.Add((userSid, title, body));
            return 1;
        }
    }

    private static SignedDocument Sign(ECDsa key, RequestDecisionDocument document)
    {
        var bytes = PolicyJson.Serialize(document);
        return new SignedDocument(bytes, P256Signature.Sign(key, bytes));
    }

    private static async Task CheckDecisionsAsync(ECDsa serverKey, IDeviceKey deviceKey, ServerLink link, User kid)
    {
        ServerLinkRepository.Save(link with { AppliedRevision = 5 });
        var server = new FakeServer();
        var clock = DeviceRequestClock.CreateDefault();
        clock.RecordServerDate(DateTimeOffset.UtcNow);
        using var client = new ServerDeviceClient(link, deviceKey, clock, server);
        var notifier = new RecordingNotifier();
        var sync = new ServerTelegramSync(Logger, notifier);
        var reporter = new ServerSyncReporter(Logger);
        var today = ControlTime.Current.Today;
        RequestDecisionDocument Decline(long requestId, int? preset) => new(RequestDecisionCheck.NewDecisionId(), link.DeviceId, requestId,
            RequestDecisionKinds.Declined, null, null, null, null, null, preset, null, 0, DateTimeOffset.UtcNow.AddDays(7));
        RequestDecisionDocument Minutes(long requestId, long minRevision) => new(RequestDecisionCheck.NewDecisionId(), link.DeviceId, requestId,
            RequestDecisionKinds.ApprovedMinutes, 30, today, null, null, null, null, null, minRevision, DateTimeOffset.UtcNow.AddDays(7));
        string Status(GraceRequest r) => GraceRequestRepository.GetById(r.Id)!.Status;
        try
        {
            // A decision with a bad signature: refused, the request stays pending.
            var request = GraceRequestRepository.Create(kid.Id, today, 30, "x");
            using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            await sync.ApplyDecisionsAsync(client, link, [Sign(otherKey, Minutes(request.Id, 5))], reporter, CancellationToken.None);
            Debug.Assert(Status(request) == "PENDING" && notifier.Shown.Count == 0 && reporter.LastKind == "decision_BadSignature",
                "9.2: a decision with a bad signature should be refused: " + reporter.LastKind);

            // A decision before its revision waits: no change, no ack.
            await sync.ApplyDecisionsAsync(client, link, [Sign(serverKey, Minutes(request.Id, 6))], reporter, CancellationToken.None);
            Debug.Assert(Status(request) == "PENDING" && notifier.Shown.Count == 0 && server.Requests.Count == 0,
                "9.2: a decision before its revision should wait");

            // After its revision: approved, the bonus message, the ack.
            var approval = Sign(serverKey, Minutes(request.Id, 5));
            await sync.ApplyDecisionsAsync(client, link, [approval], reporter, CancellationToken.None);
            Debug.Assert(Status(request) == "APPROVED" && notifier.Shown.Count == 1 && notifier.Shown[0].Sid == KidSid,
                "9.2: the approval should resolve the request and show the bonus message");
            Debug.Assert(server.Requests.Count(r => r.Path.EndsWith("/ack", StringComparison.Ordinal)) == 1, "9.2: the PC should confirm the decision");

            // The same decision a second time: no second message, only the ack.
            await sync.ApplyDecisionsAsync(client, link, [approval], reporter, CancellationToken.None);
            Debug.Assert(notifier.Shown.Count == 1 && server.Requests.Count(r => r.Path.EndsWith("/ack", StringComparison.Ordinal)) == 2,
                "9.2: a second delivery should not show the message again");

            // A decline with the preset 1 while the Language Preset is "en": the English text of the reason.
            SettingsRepository.Set(SettingsRepository.KeyLanguagePreset, "en");
            var declined = GraceRequestRepository.Create(kid.Id, today, 15, "y");
            await sync.ApplyDecisionsAsync(client, link, [Sign(serverKey, Decline(declined.Id, 1))], reporter, CancellationToken.None);
            Debug.Assert(Status(declined) == "DECLINED" && GraceRequestRepository.GetById(declined.Id)!.DeclineReason == "Finish your homework first.",
                "9.2: the preset reason should be the English text: " + GraceRequestRepository.GetById(declined.Id)!.DeclineReason);
            Debug.Assert(notifier.Shown.Count == 2 && notifier.Shown[1].Body.Contains("Finish your homework first.", StringComparison.Ordinal),
                "9.2: the child should see the English reason");

            // A request of an earlier day: only resolved, no message.
            var old = GraceRequestRepository.Create(kid.Id, today.AddDays(-1), 15, "z");
            await sync.ApplyDecisionsAsync(client, link, [Sign(serverKey, Decline(old.Id, null))], reporter, CancellationToken.None);
            Debug.Assert(Status(old) == "DECLINED" && notifier.Shown.Count == 2, "9.2: a request of an earlier day should get no message");
        }
        finally
        {
            ServerLinkRepository.Delete();
        }
    }

    // ── 11.1, 11.2: "Move bot to server" ──

    private static async Task CheckBotMoveAsync(IDeviceKey deviceKey, ServerLink link)
    {
        var tokenBefore = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken) ?? "";
        var chatBefore = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId) ?? "";
        const string LocalToken = "1234567890:TESTtokenTESTtokenTESTtokenTESTtoken12";
        var server = new FakeServer();
        var pairing = new ServerPairing { CreateHandler = _ => server, OpenKey = () => new DeviceKeyHandle(deviceKey, null) };
        try
        {
            SettingsRepository.Set(SettingsRepository.KeyTelegramBotToken, LocalToken);
            SettingsRepository.Set(SettingsRepository.KeyTelegramChatId, "4242");
            Debug.Assert((await pairing.OfferBotAsync(CancellationToken.None)).Outcome == BotOfferOutcome.NotPaired,
                "11.2: in Local Mode there is no move");

            ServerLinkRepository.Save(link);
            // The server has a bot: the local token stays, unused.
            server.OfferResult = new TelegramBotOfferResult(false, TelegramBotOfferResult.ReasonServerHasBot);
            var refused = await pairing.OfferBotAsync(CancellationToken.None);
            Debug.Assert(refused.Outcome == BotOfferOutcome.ServerHasBot && SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken) == LocalToken,
                "11.2: a refused offer should keep the local token");
            Debug.Assert(ServerLinkStatus.BotOffer(refused.Outcome, null) ==
                         "The server already uses its own Telegram bot. This PC does not use its local bot while it is connected to the server.",
                "11.2: the English text of D11");

            // An older server: no route.
            server.OfferStatus = 404;
            Debug.Assert((await pairing.OfferBotAsync(CancellationToken.None)).Outcome == BotOfferOutcome.NoTelegramOnServer,
                "11.2: a server without the route should be named");

            // Accepted: the signed offer carries the token, and the PC deletes its token and keeps the chat id.
            server.OfferStatus = 200;
            server.OfferResult = new TelegramBotOfferResult(true);
            Debug.Assert((await pairing.OfferBotAsync(CancellationToken.None)).Outcome == BotOfferOutcome.Moved,
                "11.2: an accepted offer should move the bot");
            var sent = PolicyJson.Deserialize<TelegramBotOffer>(server.Requests.Last(r => r.Path == TelegramRoutes.TelegramOffer).Body);
            Debug.Assert(sent.BotToken == LocalToken, "11.2: the signed offer should carry the local token");
            Debug.Assert(string.IsNullOrEmpty(SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken))
                         && SettingsRepository.Get(SettingsRepository.KeyTelegramChatId) == "4242",
                "11.2: after the move the PC should have no token and keep the chat id");
            Debug.Assert((await pairing.OfferBotAsync(CancellationToken.None)).Outcome == BotOfferOutcome.NoLocalToken,
                "11.1: without a local token there is nothing to move");
            Debug.Assert(ServerLinkStatus.UnpairTelegramWarning.Contains("409", StringComparison.Ordinal), "11.2: the unpair warning of D11");
        }
        finally
        {
            ServerLinkRepository.Delete();
            SettingsRepository.Set(SettingsRepository.KeyTelegramBotToken, tokenBefore);
            SettingsRepository.Set(SettingsRepository.KeyTelegramChatId, chatBefore);
        }
    }

    // ── 10.1 ──

    private static async Task CheckCommandsAsync()
    {
        var tracker = new SessionTracker(Logger);
        var locker = new SessionLocker(Logger);
        var breaks = new BreakEnforcer(Logger);
        var enforcer = new CategoryEnforcer(tracker, new ForegroundHistory(), new TelegramBotService(Logger), Logger);
        var runner = new ServerCommandRunner(new ParentActions(tracker, locker, enforcer, breaks, Logger), Logger);
        var expires = DateTimeOffset.UtcNow.AddMinutes(2);

        // A session that does not exist: nothing is locked, the result is "not signed in".
        var security = await runner.RunAsync(new ServerCommand("c1", ServerCommandKind.SecurityLock, "S-1-5-21-1", null, null, expires, SessionId: 99_999),
            CancellationToken.None);
        Debug.Assert(security.Result == ServerCommandResult.NotSignedIn, "10.1: security_lock of a session that is gone should be not_signed_in: " + security.Result);

        // end_break with a Break start that does not run: "no break".
        var endBreak = await runner.RunAsync(new ServerCommand("c2", ServerCommandKind.EndBreak, KidSid, null, null, expires,
            BreakStartedUtc: DateTimeOffset.UtcNow.AddMinutes(-30)), CancellationToken.None);
        Debug.Assert(endBreak.Result == ServerCommandResult.NoBreak, "10.1: end_break of another Break should be no_break: " + endBreak.Result);
    }
}
