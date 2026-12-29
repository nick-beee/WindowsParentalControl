using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Core.Security;
using ParentalControl.Core.Services;
using ParentalControl.Service.Web.Pages;
using ParentalControl.Core;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Web;
using ParentalControl.Domain.Requests;
using ParentalControl.Domain.Sessions;
using ParentalControl.Domain.Captures;
using ParentalControl.Domain.Schedule;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.AdminAccess;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Time;
using ParentalControl.Domain.PolicySync;
using Microsoft.AspNetCore.Routing;

namespace ParentalControl.Service.Web;

public sealed class WebServerHost : BackgroundService
{
    private readonly SessionTracker _sessionTracker;
    private readonly TelegramBotService _telegramBotService;
    private readonly ParentalControl.Service.ServerSync.ServerTelegramSync? _serverTelegram;
    private readonly Serilog.ILogger _logger;
    private readonly ForegroundHistory _foregroundHistory;
    private readonly CategoryEnforcer _categoryEnforcer;
    private readonly BreakEnforcer _breakEnforcer;
    private CategoryBreakEnforcer _categoryBreaks => _categoryEnforcer.CategoryBreaks;
    private readonly SessionLocker _sessionLocker;
    private readonly AdminAccessService _adminAccess;
    private readonly ParentActions _parentActions;
    // The Session Probe host writes the live activity (session-probe-and-agent-channel D5); no agent route does.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string ProcessName, string WindowTitle, DateTime LastSeen, string AppName)> _liveActivities = LiveActivities.Shared;
    // The capture commands of the parent; the status answer of the Agent Channel reads them (AgentRequests).
    private readonly AgentRequests _agentRequests;
    private System.Collections.Concurrent.ConcurrentDictionary<string, CaptureCommandState> _captureStates => _agentRequests.CaptureStates;
    private readonly ServiceStartup? _startup;

    /// <summary>The port of the web server. Tests use another port.</summary>
    public int Port { get; init; } = 5050;

    /// <summary>The wait after a failed start of the web server (S3). Tests use a short wait.</summary>
    public Func<int, TimeSpan> RetryDelay { get; init; } = WebServerRetry.Delay;

    /// <summary>The number of starts that failed, for example because another program uses the port.</summary>
    public int FailedStarts => _failedStarts;
    private int _failedStarts;

    /// <summary>Finds the processes that listen on a port (SF3). Tests replace it.</summary>
    public Func<int, IReadOnlyList<int>> FindPortOwners { get; init; } = TcpConnectionOwner.FindListenerPids;

    /// <summary>The process id of the service. A listener of this process is no squat. Tests use another value.</summary>
    public int ServicePid { get; init; } = Environment.ProcessId;

    /// <summary>
    /// Writes the program that holds the port to the admin-only registry key, or clears it with null (SF3). The Admin
    /// app shows it as a banner. Tests replace it, so a test does not change the state of an installed service.
    /// </summary>
    public Action<string?> RecordPortBlocked { get; init; } = owner => DataFolderStatusStore.TryWriteWebPortBlocked(owner, DateTimeOffset.UtcNow);

    /// <summary>Sends the Telegram alert about the program that holds the port (SF3). Tests replace it.</summary>
    public Func<string, Task>? SendPortAlert { get; init; }

    /// <summary>The program that held the port at the last failed bind, or null. For the tests.</summary>
    public string? LastPortOwner { get; private set; }

    private readonly PortSquatAlert _squatAlert = new();
    // A refused Grace Request (no valid Request Token) logs at most once in 10 minutes.
    private readonly WarningLimit _requestRefusals = new();
    // The refused admin routes in Server Mode log at most once in 10 minutes.
    private readonly WarningLimit _managedRefusals = new();

    /// <param name="startup">The start gate of the service, or null in a test (the database is ready then).</param>
    /// <param name="sessionLocker">The shared locker of the service (dependency injection), or null in a test.</param>
    public WebServerHost(SessionTracker sessionTracker, TelegramBotService telegramBotService, Serilog.ILogger logger,
        ForegroundHistory foregroundHistory, CategoryEnforcer categoryEnforcer, BreakEnforcer breakEnforcer,
        ServiceStartup? startup = null, SessionLocker? sessionLocker = null, AgentRequests? agentRequests = null,
        ParentActions? parentActions = null, ParentalControl.Service.ServerSync.ServerTelegramSync? serverTelegram = null)
    {
        _serverTelegram = serverTelegram;
        _sessionLocker = sessionLocker ?? new SessionLocker(logger);
        _parentActions = parentActions ?? new ParentActions(sessionTracker, _sessionLocker, categoryEnforcer, breakEnforcer, logger);
        // Without the AgentRequests of the service (a test) the store has no running agent, so it refuses each Request
        // Token (request-identity-from-launch, design D4: fail closed).
        _agentRequests = agentRequests ?? new AgentRequests(sessionTracker, categoryEnforcer, breakEnforcer, _sessionLocker, telegramBotService, logger,
            new ParentalControl.Domain.Requests.RequestTokenStore(new ParentalControl.Domain.Sessions.AgentLaunchRegistry()));
        _startup = startup;
        _sessionTracker = sessionTracker;
        _telegramBotService = telegramBotService;
        _logger = logger;
        _foregroundHistory = foregroundHistory;
        _categoryEnforcer = categoryEnforcer;
        _breakEnforcer = breakEnforcer;
        _adminAccess = new AdminAccessService(telegramBotService, logger);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Third review, SF3: bind the port at once, before the data folder step, so a program of the child cannot take
        // it while the step runs. Until the start gate opens, each route answers 503 (StartGateAsync): the routes read
        // the database, which is not safe before the gate.
        await RunServerAsync(stoppingToken);
    }

    /// <summary>
    /// Runs the web server until <paramref name="stoppingToken"/> ends. If the start fails, for example because a
    /// program of the child took the port first, it logs the error and tries again after <see cref="RetryDelay"/>
    /// (require-admin-sign-in, S3). It never ends the service: the limits do not depend on the web server.
    /// </summary>
    public async Task RunServerAsync(CancellationToken stoppingToken)
    {
        // Setup Telegram Bot command hooks
        TelegramBotService.OnCaptureRequested = async (userArg) =>
        {
            string targetUsername;
            if (!string.IsNullOrWhiteSpace(userArg))
            {
                targetUsername = userArg;
            }
            else
            {
                var activeSessions = _sessionTracker.ActiveSessions.Values.Where(s => !s.IsLocked).ToList();
                var firstRestricted = activeSessions.Select(s => UserRepository.GetBySid(s.UserSid)).FirstOrDefault(u => u != null && u.IsRestricted);
                if (firstRestricted == null) return null;
                targetUsername = firstRestricted.Username;
            }
            return await TriggerCaptureAndWaitAsync(targetUsername, "TELEGRAM", 15);
        };

        TelegramBotService.OnStatusRequested = () =>
        {
            var restrictedUsers = UserRepository.GetAll().Where(u => u.IsRestricted).ToList();
            if (restrictedUsers.Count == 0) return Task.FromResult("ℹ️ Es gibt noch kein eingeschränktes Kinderkonto.");

            var sb = new StringBuilder();
            sb.AppendLine("📊 *Bildschirmzeit heute:*\n");
            var moment = ControlTime.Current.Read(); // control-clock: the day of the Control Time Zone
            var today = moment.Today;
            var dayOfWeek = moment.DayOfWeek;

            foreach (var u in restrictedUsers)
            {
                var limit = ScheduleRepository.GetEffectiveLimit(u.Id, dayOfWeek, today);
                var usage = UsageRepository.GetUsage(u.Id, today);
                var totalAllowed = (limit?.DailyMinutes ?? 120) + (usage?.BonusMinutes ?? 0);
                var used = UsageLedger.Shared.AllowanceUsed(u.Id, today, usage);
                var remaining = Math.Max(0, totalAllowed - used);

                var session = _sessionTracker.ActiveSessions.Values.FirstOrDefault(s => s.UserSid == u.Sid);
                var isOnline = session != null;
                var isLocked = session?.IsLocked ?? false;

                string stateText;
                if (!isOnline) stateText = "⚫ Offline";
                else if (isLocked) stateText = "🔒 Gesperrt (Zeit läuft nicht)";
                else stateText = "🟢 Am Desktop aktiv";

                sb.AppendLine($"👤 *{ParentTelegramTexts.Escape(u.Username)}* ({stateText})");
                sb.AppendLine($"   ⏳ Übrig: *{remaining} Min.* von {totalAllowed} Min. (genutzt: {used} Min.)");
                if (limit != null)
                {
                    sb.AppendLine($"   🌙 Computerzeit: `{limit.ScheduleStart:HH:mm} – {limit.ScheduleEnd:HH:mm}` Uhr");
                }

                if (_liveActivities.TryGetValue(u.Username, out var act) && (DateTime.Now - act.LastSeen).TotalMinutes < 2)
                {
                    sb.AppendLine("   " + ParentTelegramTexts.ActiveProgram(act.AppName, act.ProcessName));
                }
                sb.AppendLine();
            }
            return Task.FromResult(sb.ToString());
        };

        TelegramBotService.OnPromptDispatchRequested = (targetUsername, message, urgency, targetDisplay, customOptions) =>
        {
            var user = UserRepository.GetByUsername(targetUsername)
                ?? UserRepository.GetAll().FirstOrDefault(u => u.Username.Equals(targetUsername, StringComparison.OrdinalIgnoreCase));
            if (user == null)
            {
                return Task.FromResult((false, $"Benutzer '{targetUsername}' nicht gefunden."));
            }

            var promptId = SessionPromptRepository.Create(user.Sid, user.Username, message, urgency, targetDisplay, customOptions);
            EventRepository.LogEvent(user.Sid, EventType.PROMPT_SENT, $"Prompt sent to {user.Username}: \"{message}\" (urgency: {urgency})");

            var activeSession = _sessionTracker.ActiveSessions.Values.FirstOrDefault(s => s.UserSid == user.Sid && !s.IsLocked);
            if (activeSession != null)
            {
                _sessionTracker.EnsureAgentRunning(activeSession.SessionId);
            }

            return Task.FromResult((true, string.Empty));
        };

        TelegramBotService.OnLockSessionRequested = (sessionId) =>
        {
            if (sessionId > 0)
            {
                SessionManager.LockSession(sessionId);
            }
            var consoleId = SessionManager.GetActiveConsoleSessionId();
            if (consoleId >= 0 && consoleId != sessionId)
            {
                SessionManager.LockSession(consoleId);
            }
            return Task.FromResult(true);
        };

        // telegram-menu (design D7): "PC sperren" of the Parent Menu is the lock of the parent with the countdown, for each
        // session of the user, as the lock route and the Server Command lock. It never closes a program.
        TelegramBotService.OnParentLockRequested = (userId) =>
        {
            if (UserRepository.GetById(userId) is not { IsRestricted: true } user)
                return Task.FromResult(0);
            var sessions = _parentActions.SessionsOf(user.Sid);
            foreach (var sessionId in sessions)
                _parentActions.LockWithCountdown(sessionId, null, Domain.ParentMenu.MenuScreens.LockSeconds, "Telegram");
            return Task.FromResult(sessions.Count);
        };

        TelegramBotService.OnGrantBonusMinutesRequested = (targetUsername, minutes) =>
        {
            var user = UserRepository.GetByUsername(targetUsername)
                ?? UserRepository.GetAll().FirstOrDefault(u => u.Username.Equals(targetUsername, StringComparison.OrdinalIgnoreCase));
            if (user != null)
            {
                // bonus-moves-today-end, design D1, D5: the grant moves today's end when its time does not fit. No bonus
                // message here (telegram-menu); the tick shows the message of a later end.
                var movedEnd = TodayCommands.GrantToday(user.Id, ControlTime.Current.Today, minutes);
                EventRepository.LogEvent(user.Sid, EventType.LOGIN, movedEnd is { } end
                    ? $"Admin granted +{minutes}m via Telegram, today until {TodayEnd.Text(end)}"
                    : $"Admin granted +{minutes}m via Telegram");
                return Task.FromResult<(bool, TimeOnly?)>((true, movedEnd));
            }
            return Task.FromResult<(bool, TimeOnly?)>((false, null));
        };

        TelegramBotService.OnGetActiveSessionsRequested = () =>
        {
            var list = _sessionTracker.ActiveSessions.Values
                .Where(s => !s.IsLocked)
                .Select(s => (s.SessionId, s.Username, s.UserSid))
                .ToList();
            return Task.FromResult(list);
        };

        await RunWithRetryAsync(async ct =>
        {
            var builder = WebApplication.CreateBuilder();
            // SF3: one listen socket on [::] (dual mode) with SO_EXCLUSIVEADDRUSE. No fallback to 0.0.0.0, so a program
            // that holds [::1]:5050 cannot keep the IPv6 loopback, and no program can bind 127.0.0.1:5050 after us.
            builder.WebHost.UseSockets(o => o.CreateBoundListenSocket = CreateExclusiveListenSocket);
            builder.WebHost.ConfigureKestrel(options => options.Listen(System.Net.IPAddress.IPv6Any, Port));
            builder.Services.AddRouting();
            await using var app = builder.Build();
            ConfigureApp(app);
            try
            {
                await app.StartAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                await OnBindFailedAsync(ex);
                throw;
            }
            _startup?.MarkWebBindTried();
            await OnBoundAsync();
            _logger.Information("Starting embedded WebServer on http://[::]:{Port}", Port);
            await app.WaitForShutdownAsync(ct);
        }, stoppingToken);
    }

    /// <summary>
    /// A listen socket with SO_EXCLUSIVEADDRUSE on Windows (SF3): the bind fails while another socket uses the port,
    /// and no other socket can bind the port (also not a specific address such as 127.0.0.1) while it is open.
    /// </summary>
    private static System.Net.Sockets.Socket CreateExclusiveListenSocket(System.Net.EndPoint endPoint)
    {
        if (endPoint is not System.Net.IPEndPoint ip)
            return Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets.SocketTransportOptions.CreateDefaultBoundListenSocket(endPoint);
        var socket = new System.Net.Sockets.Socket(ip.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
        try
        {
            if (ip.Address.Equals(System.Net.IPAddress.IPv6Any))
                socket.DualMode = true;
            if (OperatingSystem.IsWindows())
                socket.ExclusiveAddressUse = true;
            socket.Bind(ip);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// A failed bind (SF3): find the program that holds the port, log it, show it in the Admin app (registry) and, after
    /// the start gate opened, send one Telegram alert. The service never closes that program (the hard rule).
    /// </summary>
    private async Task OnBindFailedAsync(Exception error)
    {
        _startup?.MarkWebBindTried();
        IReadOnlyList<int> owners;
        try { owners = FindPortOwners(Port); }
        catch { owners = Array.Empty<int>(); }
        var foreign = WebServerRetry.IsForeignOwner(owners, ServicePid);
        if (!foreign)
        {
            _logger.Warning("The web server could not bind port {Port} ({Error}), and no other program listens on it", Port, error.Message);
            return;
        }
        await ReportSquatAsync(owners);
    }

    /// <summary>After a successful bind: a program that still listens on the port is a squat too, else the squat ended.</summary>
    private async Task OnBoundAsync()
    {
        IReadOnlyList<int> owners;
        try { owners = FindPortOwners(Port); }
        catch { owners = Array.Empty<int>(); }
        if (WebServerRetry.IsForeignOwner(owners, ServicePid))
        {
            await ReportSquatAsync(owners);
            return;
        }
        if (_squatAlert.OnBound())
        {
            _logger.Information("The web server listens on port {Port} again. No other program holds the port.", Port);
            LastPortOwner = null;
        }
        RecordPortBlockedSafe(null);
    }

    private async Task ReportSquatAsync(IReadOnlyList<int> owners)
    {
        var owner = string.Join("; ", owners.Where(pid => pid != ServicePid).Select(DescribeProcess));
        LastPortOwner = owner;
        // The owner text comes from an exe: it is untrusted data, only logged and shown.
        _logger.Warning("Another program holds port {Port} of the web server: {Owner}. Parental Control does not close it. " +
                        "The limits stay on, and the Session Agent uses its Agent Channel, but the request page and the web admin do not work.", Port, owner);
        RecordPortBlockedSafe(owner);
        if (!_squatAlert.OnBindFailed(foreignOwner: true, gateOpen: _startup?.IsReady ?? true))
            return;
        try
        {
            await (SendPortAlert is { } send ? send(owner) : _telegramBotService.SendWebPortBlockedAlertAsync(owner, DateTime.Now));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not send the Telegram alert about the program on port {Port}", Port);
        }
    }

    private void RecordPortBlockedSafe(string? owner)
    {
        try { RecordPortBlocked(owner); }
        catch (Exception ex) { _logger.Warning(ex, "Could not record the state of port {Port} in the registry", Port); }
    }

    /// <summary>"name (process 123, user PC\Kid)". Each part that Windows does not give is left out.</summary>
    private static string DescribeProcess(int pid)
    {
        string name;
        try { using var process = System.Diagnostics.Process.GetProcessById(pid); name = process.ProcessName; }
        catch { name = "unknown program"; }
        string? user = null;
        try
        {
            var sid = TcpConnectionOwner.ReadProcess(pid).UserSid;
            if (sid is not null)
            {
                try { user = new System.Security.Principal.SecurityIdentifier(sid).Translate(typeof(System.Security.Principal.NTAccount)).Value; }
                catch { user = sid; }
            }
        }
        catch { }
        return user is null ? $"{name} (process {pid})" : $"{name} (process {pid}, user {user})";
    }

    /// <summary>
    /// Runs <paramref name="runOnce"/> until <paramref name="stoppingToken"/> ends. After an error, and also when
    /// <paramref name="runOnce"/> ends without an error while the service still runs (third review, N-f), it waits
    /// <see cref="RetryDelay"/> and runs it again. Public for the tests.
    /// </summary>
    public async Task RunWithRetryAsync(Func<CancellationToken, Task> runOnce, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Exception? error = null;
            try
            {
                await runOnce(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                error = ex;
            }
            if (stoppingToken.IsCancellationRequested)
                return;
            {
                var failed = Interlocked.Increment(ref _failedStarts);
                var delay = RetryDelay(failed);
                if (error is null)
                    _logger.Error("The web server on port {Port} stopped while the service runs (try {Try}). It starts again in {Delay}.",
                        Port, failed, delay);
                else
                    _logger.Error(error, "The web server could not start on port {Port} (try {Try}). It tries again in {Delay}. The limits are still enforced.",
                        Port, failed, delay);
                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// The user and the session of a request of the Request Window (request-identity-from-launch, design D5): the launch
    /// record of a valid Request Token in the cookie <see cref="RequestTokenStore.CookieName"/>, only for a Restricted
    /// User. Null without a valid token. No part of the request names the user.
    /// Null also if the tracked session of the launch record has another user (design D9): the session ID went to a
    /// new sign-in before the end of the session removed the record.
    /// </summary>
    private (User User, int SessionId)? RequestCaller(HttpContext ctx)
    {
        var record = _agentRequests.RequestTokens.Verify(ctx.Request.Cookies[RequestTokenStore.CookieName]);
        if (record is null) return null;
        if (_sessionTracker.ActiveSessions.TryGetValue(record.SessionId, out var session)
            && !string.Equals(session.UserSid, record.UserSid, StringComparison.OrdinalIgnoreCase))
            return null;
        var user = UserRepository.GetBySid(record.UserSid);
        return user is { IsRestricted: true } ? (user, record.SessionId) : null;
    }

    /// <summary>401 with the text <c>page_no_access</c> of the Language Preset, and no data of a user.</summary>
    private static IResult RequestNoAccessPage(HttpContext ctx)
    {
        AdminSpa.SetSecurityHeaders(ctx.Response);
        ctx.Response.Headers.CacheControl = "no-store";
        var texts = RequestPageTexts.For(SettingsRepository.GetLanguagePreset());
        return Results.Text(texts["page_no_access"], "text/plain; charset=utf-8", statusCode: StatusCodes.Status401Unauthorized);
    }

    /// <summary>
    /// Adds the admin gate and maps all routes. A test can call it on its own <see cref="WebApplication"/>.
    /// </summary>
    public void ConfigureApp(WebApplication app)
    {
        // SF3: until the start gate opens, each route answers 503 and reads nothing from the database.
        app.Use(StartGateAsync);
        // The gate runs after routing, so it sees the selected endpoint, and before the endpoints.
        app.UseRouting();
        app.Use(AdminGateAsync);

        // The root goes to the web admin: the child page needs the Request Token of the Request Window, so a browser
        // gets only the text page_no_access there (request-identity-from-launch, design D10).
        app.MapGet("/", () => Results.Redirect("/admin"));

        // The child request page. The user and the session come only from the Request Token of the Request Window
        // (request-identity-from-launch, design D5), never from the query: no fallback user and no list of users.
        app.MapGet("/request", async (HttpContext ctx) =>
        {
            var caller = RequestCaller(ctx);
            if (caller is null)
                return RequestNoAccessPage(ctx);
            var (targetUser, callerSessionId) = caller.Value;

            var moment = ControlTime.Current.Read(); // control-clock: the day of the Control Time Zone
            var today = moment.Today;
            var dayOfWeek = moment.DayOfWeek;

            var limit = ScheduleRepository.GetEffectiveLimit(targetUser.Id, dayOfWeek, today);
            var usage = UsageRepository.GetUsage(targetUser.Id, today);
            var totalAllowed = (limit?.DailyMinutes ?? 120) + (usage?.BonusMinutes ?? 0);
            var used = UsageLedger.Shared.AllowanceUsed(targetUser.Id, today, usage);
            var dailyRemaining = Math.Max(0, totalAllowed - used);

            // The session of the launch record of the Request Token, not the first session of the user. RequestCaller
            // already refused a tracked session of another user.
            _sessionTracker.ActiveSessions.TryGetValue(callerSessionId, out var activeTargetSession);
            bool isSessionActive = activeTargetSession != null;
            bool isSessionLocked = activeTargetSession?.IsLocked ?? false;

            var elapsedSec = activeTargetSession != null && !isSessionLocked ? ElapsedTime.Seconds(activeTargetSession.LastTickMono, Environment.TickCount64) : 0;
            var dailySec = Math.Max(0, (dailyRemaining * 60) - Math.Min(59, Math.Max(0, elapsedSec)));

            var nowTime = moment.TimeOfDay.ToTimeSpan();
            var curfewSec = int.MaxValue;
            if (limit != null)
            {
                var startSpan = limit.ScheduleStart.ToTimeSpan();
                var endSpan = limit.ScheduleEnd.ToTimeSpan();
                if (nowTime < startSpan || nowTime >= endSpan)
                {
                    curfewSec = 0;
                }
                else
                {
                    curfewSec = Math.Max(0, (int)(endSpan - nowTime).TotalSeconds);
                }
            }

            var remainingSeconds = Math.Min(dailySec, curfewSec);
            var curfew = limit != null ? $"{limit.ScheduleStart:HH:mm} – {limit.ScheduleEnd:HH:mm}" : "08:00 – 22:00";

            // Server Mode (server-telegram, design D7): the page needs a server contact in the last 2 minutes, not Telegram.
            var isOffline = ServerMode.IsServerMode
                ? !ParentalControl.Core.ServerSync.ServerContact.CanSendRequests
                : !await TelegramBotService.CheckConnectivityAsync();
            var maxRequests = SettingsRepository.GetMaxDailyRequests();
            var countToday = GraceRequestRepository.GetTodayRequestCount(targetUser.Id, today);
            var hasPending = GraceRequestRepository.HasPendingRequest(targetUser.Id, today);
            var latestReq = GraceRequestRepository.GetTodayRequest(targetUser.Id, today);
            var lastOverallReq = GraceRequestRepository.GetLatestRequest(targetUser.Id);
            string? latestDeclineReason = null;
            DateTime? latestResolvedAt = null;
            if (lastOverallReq != null && string.Equals(lastOverallReq.Status, "DECLINED", StringComparison.OrdinalIgnoreCase))
            {
                latestDeclineReason = lastOverallReq.DeclineReason;
                latestResolvedAt = lastOverallReq.ResolvedAt;
            }

            var baseLimit = LimitRepository.GetByUserId(targetUser.Id);
            var customSchedules = ScheduleRepository.GetWeeklySchedule(targetUser.Id);
            var upcomingExceptions = ScheduleExceptionRepository.GetUpcomingForUser(targetUser.Id, today);

            var weeklySchedule = new[]
            {
                DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
                DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
            }.Select(day =>
            {
                var custom = customSchedules.FirstOrDefault(s => s.DayOfWeek == day);
                int mins = custom != null ? custom.DailyMinutes : (baseLimit?.DailyMinutes ?? 120);
                var start = custom != null ? custom.ScheduleStart : (baseLimit?.ScheduleStart ?? new TimeOnly(8, 0));
                var end = custom != null ? custom.ScheduleEnd : (baseLimit?.ScheduleEnd ?? new TimeOnly(22, 0));

                bool hasExc = false;
                if (day == dayOfWeek)
                {
                    var todayExc = upcomingExceptions.FirstOrDefault(e => e.ExceptionDate == today);
                    if (todayExc != null)
                    {
                        hasExc = true;
                        mins = todayExc.DailyMinutes;
                        start = todayExc.ScheduleStart;
                        end = todayExc.ScheduleEnd;
                    }
                }

                return new RequestPageDay(day, mins, $"{start:HH:mm} – {end:HH:mm}", custom != null, day == dayOfWeek, hasExc);
            }).ToList();

            // The page (web/admin/request.html, ADR 0009) shows its texts in the Language Preset. The preset comes
            // only from app_settings; the service gives the page all of its texts.
            var model = RequestPageModel.Build(new RequestPageInput(
                Preset: SettingsRepository.GetLanguagePreset(),
                Username: targetUser.Username,
                RemainingSeconds: remainingSeconds,
                Curfew: curfew,
                IsOffline: isOffline,
                RequestsToday: countToday,
                MaxRequests: maxRequests,
                HasPending: hasPending,
                LatestStatus: latestReq?.Status ?? lastOverallReq?.Status,
                DeclineReason: latestDeclineReason,
                DeclineResolvedAt: latestResolvedAt,
                SessionActive: isSessionActive,
                SessionLocked: isSessionLocked,
                Week: weeklySchedule,
                DefaultMinutes: baseLimit?.DailyMinutes ?? 120,
                DefaultStart: baseLimit?.ScheduleStart ?? new TimeOnly(8, 0),
                DefaultEnd: baseLimit?.ScheduleEnd ?? new TimeOnly(22, 0),
                // The day of the Control Time Zone: the dates of a Schedule Change Request are control days (control-clock).
                Today: today));
            return RequestSpa.Page(ctx, model);
        });

        // User Grace Request Submission API
        app.MapPost("/api/request", async (HttpContext ctx) =>
        {
            // The child sees these messages on the request page, so they follow the Language Preset.
            var texts = RequestPageTexts.For(SettingsRepository.GetLanguagePreset());
            // request-identity-from-launch, design D5: the user comes only from the Request Token, checked before the
            // body is read. A username in the body has no effect.
            var caller = RequestCaller(ctx);
            if (caller is null)
            {
                if (_requestRefusals.Take("api/request", TimeSpan.FromMilliseconds(Environment.TickCount64), out var suppressed))
                    _logger.Warning("Grace Request refused: no valid Request Token ({Suppressed} same warnings left out)", suppressed);
                return Results.Json(new { error = texts["api_no_access"] }, statusCode: StatusCodes.Status401Unauthorized);
            }
            var user = caller.Value.User;
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                var body = await reader.ReadToEndAsync();
                var doc = JsonDocument.Parse(body);
                var requestType = doc.RootElement.TryGetProperty("requestType", out var typeProp) ? typeProp.GetString() : "extension";
                var minutes = doc.RootElement.GetProperty("minutes").GetInt32();
                var reason = doc.RootElement.GetProperty("reason").GetString() ?? "";

                if (string.Equals(requestType, "schedule_change", StringComparison.OrdinalIgnoreCase))
                {
                    if (minutes <= 0 || minutes > 480 || string.IsNullOrWhiteSpace(reason))
                    {
                        return Results.BadRequest(new { error = texts["api_invalid_schedule"] });
                    }
                }
                else
                {
                    if (minutes <= 0 || minutes > 120 || string.IsNullOrWhiteSpace(reason))
                    {
                        return Results.BadRequest(new { error = texts["api_invalid_extension"] });
                    }
                }

                var today = ControlTime.Current.Today;

                // Check daily request limits and pending requests
                var maxRequests = SettingsRepository.GetMaxDailyRequests();
                if (maxRequests <= 0)
                {
                    return Results.BadRequest(new { error = texts["api_disabled"] });
                }

                if (GraceRequestRepository.HasPendingRequest(user.Id, today))
                {
                    return Results.BadRequest(new { error = texts["api_pending"] });
                }

                var countToday = GraceRequestRepository.GetTodayRequestCount(user.Id, today);
                if (countToday >= maxRequests)
                {
                    return Results.BadRequest(new { error = texts.Format("api_max_reached", ("max", maxRequests)) });
                }

                // Check internet. In Server Mode the request goes to the Policy Server (server-telegram, design D7): it needs a
                // server contact in the last 2 minutes and a server with the bot, so the child never waits for an answer
                // that cannot come. Without them the page shows the text for a missing internet connection.
                var serverMode = ServerMode.IsServerMode;
                var isOnline = serverMode
                    ? ParentalControl.Core.ServerSync.ServerContact.CanSendRequests
                    : await TelegramBotService.CheckConnectivityAsync();
                if (!isOnline)
                {
                    return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                }

                if (string.Equals(requestType, "schedule_change", StringComparison.OrdinalIgnoreCase))
                {
                    var targetDateStr = doc.RootElement.GetProperty("targetDate").GetString();
                    if (!DateOnly.TryParse(targetDateStr, out var targetDate))
                    {
                        return Results.BadRequest(new { error = texts["api_invalid_date"] });
                    }

                    var startStr = doc.RootElement.TryGetProperty("requestedStart", out var sProp) ? sProp.GetString() : null;
                    var endStr = doc.RootElement.TryGetProperty("requestedEnd", out var eProp) ? eProp.GetString() : null;
                    TimeOnly? start = !string.IsNullOrEmpty(startStr) && TimeOnly.TryParse(startStr, out var sVal) ? sVal : null;
                    TimeOnly? end = !string.IsNullOrEmpty(endStr) && TimeOnly.TryParse(endStr, out var eVal) ? eVal : null;

                    var req = GraceRequestRepository.CreateScheduleChange(user.Id, today, targetDate, minutes, start, end, reason);
                    if (serverMode)
                        _serverTelegram?.Wake();
                    else
                        _ = _telegramBotService.SendGraceRequestAlertAsync(req, user.Username);

                    return Results.Ok(new { success = true, message = texts.Format("api_schedule_sent",
                        ("date", SessionTexts.FormatDate(SessionTexts.For(texts.Preset), targetDate)), ("minutes", minutes)) });
                }
                else
                {
                    var req = GraceRequestRepository.Create(user.Id, today, minutes, reason);
                    if (serverMode)
                        _serverTelegram?.Wake();
                    else
                        _ = _telegramBotService.SendGraceRequestAlertAsync(req, user.Username);

                    return Results.Ok(new { success = true, message = texts.Format("api_extension_sent", ("minutes", minutes)) });
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to process grace request submission");
                return Results.BadRequest(new { error = texts["api_invalid"] });
            }
        });

        // The five HTTP agent routes are gone (session-probe-and-agent-channel, design D11): the Session Agent talks to
        // the service only through its Agent Channel (AgentChannelHost), and the web server answers 404 for them.

        // Web Admin Page: the single-page app of web/admin (ADR 0009). The service selects its view: the setup text
        // before the setup, the refused text for a process of a Restricted User, else the login form or the dashboard.
        app.MapGet("/admin", (HttpContext ctx) =>
        {
            // Server Mode (central-policy-server, design D12): only the server text, no login form of the PC.
            if (ServerMode.Link is { } link)
                return AdminSpa.Page(ctx, AdminSpa.ViewManaged, serverUrl: link.ServerUrl);
            if (!_adminAccess.IsSetUp)
                return AdminSpa.Page(ctx, AdminSpa.ViewSetup);
            if (_adminAccess.CheckClient(ctx.Connection) != LocalClientDecision.Allow)
                return AdminSpa.Page(ctx, AdminSpa.ViewRefused, StatusCodes.Status403Forbidden);
            if (!_adminAccess.IsSessionValid(ctx))
                return AdminSpa.Page(ctx, AdminSpa.ViewLogin);
            return AdminSpa.Page(ctx, AdminSpa.ViewApp);
        });
        app.MapGet("/admin/assets/{file}", (HttpContext ctx, string file) => AdminSpa.Asset(ctx, file));

        // Web Admin Login API. The gate has checked the Origin.
        app.MapPost("/api/admin/login", async (HttpContext ctx) =>
        {
            var code = await ReadLoginCodeAsync(ctx);
            var result = _adminAccess.TryLogin(code, ctx.Connection);
            switch (result.Outcome)
            {
                case AdminLoginOutcome.Success:
                    // A session cookie (no Expires): the browser drops it when it closes. The server ends the Admin
                    // Session after 12 hours in any case (AdminSessionStore).
                    ctx.Response.Cookies.Append(AdminAccessService.CookieName, result.Token!, new CookieOptions
                    {
                        HttpOnly = true,
                        SameSite = SameSiteMode.Strict
                    });
                    return Results.Redirect("/admin");
                case AdminLoginOutcome.NotSetUp:
                    return LoginRefusal(ctx, StatusCodes.Status401Unauthorized, "notSetUp", AdminAccessTexts.SetupText,
                        () => AdminPage.RenderSetupNeeded());
                case AdminLoginOutcome.RefusedClient:
                    return LoginRefusal(ctx, StatusCodes.Status403Forbidden, "refused", AdminAccessTexts.LocalClientRefused);
                case AdminLoginOutcome.Blocked:
                    var until = (result.Limit!.BlockedUntilUtc ?? DateTimeOffset.UtcNow).ToLocalTime().DateTime;
                    return LoginRefusal(ctx, StatusCodes.Status429TooManyRequests, "blocked", AdminAccessTexts.Blocked(result.Limit.Scope, until),
                        blockedUntil: AdminAccessTexts.FormatTime(until));
                default:
                    return LoginRefusal(ctx, StatusCodes.Status401Unauthorized, "invalid", AdminAccessTexts.InvalidCode);
            }
        });

        // Logout is a POST (a GET gets 405). The gate has checked the Origin.
        app.MapPost("/api/admin/logout", (HttpContext ctx) =>
        {
            _adminAccess.Logout(ctx);
            ctx.Response.Cookies.Delete(AdminAccessService.CookieName);
            return Results.Redirect("/admin");
        });

        // Web Admin Dashboard JSON API
        app.MapGet("/api/admin/dashboard", (HttpContext ctx) =>
        {
            var moment = ControlTime.Current.Read(); // control-clock: the day of the Control Time Zone
            var today = moment.Today;
            var dayOfWeek = moment.DayOfWeek;
            var users = UserRepository.GetAll().ToDictionary(u => u.Id, u => u);
            var restrictedUsers = users.Values.Where(u => u.IsRestricted).ToList();

            // Query parameters for ActivityWatch timeline
            var filterUser = ctx.Request.Query["user"].ToString();
            var filterDateStr = ctx.Request.Query["date"].ToString();
            var filterRange = ctx.Request.Query["range"].ToString(); // "day" or "week"

            var targetDate = today;
            if (!string.IsNullOrWhiteSpace(filterDateStr) && DateOnly.TryParse(filterDateStr, out var parsedDate))
            {
                targetDate = parsedDate;
            }

            var fromDate = string.Equals(filterRange, "week", StringComparison.OrdinalIgnoreCase)
                ? targetDate.AddDays(-6)
                : targetDate;

            int? targetUserId = null;
            if (!string.IsNullOrWhiteSpace(filterUser) && !string.Equals(filterUser, "all", StringComparison.OrdinalIgnoreCase))
            {
                var matched = restrictedUsers.FirstOrDefault(u => string.Equals(u.Username, filterUser, StringComparison.OrdinalIgnoreCase));
                if (matched != null) targetUserId = matched.Id;
            }

            var sessionList = new List<object>();
            foreach (var (sessionId, activeSession) in _sessionTracker.ActiveSessions)
            {
                var user = UserRepository.GetBySid(activeSession.UserSid);
                if (user == null) continue;
                var isRestricted = user.IsRestricted;
                var limit = isRestricted ? ScheduleRepository.GetEffectiveLimit(user.Id, dayOfWeek, today) : null;
                var usage = isRestricted ? UsageRepository.GetUsage(user.Id, today) : null;
                var totalAllowed = limit != null ? (limit.DailyMinutes + (usage?.BonusMinutes ?? 0)) : 0;
                var used = isRestricted ? UsageLedger.Shared.AllowanceUsed(user.Id, today, usage) : 0;
                var remaining = limit != null ? Math.Max(0, totalAllowed - used) : 0;

                string currentApp = "Inactive / Idle";
                bool isAppLive = false;
                if (_liveActivities.TryGetValue(activeSession.Username, out var live))
                {
                    if (DateTime.Now - live.LastSeen < TimeSpan.FromMinutes(2))
                    {
                        currentApp = string.IsNullOrWhiteSpace(live.WindowTitle)
                            ? live.ProcessName
                            : $"{live.ProcessName} — {live.WindowTitle}";
                        isAppLive = true;
                    }
                }

                sessionList.Add(new
                {
                    sessionId,
                    username = activeSession.Username,
                    userId = user.Id,
                    isRestricted,
                    isLocked = activeSession.IsLocked,
                    remainingMinutes = remaining,
                    totalAllowed,
                    curfew = limit != null ? $"{limit.ScheduleStart:HH:mm}–{limit.ScheduleEnd:HH:mm}" : "None",
                    currentApp,
                    isAppLive
                });
            }

            var recentRequests = GraceRequestRepository.GetRecentRequests(10)
                .Select(r => new
                {
                    r.Id,
                    username = users.TryGetValue(r.UserId, out var u) ? u.Username : $"User #{r.UserId}",
                    r.RequestedMinutes,
                    r.Reason,
                    r.Status,
                    createdAt = r.CreatedAt.ToString("HH:mm:ss"),
                    // bedtime-extension, design D2: the Fitting End of a pending request for minutes of today, or null.
                    fitEnd = r.Status == "PENDING" && TryFitEnd(r) is { } fit ? TodayEnd.Text(fit) : null
                });

            // Hourly distribution for 24-hour timeline bar
            var hourlyDistribution = AppUsageRepository.GetHourlyDistribution(targetUserId, fromDate, targetDate);

            // Detailed app usage for selected user & date range
            var usageRecords = AppUsageRepository.GetUsageForRange(targetUserId, fromDate, targetDate);
            var totalMinutes = usageRecords.Sum(r => r.Minutes);

            // app-identity, design D6: the App Name first, the rule target of the row (the file-name rule that decides the
            // category of the exe, else the rule that matches the app most narrowly), and the category of that rule if it
            // exists. The App Name never matches a rule.
            var categoryRules = CategoryConfigCache.Current.Rules;
            var appFolders = CategoryRepository.LocalAppFolders();
            var appUsageList = usageRecords.Select(r =>
            {
                var target = AppRuleTarget.For(r.ProcessName, NullIfEmpty(r.ExePath), appFolders, categoryRules);
                return new
                {
                    userId = r.UserId,
                    username = users.TryGetValue(r.UserId, out var u) ? u.Username : $"User #{r.UserId}",
                    processName = r.ProcessName,
                    appName = NullIfEmpty(r.AppName),
                    exePath = NullIfEmpty(r.ExePath),
                    windowTitle = r.WindowTitle,
                    minutes = r.Minutes,
                    percentage = totalMinutes > 0 ? (int)Math.Round((double)r.Minutes / totalMinutes * 100) : 0,
                    ruleTarget = new { matchType = target.MatchTypeName, pattern = target.Pattern },
                    ruleCategory = target.FindRule(categoryRules)?.Category.ToString(),
                };
            }).ToList();

            var availableUsers = restrictedUsers.Select(u => u.Username).ToList();
            var managedUsers = restrictedUsers.Select(u =>
            {
                var baseLim = LimitRepository.GetByUserId(u.Id);
                var customList = ScheduleRepository.GetWeeklySchedule(u.Id);
                return new
                {
                    id = u.Id,
                    username = u.Username,
                    baseMinutes = baseLim?.DailyMinutes ?? 120,
                    baseStart = baseLim != null ? baseLim.ScheduleStart.ToString("HH:mm") : "08:00",
                    baseEnd = baseLim != null ? baseLim.ScheduleEnd.ToString("HH:mm") : "22:00",
                    customCount = customList.Count
                };
            }).ToList();

            return Results.Ok(new
            {
                sessions = sessionList,
                requests = recentRequests,
                managedUsers,
                appUsage = appUsageList,
                hourlyTimeline = hourlyDistribution,
                totalMinutes,
                availableUsers,
                selectedUser = string.IsNullOrWhiteSpace(filterUser) ? "all" : filterUser,
                selectedDate = targetDate.ToString("yyyy-MM-dd"),
                selectedRange = string.Equals(filterRange, "week", StringComparison.OrdinalIgnoreCase) ? "week" : "day"
            });
        });

        // Web Admin Grant Time API
        app.MapPost("/api/admin/grant", async (HttpContext ctx) =>
        {
            using var reader = new StreamReader(ctx.Request.Body);
            var doc = JsonDocument.Parse(await reader.ReadToEndAsync());
            var userId = doc.RootElement.GetProperty("userId").GetInt32();
            var minutes = doc.RootElement.GetProperty("minutes").GetInt32();

            // bonus-moves-today-end, design D1, D5, D6: the grant moves today's end when its time does not fit; the child
            // gets one message, with the end if it moved; the answer names the moved end.
            var endBefore = TodayNotices.EndToday(userId);
            var movedEnd = TodayCommands.GrantToday(userId, ControlTime.Current.Today, minutes);
            var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == userId);
            if (user != null)
            {
                EventRepository.LogEvent(user.Sid, EventType.LOGIN, movedEnd is { } until
                    ? $"Web Admin granted +{minutes}m bonus, today until {TodayEnd.Text(until)}"
                    : $"Web Admin granted +{minutes}m bonus");
                var laterEnd = TodayNotices.Take(userId, endBefore);
                var active = SessionManager.GetSessionsForInfo(user.Sid).FirstOrDefault();
                if (active.Sid != null)
                    ShowBonusMessage(active.SessionId, minutes, laterEnd);
            }

            return movedEnd is { } end
                ? Results.Ok(new { success = true, todayEnd = TodayEnd.Text(end) })
                : Results.Ok(new { success = true });
        });

        // Web Admin Force Logoff API. The Server Command sign_out runs the same code (ParentActions).
        app.MapPost("/api/admin/force-logoff", async (HttpContext ctx) =>
        {
            using var reader = new StreamReader(ctx.Request.Body);
            var doc = JsonDocument.Parse(await reader.ReadToEndAsync());
            var sessionId = doc.RootElement.GetProperty("sessionId").GetInt32();
            _parentActions.ForceLogoff(sessionId);
            return Results.Ok(new { success = true });
        });

        // Web Admin Lock Session with Pre-Warning API
        app.MapPost("/api/admin/lock-session", async (HttpContext ctx) =>
        {
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                var doc = JsonDocument.Parse(await reader.ReadToEndAsync());
                var sessionId = doc.RootElement.GetProperty("sessionId").GetInt32();
                var message = doc.RootElement.TryGetProperty("message", out var mProp) ? mProp.GetString() : "";
                var seconds = doc.RootElement.TryGetProperty("seconds", out var sProp) ? sProp.GetInt32() : 15;

                if (seconds < 5) seconds = 5;
                if (seconds > 60) seconds = 60;

                // The Server Command lock runs the same code (ParentActions).
                var sessionUser = _parentActions.LockWithCountdown(sessionId, message, seconds, "Web Admin");

                return Results.Ok(new { success = true, message = $"Warnung an {sessionUser} gesendet. Der Computer wird in {seconds} Sekunden gesperrt." });
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to execute lock session request");
                return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." });
            }
        });

        // Web Admin Dispatch Interactive Prompt API
        app.MapPost("/api/admin/prompt/send", async (HttpContext ctx) =>
        {
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                var doc = JsonDocument.Parse(await reader.ReadToEndAsync());
                var username = doc.RootElement.GetProperty("username").GetString() ?? "";
                var message = doc.RootElement.GetProperty("message").GetString() ?? "";
                var urgency = doc.RootElement.TryGetProperty("urgency", out var uProp) ? uProp.GetString() ?? "NORMAL" : "NORMAL";
                var targetDisplay = doc.RootElement.TryGetProperty("targetDisplay", out var dProp) ? dProp.GetInt32() : -1;
                var customOptions = doc.RootElement.TryGetProperty("customOptions", out var cProp) ? cProp.GetString() : null;

                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(message))
                {
                    return Results.BadRequest(new { error = "Benutzer und Nachricht sind Pflichtfelder." });
                }

                var user = UserRepository.GetByUsername(username)
                    ?? UserRepository.GetAll().FirstOrDefault(u => u.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
                if (user == null)
                {
                    return Results.NotFound(new { error = $"Benutzer '{username}' nicht gefunden." });
                }

                var promptId = SessionPromptRepository.Create(user.Sid, user.Username, message, urgency, targetDisplay, customOptions);
                EventRepository.LogEvent(user.Sid, EventType.PROMPT_SENT, $"Prompt sent to {user.Username}: \"{message}\" (urgency: {urgency})");

                var activeSession = _sessionTracker.ActiveSessions.Values.FirstOrDefault(s => s.UserSid == user.Sid && !s.IsLocked);
                if (activeSession != null)
                {
                    _sessionTracker.EnsureAgentRunning(activeSession.SessionId);

                    if (!_sessionTracker.IsAgentRunning(activeSession.SessionId))
                    {
                        var popupTexts = SessionTexts.For(SettingsRepository.GetLanguagePreset());
                        var popupTitle = urgency == "URGENT" ? popupTexts["message_urgent_title"] : popupTexts["message_title"];
                        NotificationManager.SendMessage(activeSession.SessionId, popupTitle, message, urgency == "URGENT", timeoutSeconds: 30);
                    }
                }

                return Results.Ok(new { success = true, promptId });
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to send prompt to user");
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // Web Admin Prompt History API
        app.MapGet("/api/admin/prompts", (HttpContext ctx) =>
        {
            return Results.Ok(SessionPromptRepository.GetHistory(20));
        });
        // Web Admin Resolve Request API
        app.MapPost("/api/admin/resolve-request", async (HttpContext ctx) =>
        {
            using var reader = new StreamReader(ctx.Request.Body);
            var doc = JsonDocument.Parse(await reader.ReadToEndAsync());
            var requestId = doc.RootElement.GetProperty("requestId").GetInt32();
            var action = doc.RootElement.GetProperty("action").GetString();
            var minutes = doc.RootElement.TryGetProperty("minutes", out var m) ? m.GetInt32() : 0;
            // bonus-moves-today-end, design D3: each approval of a request of today moves today's end when its time does
            // not fit. The field "extendEnd" of change bedtime-extension is ignored.
            var req = GraceRequestRepository.GetById(requestId);
            if (req == null) return Results.NotFound();

            TimeOnly? movedEnd = null;
            if (action == "approve")
            {
                var endBefore = TodayNotices.EndToday(req.UserId);
                if (!GraceRequestRepository.TryResolvePending(requestId, "APPROVED"))
                    return Results.Conflict(new { error = "already_resolved" });
                movedEnd = TodayCommands.GrantToday(req.UserId, req.Date, minutes);
                var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == req.UserId);
                if (user != null)
                {
                    EventRepository.LogEvent(user.Sid, EventType.LOGIN, movedEnd is { } until
                        ? $"Web Admin approved Request #{requestId} (+{minutes}m, today until {TodayEnd.Text(until)})"
                        : $"Web Admin approved Request #{requestId} (+{minutes}m)");
                    var laterEnd = TodayNotices.Take(req.UserId, endBefore);
                    var active = SessionManager.GetSessionsForInfo(user.Sid).FirstOrDefault();
                    if (active.Sid != null)
                        ShowBonusMessage(active.SessionId, minutes, laterEnd);
                }
            }
            else
            {
                if (!GraceRequestRepository.TryResolvePending(requestId, "DECLINED"))
                    return Results.Conflict(new { error = "already_resolved" });
                var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == req.UserId);
                if (user != null)
                {
                    EventRepository.LogEvent(user.Sid, EventType.LOGIN_DENIED, $"Web Admin declined Request #{requestId}");
                }
            }

            return movedEnd is { } end
                ? Results.Ok(new { success = true, todayEnd = TodayEnd.Text(end) })
                : Results.Ok(new { success = true });
        });

        // Admin Trigger Capture API (Single-shot or Watch mode)
        app.MapPost("/api/admin/capture/request", async (HttpContext ctx) =>
        {
            using var reader = new StreamReader(ctx.Request.Body);
            var body = await reader.ReadToEndAsync();
            var doc = JsonDocument.Parse(body);
            var username = doc.RootElement.GetProperty("username").GetString();
            var mode = doc.RootElement.TryGetProperty("mode", out var m) ? m.GetString() ?? "single" : "single";
            var enableWatch = doc.RootElement.TryGetProperty("enableWatch", out var ew) && ew.GetBoolean();

            if (string.IsNullOrWhiteSpace(username)) return Results.BadRequest(new { error = "Der Parameter 'username' fehlt." });

            var user = UserRepository.GetByUsername(username);
            if (user == null) return Results.NotFound(new { error = "Diesen Benutzer gibt es nicht." });

            var session = _sessionTracker.ActiveSessions.Values.FirstOrDefault(s => s.UserSid == user.Sid);
            if (session == null || session.IsLocked)
            {
                return Results.BadRequest(new { error = $"Die Sitzung von {username} ist gesperrt oder nicht am Desktop aktiv." });
            }

            if (mode == "watch")
            {
                var state = _captureStates.GetOrAdd(user.Username, _ => new CaptureCommandState());
                state.WatchMode = enableWatch;
                state.CaptureRequested = enableWatch;
                state.WatchExpiresAt = enableWatch ? DateTime.Now.AddMinutes(10) : DateTime.MinValue;
                state.Trigger = "WATCH";
                return Results.Ok(new { success = true, watchMode = enableWatch });
            }
            else
            {
                var state = _captureStates.GetOrAdd(user.Username, _ => new CaptureCommandState());
                state.CaptureRequested = true;
                state.Trigger = "MANUAL";
                return Results.Ok(new { success = true, captureRequested = true });
            }
        });

        // Admin Heartbeat for Watch Mode (extends timeout)
        app.MapPost("/api/admin/capture/heartbeat", (HttpContext ctx) =>
        {
            var username = ctx.Request.Query["user"].ToString();
            if (!string.IsNullOrWhiteSpace(username) && _captureStates.TryGetValue(username, out var cs) && cs.WatchMode)
            {
                cs.WatchExpiresAt = DateTime.Now.AddMinutes(10);
            }
            return Results.Ok(new { success = true });
        });

        // Admin Get Latest Capture API
        app.MapGet("/api/admin/captures/latest", (HttpContext ctx) =>
        {
            var username = ctx.Request.Query["user"].ToString();
            if (string.IsNullOrWhiteSpace(username) || username == "all")
            {
                var firstRestricted = UserRepository.GetAll().FirstOrDefault(u => u.IsRestricted);
                if (firstRestricted == null) return Results.Ok(new { capture = (object?)null });
                username = firstRestricted.Username;
            }

            var user = UserRepository.GetByUsername(username);
            if (user == null) return Results.NotFound();

            var latest = ScreenCaptureRepository.GetLatestByUser(user.Id);
            if (latest == null) return Results.Ok(new { capture = (object?)null });

            return Results.Ok(new
            {
                capture = new
                {
                    id = latest.Id,
                    userId = latest.UserId,
                    username = user.Username,
                    timestamp = latest.Timestamp.ToString("yyyy-MM-dd HH:mm:ss"),
                    width = latest.Width,
                    height = latest.Height,
                    fileSizeBytes = latest.FileSizeBytes,
                    triggerType = latest.TriggerType,
                    url = $"/api/admin/captures/{latest.Id}"
                }
            });
        });

        // Admin Get Recent Captures API
        app.MapGet("/api/admin/captures/recent", (HttpContext ctx) =>
        {
            var username = ctx.Request.Query["user"].ToString();
            int.TryParse(ctx.Request.Query["limit"], out var limit);
            if (limit <= 0) limit = 10;

            if (string.IsNullOrWhiteSpace(username) || username == "all")
            {
                var firstRestricted = UserRepository.GetAll().FirstOrDefault(u => u.IsRestricted);
                if (firstRestricted == null) return Results.Ok(new { captures = Array.Empty<object>() });
                username = firstRestricted.Username;
            }

            var user = UserRepository.GetByUsername(username);
            if (user == null) return Results.NotFound();

            var recent = ScreenCaptureRepository.GetRecentByUser(user.Id, limit);
            var list = recent.Select(r => new
            {
                id = r.Id,
                userId = r.UserId,
                username = user.Username,
                timestamp = r.Timestamp.ToString("HH:mm:ss"),
                date = r.Timestamp.ToString("yyyy-MM-dd"),
                width = r.Width,
                height = r.Height,
                fileSizeBytes = r.FileSizeBytes,
                triggerType = r.TriggerType,
                url = $"/api/admin/captures/{r.Id}"
            }).ToList();

            return Results.Ok(new { captures = list });
        });

        // Admin Serve Capture JPEG Image
        app.MapGet("/api/admin/captures/{id:int}", (HttpContext ctx, int id) =>
        {
            var record = ScreenCaptureRepository.GetById(id);
            if (record == null || !File.Exists(record.FilePath))
            {
                return Results.NotFound();
            }

            return Results.File(record.FilePath, "image/jpeg");
        });

        // Admin Push Capture to Telegram
        app.MapPost("/api/admin/capture/telegram", async (HttpContext ctx) =>
        {
            int.TryParse(ctx.Request.Query["id"], out var id);
            var record = ScreenCaptureRepository.GetById(id);
            if (record == null || !File.Exists(record.FilePath))
            {
                return Results.NotFound(new { error = "Screenshot nicht gefunden." });
            }

            var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
            if (string.IsNullOrWhiteSpace(chatId))
            {
                return Results.BadRequest(new { error = "Die Telegram-Chat-ID fehlt in den Einstellungen." });
            }

            var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == record.UserId);
            var photoBytes = await File.ReadAllBytesAsync(record.FilePath);
            var caption = TelegramBotService.ScreenCaptureCaption(user?.Username, record);

            var success = await _telegramBotService.SendPhotoAsync(chatId, photoBytes, caption);
            return Results.Ok(new { success });
        });

        // Admin Schedule Management GET API
        app.MapGet("/api/admin/schedule", (HttpContext ctx) =>
        {
            var userIdStr = ctx.Request.Query["userId"].ToString();
            if (!int.TryParse(userIdStr, out var userId))
            {
                return Results.BadRequest(new { error = "Die Benutzer-ID ist nicht gültig." });
            }

            var user = UserRepository.GetById(userId);
            if (user == null)
            {
                return Results.NotFound(new { error = "Diesen Benutzer gibt es nicht." });
            }

            var baseLimit = LimitRepository.GetByUserId(userId);
            var customSchedules = ScheduleRepository.GetWeeklySchedule(userId);

            var dayNames = new (DayOfWeek Day, string Name)[]
            {
                (DayOfWeek.Monday, "Montag"),
                (DayOfWeek.Tuesday, "Dienstag"),
                (DayOfWeek.Wednesday, "Mittwoch"),
                (DayOfWeek.Thursday, "Donnerstag"),
                (DayOfWeek.Friday, "Freitag"),
                (DayOfWeek.Saturday, "Samstag"),
                (DayOfWeek.Sunday, "Sonntag")
            };

            var baseMinutes = baseLimit?.DailyMinutes ?? 120;
            var baseStart = baseLimit != null ? baseLimit.ScheduleStart.ToString("HH:mm") : "08:00";
            var baseEnd = baseLimit != null ? baseLimit.ScheduleEnd.ToString("HH:mm") : "22:00";

            var days = dayNames.Select(dn =>
            {
                var custom = customSchedules.FirstOrDefault(s => s.DayOfWeek == dn.Day);
                return new
                {
                    dayOfWeek = (int)dn.Day,
                    dayName = dn.Name,
                    isCustom = custom != null,
                    dailyMinutes = custom?.DailyMinutes ?? baseMinutes,
                    scheduleStart = custom != null ? custom.ScheduleStart.ToString("HH:mm") : baseStart,
                    scheduleEnd = custom != null ? custom.ScheduleEnd.ToString("HH:mm") : baseEnd
                };
            }).ToList();

            var today = ControlTime.Current.Today;
            var upcomingExceptions = ScheduleExceptionRepository.GetUpcomingForUser(userId, today)
                .Select(e => new
                {
                    id = e.Id,
                    date = e.ExceptionDate.ToString("yyyy-MM-dd"),
                    dailyMinutes = e.DailyMinutes,
                    scheduleStart = e.ScheduleStart.ToString("HH:mm"),
                    scheduleEnd = e.ScheduleEnd.ToString("HH:mm")
                }).ToList();

            return Results.Ok(new
            {
                userId = user.Id,
                username = user.Username,
                baseDailyMinutes = baseMinutes,
                baseScheduleStart = baseStart,
                baseScheduleEnd = baseEnd,
                days,
                upcomingExceptions
            });
        });
        // Admin Schedule Exception Add/Upsert POST API
        app.MapPost("/api/admin/schedule-exception", async (HttpContext ctx) =>
        {
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                var body = await reader.ReadToEndAsync();
                var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                var userId = root.GetProperty("userId").GetInt32();
                var dateStr = root.GetProperty("date").GetString();
                if (!DateOnly.TryParse(dateStr, out var date))
                    return Results.BadRequest(new { error = "Das Datum ist nicht gültig (Format JJJJ-MM-TT)." });

                var minutes = root.GetProperty("dailyMinutes").GetInt32();
                var startStr = root.GetProperty("scheduleStart").GetString() ?? "08:00";
                var endStr = root.GetProperty("scheduleEnd").GetString() ?? "22:00";
                if (!TimeOnly.TryParse(startStr, out var start) || !TimeOnly.TryParse(endStr, out var end) || start >= end)
                    return Results.BadRequest(new { error = "Die Uhrzeiten sind nicht gültig (Format HH:mm, der Beginn muss vor dem Ende liegen)." });
                if (minutes < 1 || minutes > 1440)
                    return Results.BadRequest(new { error = "Die Minuten pro Tag müssen zwischen 1 und 1440 liegen." });

                ScheduleExceptionRepository.Upsert(new ScheduleException
                {
                    UserId = userId,
                    ExceptionDate = date,
                    DailyMinutes = minutes,
                    ScheduleStart = start,
                    ScheduleEnd = end,
                    CreatedAt = DateTime.Now
                });

                return Results.Ok(new { success = true });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // Admin Schedule Exception Delete API
        app.MapDelete("/api/admin/schedule-exception", (HttpContext ctx) =>
        {
            var idStr = ctx.Request.Query["id"].ToString();
            if (!int.TryParse(idStr, out var id))
                return Results.BadRequest(new { error = "Die ID ist nicht gültig." });

            ScheduleExceptionRepository.Delete(id);
            return Results.Ok(new { success = true });
        });


        // Admin Schedule Management POST API
        app.MapPost("/api/admin/schedule", async (HttpContext ctx) =>
        {
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                var body = await reader.ReadToEndAsync();
                var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;

                var userId = root.GetProperty("userId").GetInt32();
                var baseMinutes = root.GetProperty("baseDailyMinutes").GetInt32();
                var baseStartStr = root.GetProperty("baseScheduleStart").GetString() ?? "08:00";
                var baseEndStr = root.GetProperty("baseScheduleEnd").GetString() ?? "22:00";

                if (!TimeOnly.TryParse(baseStartStr, out var baseStart) || !TimeOnly.TryParse(baseEndStr, out var baseEnd) || baseStart >= baseEnd)
                {
                    return Results.BadRequest(new { error = "Die Standardzeiten sind nicht gültig (Format HH:mm, der Beginn muss vor dem Ende liegen)." });
                }
                if (baseMinutes < 1 || baseMinutes > 1440)
                {
                    return Results.BadRequest(new { error = "Die Minuten pro Tag müssen zwischen 1 und 1440 liegen." });
                }

                // Save base limits
                LimitRepository.Upsert(new LimitConfig
                {
                    UserId = userId,
                    DailyMinutes = baseMinutes,
                    ScheduleStart = baseStart,
                    ScheduleEnd = baseEnd
                });

                // Process 7 days
                if (root.TryGetProperty("days", out var daysElement) && daysElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var d in daysElement.EnumerateArray())
                    {
                        var dayOfWeek = (DayOfWeek)d.GetProperty("dayOfWeek").GetInt32();
                        var isCustom = d.GetProperty("isCustom").GetBoolean();
                        if (isCustom)
                        {
                            var dMinutes = d.GetProperty("dailyMinutes").GetInt32();
                            var dStartStr = d.GetProperty("scheduleStart").GetString() ?? "08:00";
                            var dEndStr = d.GetProperty("scheduleEnd").GetString() ?? "22:00";
                            if (TimeOnly.TryParse(dStartStr, out var dStart) && TimeOnly.TryParse(dEndStr, out var dEnd) && dStart < dEnd)
                            {
                                ScheduleRepository.SaveDaySchedule(new DaySchedule
                                {
                                    UserId = userId,
                                    DayOfWeek = dayOfWeek,
                                    DailyMinutes = Math.Clamp(dMinutes, 1, 1440),
                                    ScheduleStart = dStart,
                                    ScheduleEnd = dEnd
                                });
                            }
                        }
                        else
                        {
                            ScheduleRepository.DeleteDaySchedule(userId, dayOfWeek);
                        }
                    }
                }

                return Results.Ok(new { success = true, message = "Der Zeitplan ist gespeichert." });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // Admin Check Updates API
        app.MapGet("/api/admin/update/check", async (HttpContext ctx) =>
        {
            var res = await UpdateService.CheckForUpdatesAsync();
            return Results.Ok(new
            {
                currentVersion = AppVersion.DisplayName,
                latestVersion = res.LatestVersion,
                hasUpdate = res.HasUpdate,
                releaseTitle = res.ReleaseTitle,
                releaseNotes = res.ReleaseNotes,
                downloadUrl = res.DownloadUrl,
                error = res.Error
            });
        });

        // Admin Apply Update API
        // The service ignores the request body (old clients send a downloadUrl). It reads the
        // latest release of AppVersion.GitHubRepo itself and runs only a checked installer (issue #8).
        app.MapPost("/api/admin/update/apply", async (HttpContext ctx) =>
        {
            var (success, msg) = await UpdateService.ApplyLatestUpdateAsync();
            return Results.Ok(new { success, message = msg });
        });

        // Admin Settings GET API
        app.MapGet("/api/admin/settings", (HttpContext ctx) =>
        {
            return Results.Ok(new
            {
                telegramConfigured = !string.IsNullOrWhiteSpace(SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken)) &&
                                     !string.IsNullOrWhiteSpace(SettingsRepository.Get(SettingsRepository.KeyTelegramChatId)),
                telegramNotifySignIn = SettingsRepository.IsTelegramNotifySignInEnabled(),
                telegramNotifySignOut = SettingsRepository.IsTelegramNotifySignOutEnabled(),
                telegramNotifyAdminLogon = SettingsRepository.IsTelegramNotifyAdminLogonEnabled(),
                promptResponsePresets = SettingsRepository.GetMessage(SettingsRepository.KeyPromptResponsePresets),
                msgCategoryWarn = SettingsRepository.GetMessage(SettingsRepository.KeyMsgCategoryWarn),
                msgCategorySuspended = SettingsRepository.GetMessage(SettingsRepository.KeyMsgCategorySuspended),
                telegramNotifyBreak = SettingsRepository.IsTelegramNotifyBreakEnabled(),
                msgBreakWarn = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBreakWarn),
                msgBreakStart = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBreakStart),
                msgBreakRunning = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBreakRunning),
                msgProgramBlocked = SettingsRepository.GetMessage(SettingsRepository.KeyMsgProgramBlocked),
                notifyBlockedTelegram = SettingsRepository.IsNotifyBlockedTelegramEnabled(),
                // session-probe-and-agent-channel D12: the switch of the probe locks and the "would lock" events of the
                // last 7 days of the Control Time Zone (D14). The events table keeps the local time of the machine.
                probeLocksEnforced = SettingsRepository.IsProbeLocksEnforced(),
                probeWouldLockEvents = EventRepository.GetEvents(from: ControlTime.Current.StartOfLastDaysUtc(7).ToLocalTime())
                    .Count(e => e.EventType == EventType.PROBE_WOULD_LOCK),
                // server-settings-editor: the request limit, the warning intervals and the Language Preset, in the forms
                // that the dialog can save again (PolicySettingValues). A missing key gives the value that the service uses.
                maxDailyRequests = PolicySettingValues.MaxDailyRequestsForDisplay(SettingsRepository.GetOrNull(SettingsRepository.KeyMaxDailyRequests)),
                alertIntervals = PolicySettingValues.AlertIntervalsForDisplay(SettingsRepository.GetOrNull(SettingsRepository.KeyAlertIntervals)),
                languagePreset = SettingsRepository.GetLanguagePreset(),
            });
        });

        // Admin Settings POST API
        app.MapPost("/api/admin/settings", async (HttpContext ctx) =>
        {
            try
            {
                using var reader = new StreamReader(ctx.Request.Body);
                var body = await reader.ReadToEndAsync();
                var doc = JsonDocument.Parse(body);

                // server-settings-editor: check the three values before the first write, so a refused body changes nothing.
                var policyValues = PolicySettingValues.Read(doc.RootElement);
                if (policyValues.Error is { } valueError)
                    return Results.BadRequest(new { error = valueError });

                if (doc.RootElement.TryGetProperty("telegramNotifySignIn", out var si))
                {
                    SettingsRepository.Set(SettingsRepository.KeyTelegramNotifySignIn, si.GetBoolean() ? "true" : "false");
                }
                if (doc.RootElement.TryGetProperty("telegramNotifySignOut", out var so))
                {
                    SettingsRepository.Set(SettingsRepository.KeyTelegramNotifySignOut, so.GetBoolean() ? "true" : "false");
                }
                if (doc.RootElement.TryGetProperty("telegramNotifyAdminLogon", out var al))
                {
                    SettingsRepository.Set(SettingsRepository.KeyTelegramNotifyAdminLogon, al.GetBoolean() ? "true" : "false");
                }
                if (doc.RootElement.TryGetProperty("promptResponsePresets", out var pr))
                {
                    SettingsRepository.Set(SettingsRepository.KeyPromptResponsePresets, pr.GetString() ?? string.Empty); // An empty list gives the default reasons of the preset.
                }
                // An empty text keeps the old one.
                if (doc.RootElement.TryGetProperty("msgCategoryWarn", out var mcw) && !string.IsNullOrWhiteSpace(mcw.GetString()))
                {
                    SettingsRepository.Set(SettingsRepository.KeyMsgCategoryWarn, mcw.GetString()!.Trim());
                }
                if (doc.RootElement.TryGetProperty("msgCategorySuspended", out var mcs) && !string.IsNullOrWhiteSpace(mcs.GetString()))
                {
                    SettingsRepository.Set(SettingsRepository.KeyMsgCategorySuspended, mcs.GetString()!.Trim());
                }
                if (doc.RootElement.TryGetProperty("telegramNotifyBreak", out var nb))
                {
                    SettingsRepository.Set(SettingsRepository.KeyTelegramNotifyBreak, nb.GetBoolean() ? "true" : "false");
                }
                foreach (var (field, key) in new[]
                {
                    ("msgBreakWarn", SettingsRepository.KeyMsgBreakWarn),
                    ("msgBreakStart", SettingsRepository.KeyMsgBreakStart),
                    ("msgBreakRunning", SettingsRepository.KeyMsgBreakRunning),
                })
                {
                    if (doc.RootElement.TryGetProperty(field, out var text) && !string.IsNullOrWhiteSpace(text.GetString()))
                        SettingsRepository.Set(key, text.GetString()!.Trim());
                }
                if (doc.RootElement.TryGetProperty("msgProgramBlocked", out var mpb) && !string.IsNullOrWhiteSpace(mpb.GetString()))
                {
                    SettingsRepository.Set(SettingsRepository.KeyMsgProgramBlocked, mpb.GetString()!.Trim());
                }
                if (doc.RootElement.TryGetProperty("notifyBlockedTelegram", out var nbt))
                {
                    SettingsRepository.Set(SettingsRepository.KeyNotifyBlockedTelegram, nbt.GetBoolean() ? "1" : "0");
                }
                // The probe locks (D12). The Session Probe host reads the value within 10 s; the switch to on clears the
                // budget and the strike, so the switch itself never locks.
                if (doc.RootElement.TryGetProperty("probeLocksEnforced", out var ple))
                {
                    var on = ple.GetBoolean();
                    if (on != SettingsRepository.IsProbeLocksEnforced())
                        _logger.Warning("Admin switched the probe locks {State}", on ? "on" : "off");
                    SettingsRepository.Set(SettingsRepository.KeyProbeLocksEnforced, on ? "1" : "0");
                }
                if (policyValues.MaxDailyRequests is { } maxRequests)
                    SettingsRepository.Set(SettingsRepository.KeyMaxDailyRequests, maxRequests.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (policyValues.AlertIntervals is { } alertIntervals)
                    SettingsRepository.Set(SettingsRepository.KeyAlertIntervals, alertIntervals);
                // The preset switch runs after the texts of the body: a default text of the old preset in the body then
                // gets the default of the new preset, and an edited text stays (child-messages, "A preset switch keeps
                // the edited texts").
                if (policyValues.LanguagePreset is { } preset && preset != SettingsRepository.GetLanguagePreset())
                {
                    var kept = SettingsRepository.ApplyLanguagePreset(preset);
                    _logger.Information("Admin switched the Language Preset to {Preset}; {Kept} edited text(s) kept", preset, kept.Count);
                }

                return Results.Ok(new { success = true });
            }
            catch
            {
                return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." });
            }
        });

        // ═══ App Categories: Category Limits and App Rules (admin only) ═══
        app.MapGet("/api/admin/categories", (HttpContext ctx) =>
        {
            var limits = CategoryRepository.GetLimits();
            var modes = CategoryRepository.GetModes();
            var today = ControlTime.Current.Today;
            var usageToday = UserRepository.GetAll().Where(u => u.IsRestricted).SelectMany(u =>
                UsageLedger.Shared.CategoryUsage(u.Id, today).Select(kv => new
                {
                    username = u.Username,
                    category = kv.Key.ToString(),
                    minutes = kv.Value,
                })).ToList();
            return Results.Ok(new
            {
                categories = AppCategories.All.Select(c => new
                {
                    category = c.ToString(),
                    weekdayMinutes = limits[c].WeekdayMinutes,
                    weekendMinutes = limits[c].WeekendMinutes,
                    editable = c != AppCategory.System,
                    mode = CategoryModes.ToText(modes[c]),
                    modeEditable = CategoryModes.IsEditable(c),
                }),
                usageToday,
                maxMinutes = DailyLimit.MaxMinutes,
            });
        });

        app.MapPut("/api/admin/categories", async (HttpContext ctx) =>
        {
            JsonElement root;
            try { root = (await JsonDocument.ParseAsync(ctx.Request.Body)).RootElement.Clone(); }
            catch (JsonException) { return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." }); }

            if (!root.TryGetProperty("category", out var catProp) || catProp.ValueKind != JsonValueKind.String ||
                !AppCategories.TryParse(catProp.GetString(), out var category))
                return Results.BadRequest(new { error = "Diese Kategorie gibt es nicht." });
            if (!TryReadMinutes(root, "weekdayMinutes", out var weekday) || !TryReadMinutes(root, "weekendMinutes", out var weekend))
                return Results.BadRequest(new { error = $"Ein Limit muss eine ganze Zahl von 0 bis {DailyLimit.MaxMinutes} sein, oder leer für kein Limit." });

            try
            {
                CategoryRepository.SetLimit(category, new DailyLimit(weekday, weekend));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            _logger.Information("Web Admin set the {Category} limit to {Weekday}/{Weekend}", category, weekday?.ToString() ?? "none", weekend?.ToString() ?? "none");
            return Results.Ok(new { success = true });
        });

        // The Category Mode (category-allow-deny, design D12). A change never closes a program that runs: the new rule
        // snapshot moves the block epoch, so the enforcer suspends it (design D11).
        app.MapPut("/api/admin/categories/{category}/mode", async (HttpContext ctx, string category) =>
        {
            if (!AppCategories.TryParse(category, out var parsed))
                return Results.BadRequest(new { error = "Diese Kategorie gibt es nicht." });
            JsonElement root;
            try { root = (await JsonDocument.ParseAsync(ctx.Request.Body)).RootElement.Clone(); }
            catch (JsonException) { return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." }); }
            if (root.ValueKind != JsonValueKind.Object)
                return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." });

            if (!root.TryGetProperty("mode", out var m) || m.ValueKind != JsonValueKind.String || !CategoryModes.TryParse(m.GetString(), out var mode))
                return Results.BadRequest(new { error = "Der Modus muss \"allowed\" oder \"blocked\" sein." });
            if (!CategoryModes.IsAllowed(parsed, mode))
                return Results.BadRequest(new { error = "Diese Kategorie kann nicht gesperrt werden." });

            CategoryRepository.SetMode(parsed, mode);
            _logger.Information("Web Admin set the mode of {Category} to {Mode}", parsed, mode);
            return Results.Ok(new { success = true });
        });

        app.MapGet("/api/admin/app-rules", (HttpContext ctx) =>
        {
            var modes = CategoryRepository.GetModes();
            return Results.Ok(new
            {
                rules = AppRuleRepository.GetAllRows().Select(r => new
                {
                    id = r.Rule.Id,
                    matchType = r.Rule.MatchType switch
                    {
                        RuleMatchType.File => "file",
                        RuleMatchType.Folder => "folder",
                        RuleMatchType.Package => "package",
                        _ => throw new InvalidOperationException($"Unknown match type {r.Rule.MatchType}."),
                    },
                    pattern = r.Rule.Pattern,
                    category = r.Rule.Category.ToString(),
                    weekdayMinutes = r.Rule.AppLimit?.WeekdayMinutes,
                    weekendMinutes = r.Rule.AppLimit?.WeekendMinutes,
                    isDefault = r.IsDefault,
                    // The Effective Block (read only); the Rule Exception is the stored value.
                    blocked = EffectiveBlock.Of(r.Rule, modes),
                    exception = RuleExceptions.ToText(r.Rule.Exception),
                    defaultBrowser = CategoryDefaults.IsBlockedBrowser(r.Rule.MatchType, r.Rule.Pattern),
                }),
            });
        });

        // The blocked programs of one day (default: today), per Restricted User and program. The file name and the
        // path are untrusted text: a client shows them as text.
        // The Admin Session gate in front of each /api/admin/ route covers it (AdminRoutePolicy, deny by default).
        app.MapGet("/api/admin/blocked-starts", (HttpContext ctx) =>
        {
            var dateText = ctx.Request.Query["date"].ToString();
            DateOnly date;
            if (string.IsNullOrWhiteSpace(dateText))
                date = ControlTime.Current.Today;
            else if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                         System.Globalization.DateTimeStyles.None, out date))
                return Results.BadRequest(new { error = "Das Datum ist nicht gültig (Format JJJJ-MM-TT)." });

            var names = new Dictionary<int, string>();
            string NameOf(int userId)
            {
                if (!names.TryGetValue(userId, out var name))
                    names[userId] = name = UserRepository.GetById(userId)?.Username ?? userId.ToString();
                return name;
            }

            return Results.Ok(new
            {
                date = date.ToString("yyyy-MM-dd"),
                starts = BlockedStartRepository.GetForDate(date).Select(r => new
                {
                    username = NameOf(r.UserId),
                    fileName = r.FileName,
                    exePath = r.ExePath,
                    closedCount = r.ClosedCount,
                    suspendedCount = r.SuspendedCount,
                    firstAt = r.FirstAtUtc,
                    lastAt = r.LastAtUtc,
                }),
            });
        });

        app.MapPost("/api/admin/app-rules", async (HttpContext ctx) =>
        {
            var (rule, error) = await ReadRuleAsync(ctx);
            if (rule is null) return Results.BadRequest(new { error });
            try
            {
                var id = AppRuleRepository.Insert(rule.Value.MatchType, rule.Value.Pattern, rule.Value.Category, rule.Value.AppLimit,
                    rule.Value.Exception ?? RuleException.Inherit);
                _logger.Information("Web Admin added App Rule {Id}: {Type} {Pattern} -> {Category}, exception {Exception}",
                    id, rule.Value.MatchType, rule.Value.Pattern, rule.Value.Category, rule.Value.Exception ?? RuleException.Inherit);
                return Results.Ok(new { success = true, id });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        });

        app.MapPut("/api/admin/app-rules/{id:long}", async (HttpContext ctx, long id) =>
        {
            var (rule, error) = await ReadRuleAsync(ctx);
            if (rule is null) return Results.BadRequest(new { error });
            try
            {
                // A missing "exception" keeps the stored one, so a client that does not send it does not remove a block.
                if (!AppRuleRepository.Update(id, rule.Value.MatchType, rule.Value.Pattern, rule.Value.Category, rule.Value.AppLimit, rule.Value.Exception))
                    return Results.NotFound(new { error = "Diese Regel gibt es nicht." });
                _logger.Information("Web Admin changed App Rule {Id}: {Type} {Pattern} -> {Category}, exception {Exception}",
                    id, rule.Value.MatchType, rule.Value.Pattern, rule.Value.Category, rule.Value.Exception?.ToString() ?? "unchanged");
                return Results.Ok(new { success = true });
            }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
            catch (InvalidOperationException ex) { return Results.Conflict(new { error = ex.Message }); }
        });

        app.MapDelete("/api/admin/app-rules/{id:long}", (HttpContext ctx, long id) =>
        {
            if (!AppRuleRepository.Delete(id))
                return Results.NotFound(new { error = "Diese Regel gibt es nicht." });
            _logger.Information("Web Admin deleted App Rule {Id}", id);
            return Results.Ok(new { success = true });
        });

        // ═══ Breaks (add-usage-breaks, design D14). The admin gate covers each route below /api/admin/. ═══
        app.MapGet("/api/admin/breaks", (HttpContext ctx) =>
        {
            var now = DateTime.UtcNow;
            return Results.Ok(_breakEnforcer.GetStatus().Select(s => BreakItem(s, now)).ToList());
        });

        app.MapPut("/api/admin/breaks/{userId:int}", async (HttpContext ctx, int userId) =>
        {
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted)
                return Results.NotFound(new { error = "Diesen eingeschränkten Benutzer gibt es nicht." });

            JsonElement root;
            try { root = (await JsonDocument.ParseAsync(ctx.Request.Body)).RootElement.Clone(); }
            catch (JsonException) { return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." }); }

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("enabled", out var enabledProp)
                || enabledProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !TryReadWholeNumber(root, "useMinutes", out var useMinutes)
                || !TryReadWholeNumber(root, "breakMinutes", out var breakMinutes))
                return Results.BadRequest(new { error = "Die Felder enabled (true oder false), useMinutes und breakMinutes (ganze Zahlen) sind nötig." });

            var rule = new BreakRule(enabledProp.GetBoolean(), useMinutes, breakMinutes);
            if (!rule.IsValid)
                return Results.BadRequest(new
                {
                    error = $"Die Nutzungszeit muss {BreakRule.MinUseMinutes} bis {BreakRule.MaxUseMinutes} Minuten haben, " +
                            $"die Pause {BreakRule.MinBreakMinutes} bis {BreakRule.MaxBreakMinutes} Minuten."
                });

            _breakEnforcer.ChangeRule(user, rule);
            _logger.Information("Web Admin set the Break Rule of {Username} to {Rule}", user.Username, rule);
            var status = _breakEnforcer.GetStatus().First(s => s.UserId == user.Id);
            return Results.Ok(BreakItem(status, DateTime.UtcNow));
        });

        app.MapPost("/api/admin/breaks/{userId:int}/end", (HttpContext ctx, int userId) =>
        {
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted)
                return Results.NotFound(new { error = "Diesen eingeschränkten Benutzer gibt es nicht." });

            // The session stays locked: the child unlocks it (hard rule, no program closes). The Server Command
            // end_break runs the same code (ParentActions).
            return _parentActions.EndBreak(user) == ParentEndOutcome.Ended
                ? Results.Ok(new { ended = true })
                : Results.Conflict(new { error = "Bei diesem Benutzer läuft keine Pause." });
        });

        // ═══ Today (change bedtime-extension, design D6). The admin gate covers each route below /api/admin/; in Server
        // Mode each of them answers 403. The Policy Server has the same request and response shapes. ═══
        app.MapGet("/api/admin/today", (HttpContext ctx) =>
            Results.Ok(UserRepository.GetAll().Where(u => u.IsRestricted)
                .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                .Select(u => TodayJson(TodayCommands.Item(u))).ToList()));

        app.MapPost("/api/admin/today/{userId:int}/bedtime", async (HttpContext ctx, int userId) =>
        {
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted)
                return Results.NotFound(new { error = "Diesen eingeschränkten Benutzer gibt es nicht." });
            JsonElement root;
            try { root = (await JsonDocument.ParseAsync(ctx.Request.Body)).RootElement.Clone(); }
            catch (JsonException) { return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." }); }
            int? add = null;
            var noEnd = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("noEnd", out var ne) && ne.ValueKind == JsonValueKind.True;
            if (!noEnd)
            {
                if (!TryReadWholeNumber(root, "addMinutes", out var minutes) || !TodayEnd.IsValidAddMinutes(minutes))
                    return Results.BadRequest(new { error = "Nötig ist addMinutes (30 oder 60) oder noEnd (true)." });
                add = minutes;
            }
            var (item, refusal) = TodayCommands.Bedtime(user, add);
            if (item is null)
                return Results.Conflict(new { error = TodayCommands.Text(refusal) });
            _logger.Information("Web Admin moved today's end of {Username} to {End}", user.Username, item.End?.ToString("HH:mm"));
            return Results.Ok(TodayJson(item));
        });

        app.MapPost("/api/admin/today/{userId:int}/breaks", async (HttpContext ctx, int userId) =>
        {
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted)
                return Results.NotFound(new { error = "Diesen eingeschränkten Benutzer gibt es nicht." });
            JsonElement root;
            try { root = (await JsonDocument.ParseAsync(ctx.Request.Body)).RootElement.Clone(); }
            catch (JsonException) { return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." }); }
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("off", out var offProp)
                || offProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return Results.BadRequest(new { error = "Das Feld off (true oder false) ist nötig." });
            var item = TodayCommands.SetBreaksOff(user, offProp.GetBoolean());
            _logger.Information("Web Admin set Breaks Off Today of {Username} to {Off}", user.Username, item.BreaksOff);
            return Results.Ok(TodayJson(item));
        });

        // ═══ Category Breaks (category-breaks, design D11). The admin gate covers each route below /api/admin/; in Server
        // Mode each of them answers 403. The Policy Server has the same request and response shapes. ═══
        app.MapGet("/api/admin/category-breaks", (HttpContext ctx) =>
        {
            var now = DateTime.UtcNow;
            return Results.Ok(UserRepository.GetAll().Where(u => u.IsRestricted)
                .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                .Select(u => new
                {
                    userId = u.Id,
                    username = u.Username,
                    deviceSupported = true,
                    offToday = BreakEnforcer.IsOffToday(u.Id),
                    categories = _categoryBreaks.GetStatus(u.Id).Select(s => CategoryBreakItem(s, now)).ToList(),
                })
                .ToList());
        });

        app.MapPut("/api/admin/category-breaks/{userId:int}/{category}", async (HttpContext ctx, int userId, string category) =>
        {
            if (!AppCategories.TryParse(category, out var parsed) || !CategoryBreakRule.IsAllowedCategory(parsed))
                return Results.BadRequest(new { error = CategoryBreakCategoryError(category) });
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted)
                return Results.NotFound(new { error = "Diesen eingeschränkten Benutzer gibt es nicht." });

            JsonElement root;
            try { root = (await JsonDocument.ParseAsync(ctx.Request.Body)).RootElement.Clone(); }
            catch (JsonException) { return Results.BadRequest(new { error = "Die Anfrage ist nicht gültig." }); }

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("enabled", out var enabledProp)
                || enabledProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                || !TryReadWholeNumber(root, "useMinutes", out var useMinutes)
                || !TryReadWholeNumber(root, "breakMinutes", out var breakMinutes))
                return Results.BadRequest(new { error = "Die Felder enabled (true oder false), useMinutes und breakMinutes (ganze Zahlen) sind nötig." });

            var rule = new CategoryBreakRule(enabledProp.GetBoolean(), useMinutes, breakMinutes);
            if (!rule.IsValid)
                return Results.BadRequest(new { error = CategoryBreakRangeError });

            _categoryBreaks.ChangeRule(user, parsed, rule);
            _logger.Information("Web Admin set the Category Break Rule {Category} of {Username} to {Rule}", parsed, user.Username, rule);
            var status = _categoryBreaks.GetStatus(user.Id).First(s => s.Category == parsed);
            return Results.Ok(CategoryBreakItem(status, DateTime.UtcNow));
        });

        app.MapPost("/api/admin/category-breaks/{userId:int}/{category}/end", (HttpContext ctx, int userId, string category) =>
        {
            if (!AppCategories.TryParse(category, out var parsed) || !CategoryBreakRule.IsAllowedCategory(parsed))
                return Results.BadRequest(new { error = CategoryBreakCategoryError(category) });
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted)
                return Results.NotFound(new { error = "Diesen eingeschränkten Benutzer gibt es nicht." });

            // The programs of the category resume within the next tick; nothing closes (hard rule). The Server Command
            // end_category_break runs the same code (ParentActions).
            return _parentActions.EndCategoryBreak(user, parsed) == ParentEndOutcome.Ended
                ? Results.Ok(new { ended = true })
                : Results.Conflict(new { error = "Für diese Kategorie läuft keine Pause." });
        });

    }

    /// <summary>The German text of the range check of a Category Break Rule (web admin, PC and Policy Server).</summary>
    internal static readonly string CategoryBreakRangeError =
        $"Die Spielzeit muss {CategoryBreakRule.MinUseMinutes} bis {CategoryBreakRule.MaxUseMinutes} Minuten haben, " +
        $"die Pause {CategoryBreakRule.MinBreakMinutes} bis {CategoryBreakRule.MaxBreakMinutes} Minuten.";

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string CategoryBreakCategoryError(string category) =>
        AppCategories.TryParse(category, out var parsed) && parsed == AppCategory.System
            ? "System kann keine Pause haben."
            : "Diese Kategorie gibt es nicht.";

    /// <summary>One category of <c>GET /api/admin/category-breaks</c>. A category without a rule has the form values, off.</summary>
    private static object CategoryBreakItem(CategoryBreakStatus s, DateTime nowUtc)
    {
        var rule = s.Rule ?? CategoryBreakRule.FormDefault;
        return new
        {
            category = s.Category.ToString(),
            enabled = s.Rule?.Enabled ?? false,
            useMinutes = rule.UseMinutes,
            breakMinutes = rule.BreakMinutes,
            playMinutes = s.PlayMinutes,
            breakEndsAt = s.BreakEndsUtc is { } end && end > nowUtc
                ? DateTime.SpecifyKind(end, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture)
                : null,
            breakPointMinutes = s.Rule is { Enabled: true } r ? s.BreakPointMinutes ?? r.UseMinutes : (int?)null,
            todayPlan = PlanItem(s.TodayPlan),
        };
    }

    /// <summary>An item of the today routes (change bedtime-extension, design D6). The PC enforces Breaks Off Today itself.</summary>
    private static object TodayJson(TodayItem item) => new
    {
        userId = item.UserId,
        username = item.Username,
        date = item.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        scheduleStart = item.Start is { } start ? TodayEnd.Text(start) : null,
        scheduleEnd = item.End is { } end ? TodayEnd.Text(end) : null,
        normalEnd = item.NormalEnd is { } normal ? TodayEnd.Text(normal) : null,
        extended = item.Extended,
        breaksOff = item.BreaksOff,
        breaksFeature = true,
    };

    /// <summary>
    /// The bonus message of a grant of the web admin: with a later end one message with both values (bedtime-extension,
    /// design D7), else the bonus text that the parent can edit.
    /// </summary>
    private static void ShowBonusMessage(int sessionId, int minutes, TimeOnly? laterEnd)
    {
        if (laterEnd is not null)
        {
            var (title, body) = TodayNotices.BonusMessage(SessionTexts.For(SettingsRepository.GetLanguagePreset()), minutes, laterEnd);
            NotificationManager.SendMessage(sessionId, title, body, false, 20);
            return;
        }
        var msg = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBonusGranted, new Dictionary<string, string>
        {
            ["minutes"] = minutes.ToString()
        });
        NotificationManager.SendMessage(sessionId, "Parental Control", msg, false, 15);
    }

    private static TimeOnly? TryFitEnd(GraceRequest request)
    {
        try { return TodayCommands.FitEnd(request); }
        catch (Exception) { return null; }
    }

    /// <summary>One item of <c>GET /api/admin/breaks</c>. <c>breakEndsAt</c> is a UTC time, or null if no Break runs.</summary>
    private static object BreakItem(BreakStatus s, DateTime nowUtc) => new
    {
        userId = s.UserId,
        username = s.Username,
        enabled = s.Rule.Enabled,
        useMinutes = s.Rule.UseMinutes,
        breakMinutes = s.Rule.BreakMinutes,
        continuousUseMinutes = s.ContinuousUseMinutes,
        breakEndsAt = s.BreakEndsUtc is { } end && end > nowUtc
            ? DateTime.SpecifyKind(end, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture)
            : null,
        breakPointMinutes = s.Rule.Enabled ? s.BreakPoint : (int?)null,
        todayPlan = PlanItem(s.TodayPlan),
        offToday = s.OffToday,
    };

    /// <summary>The field <c>todayPlan</c> of the break routes (even-break-pacing, design D8): null without a plan.</summary>
    internal static object? PlanItem(BreakPace? pace) => pace is null ? null : new
    {
        blocks = pace.Blocks,
        blockMinutes = pace.BlockMinutes,
        breaks = pace.Breaks,
        // bonus-into-current-block, design D5: the minutes of the day with the Bonus Minutes; the bonus adds no block.
        playMinutes = pace.DayMinutes,
        bonusMinutes = pace.BonusMinutes,
    };

    /// <summary>Reads a required whole number. Returns false if the field is missing, not a number or not whole.</summary>
    private static bool TryReadWholeNumber(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value);
    }

    /// <summary>
    /// Reads an optional minute value: missing, null or "" = no value; else a whole number from 0 to 1440.
    /// Returns false for any other value.
    /// </summary>
    private static bool TryReadMinutes(JsonElement root, string name, out int? minutes)
    {
        minutes = null;
        if (!root.TryGetProperty(name, out var prop))
            return true;
        switch (prop.ValueKind)
        {
            case JsonValueKind.Null:
                return true;
            case JsonValueKind.String when string.IsNullOrWhiteSpace(prop.GetString()):
                return true;
            case JsonValueKind.String when int.TryParse(prop.GetString(), out var fromText):
                minutes = fromText;
                break;
            case JsonValueKind.Number when prop.TryGetInt32(out var number):
                minutes = number;
                break;
            default:
                return false;
        }
        return DailyLimit.IsValidMinutes(minutes);
    }

    /// <summary>
    /// Reads an App Rule from the request body. <c>exception</c> is optional: missing or null gives a null value.
    /// The validation of a rule change runs in the repository against the stored Rule Exception.
    /// </summary>
    private static async Task<((RuleMatchType MatchType, string Pattern, AppCategory Category, DailyLimit? AppLimit, RuleException? Exception)? Rule, string? Error)> ReadRuleAsync(HttpContext ctx)
    {
        JsonElement root;
        try { root = (await JsonDocument.ParseAsync(ctx.Request.Body)).RootElement.Clone(); }
        catch (JsonException) { return (null, "Invalid JSON."); }

        var typeText = root.TryGetProperty("matchType", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        RuleMatchType? matchType = typeText?.ToLowerInvariant() switch
        {
            "file" => RuleMatchType.File,
            "folder" => RuleMatchType.Folder,
            "package" => RuleMatchType.Package, // store-package-rules, design D8
            _ => null,
        };
        if (matchType is null)
            return (null, "matchType must be \"file\", \"folder\" or \"package\".");

        var pattern = root.TryGetProperty("pattern", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
        if (!root.TryGetProperty("category", out var c) || c.ValueKind != JsonValueKind.String || !AppCategories.TryParse(c.GetString(), out var category))
            return (null, "Unknown category.");
        if (!TryReadMinutes(root, "weekdayMinutes", out var weekday) || !TryReadMinutes(root, "weekendMinutes", out var weekend))
            return (null, $"An App Limit must be a whole number from 0 to {DailyLimit.MaxMinutes}, or empty.");

        RuleException? exception = null;
        if (root.TryGetProperty("exception", out var e) && e.ValueKind != JsonValueKind.Null)
        {
            if (e.ValueKind != JsonValueKind.String || !RuleExceptions.TryParse(e.GetString(), out var parsed))
                return (null, "Die Ausnahme muss \"inherit\", \"allow\" oder \"block\" sein.");
            exception = parsed;
        }
        // An open page of the version before category-allow-deny sends only the block switch. The service never drops it
        // silently (design D12).
        else if (root.TryGetProperty("blocked", out var b) && b.ValueKind != JsonValueKind.Null)
        {
            return (null, "Bitte lade die Seite neu.");
        }

        DailyLimit? appLimit = weekday is null && weekend is null ? null : new DailyLimit(weekday, weekend);
        var error = AppRule.Validate(matchType.Value, pattern, category, appLimit, exception ?? RuleException.Inherit, CategoryRepository.LocalProtectedPrograms());
        return error is null ? ((matchType.Value, pattern, category, appLimit, exception), null) : (null, error);
    }

    /// <summary>
    /// The one gate for all routes below <c>/api/admin/</c> (require-admin-sign-in D4). Deny by default: each admin
    /// route needs an Admin Session, and a state-changing request from another origin is refused (D8).
    /// </summary>
    /// <summary>
    /// Answers 503 on each route until the start gate opens (third review, SF3). The web server binds its port before
    /// the data folder step, but the database is not safe to use before the gate. Without a gate (a test) it passes.
    /// </summary>
    private async Task StartGateAsync(HttpContext ctx, Func<Task> next)
    {
        if (_startup is null || _startup.IsReady)
        {
            await next();
            return;
        }
        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        ctx.Response.Headers.RetryAfter = "10";
        ctx.Response.ContentType = "text/plain; charset=utf-8";
        await ctx.Response.WriteAsync("Parental Control startet noch. Bitte versuche es gleich noch einmal.");
    }

    private async Task AdminGateAsync(HttpContext ctx, Func<Task> next)
    {
        var template = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var routeClass = AdminRoutePolicy.Classify(ctx.Request.Path.Value, template);
        if (routeClass == AdminRouteClass.Open)
        {
            await next();
            return;
        }

        // Server Mode (central-policy-server, design D12): each admin route, also the login and the logout, answers 403
        // before any handler runs. No handler runs, so no data changes and no Admin Session is issued. The mode comes
        // from the copy in memory (ServerMode), so the switch needs no restart.
        if (ServerMode.Link is { } link)
        {
            // A process of the child can send many requests: at most one log line in 10 minutes.
            if (_managedRefusals.Take("server-mode", TimeSpan.FromMilliseconds(Environment.TickCount64), out var suppressedRefusals))
                _logger.Information("Admin route {Method} {Path} refused: Server Mode ({Suppressed} same refusals left out)",
                    ctx.Request.Method, ctx.Request.Path.Value, suppressedRefusals);
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            ctx.Response.Headers.CacheControl = "no-store";
            // JSON with the German text as a value: the login form of the SPA shows "message" as text, never as HTML.
            await ctx.Response.WriteAsJsonAsync(new { error = "managed", message = ServerModeTexts.Managed(link.ServerUrl) });
            return;
        }

        var sessionValid = routeClass == AdminRouteClass.Admin && _adminAccess.IsSessionValid(ctx);
        var result = AdminRoutePolicy.Decide(routeClass, ctx.Request.Method, ctx.Request.Headers.Origin.ToString(), ctx.Request.Host.Value, sessionValid);
        switch (result)
        {
            case AdminGateResult.Forbidden:
                _logger.Warning("Admin gate refused {Method} {Path} from origin {Origin}", ctx.Request.Method, ctx.Request.Path.Value, ctx.Request.Headers.Origin.ToString());
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            case AdminGateResult.Unauthorized:
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            default:
                await next();
                return;
        }
    }

    /// <summary>
    /// The answer to a refused login. A form post gets the HTML page as before. A JSON request (the web admin, ADR 0009)
    /// gets <c>{ error, message, blockedUntil }</c>: the German text of <see cref="AdminAccessTexts"/>, so the page
    /// shows the text of the service and, for a block, the time when the block ends.
    /// </summary>
    private static IResult LoginRefusal(HttpContext ctx, int statusCode, string error, string message,
        Func<string>? formPage = null, string? blockedUntil = null)
    {
        if (!ctx.Request.HasFormContentType)
            return Results.Json(new { error, message, blockedUntil }, statusCode: statusCode);
        var html = formPage?.Invoke() ?? AdminPage.RenderLogin(message);
        return Results.Content(html, "text/html; charset=utf-8", statusCode: statusCode);
    }

    /// <summary>Reads the code of a login from a form or a JSON body. A body without a code gives null.</summary>
    private static async Task<string?> ReadLoginCodeAsync(HttpContext ctx)
    {
        try
        {
            if (ctx.Request.HasFormContentType)
            {
                var form = await ctx.Request.ReadFormAsync();
                return form["code"].ToString();
            }

            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("code", out var code)
                   && code.ValueKind == JsonValueKind.String
                ? code.GetString()
                : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or BadHttpRequestException)
        {
            return null;
        }
    }

    private async Task<ScreenCaptureRecord?> TriggerCaptureAndWaitAsync(string username, string trigger, int timeoutSeconds = 15)
    {
        var user = UserRepository.GetByUsername(username);
        if (user == null) return null;

        var session = _sessionTracker.ActiveSessions.Values.FirstOrDefault(s => s.UserSid == user.Sid);
        if (session == null || session.IsLocked) return null;

        var tcs = new TaskCompletionSource<ScreenCaptureRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(ScreenCaptureRecord record)
        {
            if (record.UserId == user.Id)
            {
                tcs.TrySetResult(record);
            }
        }

        AgentRequests.CaptureReceived += Handler;
        try
        {
            var state = _captureStates.GetOrAdd(user.Username, _ => new CaptureCommandState());
            state.CaptureRequested = true;
            state.Trigger = trigger;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            cts.Token.Register(() => tcs.TrySetCanceled());

            return await tcs.Task;
        }
        catch
        {
            return null;
        }
        finally
        {
            AgentRequests.CaptureReceived -= Handler;
        }
    }
}
