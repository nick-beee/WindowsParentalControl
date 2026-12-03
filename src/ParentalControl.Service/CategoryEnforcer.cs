using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Core.Services;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Sessions;

namespace ParentalControl.Service;

/// <summary>
/// Enforces the Category Limits and App Limits. It sends the warnings, suspends the processes of an exe
/// that has no time left, keeps them suspended and resumes them when time is available again.
/// It also suspends a Blocked Program that runs, and gives each Blocked Start of the tick to
/// <see cref="BlockEnforcer"/>, the only code that closes a process.
/// It never closes or kills a process itself. If Windows refuses a suspension, it locks the session (fallback) through
/// <see cref="SessionLocker"/>, so a Lock Deferral can delay the lock.
/// Each suspension (also a blocked one) starts as a Pending Suspension: the Session Agent minimizes the windows of the
/// process, and the enforcer suspends it <see cref="PendingSuspensions.Delay"/> later. During a Session End Hold of a
/// session, it suspends no process of that session. After a refused hold, a Session End Guard keeps the processes
/// that the Session Agent resumed for the end of the session from a new suspension (<see cref="SessionEndGuards"/>).
/// A process that the child resumes again and again (a Child Resume) leads to a Resume Lock: after
/// <see cref="ResumeLocks.Threshold"/> Child Resumes of one user in <see cref="ResumeLocks.Window"/>, the enforcer locks each
/// unlocked session of that user through <see cref="SessionLocker"/> until the lock ends (<see cref="ResumeLocks"/>).
/// <see cref="UsageMonitorWorker"/> calls <see cref="Tick"/> every 60 seconds. A bonus approval, an admin
/// change, an unlock and the follow-up timer (the end of a Pending Suspension, a hold or a guard) call <see cref="RequestTick"/>.
/// </summary>
public sealed class CategoryEnforcer : IDisposable
{
    /// <summary>
    /// Test hook for the VM: an exe file name. A suspension of this exe fails as "access denied".
    /// Set it in the service environment only on a test machine.
    /// </summary>
    public const string TestSuspendFailEnv = "PARENTAL_CONTROL_TEST_SUSPEND_FAIL";

    private const string MessageTitle = "Parental Control";

    // The follow-up tick comes this much after the due time, so that it never comes a few milliseconds early.
    private static readonly TimeSpan FollowUpMargin = TimeSpan.FromSeconds(0.5);

    private readonly SessionTracker _sessionTracker;
    private readonly ForegroundHistory _foregroundHistory;
    private readonly TelegramBotService _telegram;
    private readonly Serilog.ILogger _logger;
    private readonly string? _testSuspendFailExe;
    private readonly BlockEnforcer _blockEnforcer;
    private readonly StorageHealth _health = StorageHealth.Shared;
    private readonly SessionLocker _locker;

    private readonly object _gate = new();
    // Volatile: LockForResumeLock reads it outside the gate before it waits for the message.
    private volatile bool _stopped;
    private DateOnly _sentDate;
    private readonly HashSet<string> _sentToday = new(StringComparer.OrdinalIgnoreCase);
    private int _tickRequested;
    private readonly SessionEndHolds _holds = new();
    private readonly SessionEndGuards _guards = new();
    private readonly PendingSuspensions _pending = new();
    // Thread-safe by a small lock of its own: AgentRequests unwatches a session at a session-end request before it waits
    // for the gate (lock-after-repeated-resume D12).
    private readonly ResumeLocks _resumes = new();
    // True after the stored Resume Locks are restored (D6). A failed read is tried again at each tick and logged once.
    private bool _resumeLocksRestored;
    private bool _resumeLockReadFailureLogged;
    // The day whose stored Foreground Window exes are in _foregroundHistory (#133), and the day of the last logged failure.
    private DateOnly? _foregroundRestoredDay;
    private DateOnly? _foregroundFailureLoggedDay;
    // The message of a Resume Lock: at most one shown message in 10 seconds per session, and one lock per session at a
    // time. The messages run outside the gate, so two ticks can overlap (issue #115).
    private readonly LockMessageSlots _resumeLockMessages = new(TimeSpan.FromSeconds(10));

    // The Category Break that ends the Resume Lock of each locked user, or null for the rest of the day (change
    // category-break-messages, design D4). Each tick sets it; the message reads it outside the gate.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, ResumeLockBreakEnd?> _resumeLockBreakEnds = new();
    private const int ResumeLockMessageSeconds = 5;
    private readonly Timer _followUp;
    // A copy of the Pending Suspensions for the status route, which reads it without the lock.
    private volatile IReadOnlyList<SuspendAction> _pendingSnapshot = [];

    /// <summary>For a test: a locker of its own, without a Lock Deferral from the web routes.</summary>
    public CategoryEnforcer(SessionTracker sessionTracker, ForegroundHistory foregroundHistory, TelegramBotService telegram, Serilog.ILogger logger)
        : this(sessionTracker, foregroundHistory, telegram, new SessionLocker(logger), logger,
            new CategoryBreakEnforcer(sessionTracker, new BreakEnforcer(logger), logger)) { }

    public CategoryEnforcer(SessionTracker sessionTracker, ForegroundHistory foregroundHistory, TelegramBotService telegram,
        SessionLocker locker, Serilog.ILogger logger, CategoryBreakEnforcer categoryBreaks)
    {
        CategoryBreaks = categoryBreaks;
        CategoryBreaks.Changed += RequestTick;
        _sessionTracker = sessionTracker;
        _locker = locker;
        _foregroundHistory = foregroundHistory;
        _telegram = telegram;
        _logger = logger;
        _followUp = new Timer(_ => RequestTick());
        _testSuspendFailExe = Environment.GetEnvironmentVariable(TestSuspendFailEnv);
        if (!string.IsNullOrWhiteSpace(_testSuspendFailExe))
            _logger.Warning("Category test hook active: a suspension of {Exe} fails", _testSuspendFailExe);
        _blockEnforcer = new BlockEnforcer(this, sessionTracker, logger);
        _ = Task.Run(_blockEnforcer.EnsureRunning); // at service start, before the first tick

        UsageRepository.BonusMinutesAdded += RequestTick;
        CategoryConfigCache.Changed += RequestTick;
        _sessionTracker.SessionUnlocked += OnSessionUnlocked;
        _sessionTracker.SessionEnded += OnSessionEnded;
    }

    public void Dispose()
    {
        UsageRepository.BonusMinutesAdded -= RequestTick;
        CategoryConfigCache.Changed -= RequestTick;
        CategoryBreaks.Changed -= RequestTick;
        _sessionTracker.SessionUnlocked -= OnSessionUnlocked;
        _sessionTracker.SessionEnded -= OnSessionEnded;
        _followUp.Dispose();
        _blockEnforcer.Dispose();
    }

    /// <summary>
    /// The Category Breaks (change <c>category-breaks</c>). The verdict of the planner reads <see cref="CategoryBreakEnforcer.IsRunning"/>,
    /// so a category in a Category Break is suspended with the reason CategoryBreak through this enforcer.
    /// </summary>
    public CategoryBreakEnforcer CategoryBreaks { get; }

    private void OnSessionUnlocked(int sessionId) => RequestTick();

    /// <summary>Runs <see cref="Tick"/> soon on a pool thread. Calls while one waits to start are merged.</summary>
    public void RequestTick()
    {
        if (Interlocked.Exchange(ref _tickRequested, 1) == 1)
            return;

        _ = Task.Run(() =>
        {
            Interlocked.Exchange(ref _tickRequested, 0);
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                // A failed check of a Category Limit counts as a failure in the next tick (failed tick, review of PR #67).
                var failure = _health.ReportFailure("category check", ex);
                _logger.Error(ex, "Error during the requested category check ({Cause})", failure.Kind);
            }
        });
    }

    public void Tick()
    {
        // The process start watcher runs also while no Restricted User is signed in, so that it sees the first
        // starts of a new session. After an error it starts again here. Outside the lock: a slow WMI start
        // must not stop the tick, which is the fallback of the watcher.
        _blockEnforcer.EnsureRunning();

        // The sessions of a Resume Lock. They are locked after the gate, because the message before the lock waits.
        var resumeLockSessions = new List<(int SessionId, int UserId)>();
        lock (_gate)
        {
            if (_stopped)
                return;

            RestoreResumeLocks();

            var nowUtc = DateTime.UtcNow;
            var today = ControlTime.Current.Today;
            if (_sentDate != today)
            {
                _sentToday.Clear();
                _sentDate = today;
            }

            RestoreForegroundHistory(today);

            var config = CategoryConfigCache.Current;

            foreach (var hold in _holds.Expire(nowUtc, today, id => _sessionTracker.ActiveSessions.ContainsKey(id)))
                OnHoldExpired(hold);
            foreach (var expired in _guards.Expire(nowUtc, id => _sessionTracker.ActiveSessions.ContainsKey(id)))
                _logger.Information("Session end guard of session {SessionId} ended by its time{Unconfirmed}", expired.Guard.SessionId,
                    expired.Confirmed ? "" : " without the end of the session: the next guard of the user in 15 min is repeated");

            // The sessions of Restricted Users, locked or not.
            var restrictedSessions = new Dictionary<int, int>();
            var users = new Dictionary<int, User>();
            foreach (var (sessionId, session) in _sessionTracker.ActiveSessions)
            {
                var user = UserRepository.GetBySid(session.UserSid);
                if (user is null || !user.IsRestricted)
                    continue;
                restrictedSessions[sessionId] = user.Id;
                users[user.Id] = user;
            }

            var dayLimits = users.Keys.ToDictionary(
                id => id,
                id => config.Calculator.Evaluate(
                    today,
                    UsageLedger.Shared.CategoryUsage(id, today), // stored plus Pending Usage (storage-failure)
                    UsageRepository.GetUsage(id, today)?.BonusMinutes ?? 0));

            var records = SuspensionRepository.GetAll();
            var recordKeys = records.Select(r => (r.Pid, r.StartTimeUtc)).ToHashSet();
            _guards.Retain(recordKeys);
            _resumes.Retain(recordKeys);
            if (restrictedSessions.Count == 0 && records.Count == 0)
            {
                _pending.Clear();
                PublishAndSchedule();
                return;
            }

            var sessionIds = restrictedSessions.Keys.Concat(records.Select(r => r.SessionId)).ToHashSet();
            var processes = ProcessControl.ListProcesses(sessionIds);
            var suspendedNow = processes.Where(p => p.IsSuspended).ToDictionary(p => (p.Pid, p.StartTimeUtc));
            _guards.Observe(records.Select(r => (r.Pid, r.StartTimeUtc)), suspendedNow.Keys.ToHashSet(), nowUtc);
            var guarded = _guards.Covered(nowUtc);
            var held = _holds.HeldSessions(nowUtc);

            SendWarnings(users, dayLimits, RunningExes(processes, restrictedSessions, config.Resolver));

            // Blocks: the decision "at its start" runs before the planner. A Blocked Start is closed here and
            // skipped by the planner; each other blocked process is suspended by the planner.
            var pendingClose = CloseBlockedStarts(processes, restrictedSessions, users, records, config);

            ExeVerdict VerdictFor(int userId, string path)
            {
                var resolution = config.Resolver.Resolve(path);
                var exhausted = dayLimits.TryGetValue(userId, out var day) && day.IsExhausted(resolution);
                return new ExeVerdict(resolution.Category, exhausted, _blockEnforcer.IsBlockedProgram(resolution),
                    CategoryBreaks.IsRunning(userId, resolution.Category));
            }

            var plan = SuspensionPlanner.Plan(new PlannerInput(
                processes,
                restrictedSessions,
                VerdictFor,
                (userId, path) => _foregroundHistory.WasForeground(userId, today, path),
                records,
                SessionTracker.GetAgentExecutablePath(),
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                _blockEnforcer.ProtectedPrograms.TrustedWebView2,
                held,
                p => pendingClose.Contains((p.Pid, p.StartTimeUtc)),
                _blockEnforcer.ProtectedPrograms,
                guarded));

            foreach (var record in plan.ToDrop)
            {
                if (_health.TryWrite(() => SuspensionRepository.Delete(record.Pid, record.StartTimeUtc), "drop of a suspension record", _logger))
                    _logger.Information("Dropped stale suspension record {Pid} ({Exe})", record.Pid, record.ExePath);
            }

            foreach (var record in plan.ToRelabel)
            {
                if (_health.TryWrite(() => SuspensionRepository.UpdateReason(record.Pid, record.StartTimeUtc, record.Reason, record.Category),
                        "new reason of a suspension record", _logger))
                    _logger.Information("Suspension of {Exe} (pid {Pid}) now has the reason {Reason}", record.ExePath, record.Pid, record.Reason);
            }

            foreach (var record in plan.ToResume)
                ResumeRecord(record, record.Reason switch
                {
                    SuspensionReason.Blocked => "block removed",
                    SuspensionReason.CategoryBreak => "Category Break ended",
                    _ => "time available again",
                });

            // A recorded process that is suspended now, outside a hold and a guard, and whose reason still applies (not
            // resumed or dropped by this plan): the check watches it with its CPU time now, or counts a Child Resume if
            // its CPU time grew since the last baseline (lock-after-repeated-resume D2, D10, D11). This also covers the
            // first tick after a service start.
            var leaving = plan.ToResume.Concat(plan.ToDrop).Select(r => (r.Pid, r.StartTimeUtc)).ToHashSet();
            var seenSuspended = new List<ResumedProcess>();
            foreach (var record in records)
            {
                var key = (record.Pid, record.StartTimeUtc);
                if (suspendedNow.TryGetValue(key, out var suspended) && !held.Contains(record.SessionId) && !guarded.Contains(key)
                    && !leaving.Contains(key))
                    seenSuspended.Add(new ResumedProcess(record.Pid, record.StartTimeUtc, record.UserId, record.ExePath, suspended.CpuTime));
            }

            CheckResumeLocks(plan, seenSuspended, today, users, restrictedSessions, VerdictFor, resumeLockSessions);

            // Two phases: the agent minimizes the windows of a pending process, and the next steps suspend it.
            var step = _pending.Step(plan.ToSuspend, nowUtc);
            foreach (var action in step.Started)
            {
                _logger.Information("Pending suspension of {Exe} (pid {Pid}, {Category}, {Reason}){Again}: suspend in {Delay} s",
                    action.ExePath, action.Process.Pid, action.Category, action.Reason, action.IsRecorded ? " again" : "",
                    PendingSuspensions.Delay.TotalSeconds);
                // A new start or a new Foreground Window during a Category Break: the message with its end, before the
                // suspension, at most one time in 60 seconds per user and category (design D6).
                if (action.Reason == SuspensionReason.CategoryBreak && !action.IsRecorded)
                    CategoryBreaks.SendRunningMessage(action.Process.SessionId, action.UserId, action.Category);
            }

            foreach (var action in step.Ready)
                Suspend(action, users, dayLimits, config.Resolver);

            PublishAndSchedule();
        }

        foreach (var (sessionId, userId) in resumeLockSessions)
            LockForResumeLock(sessionId, userId);
    }

    /// <summary>
    /// Gives the stored Foreground Window exes of today to the Foreground history, one time after the start of the
    /// service and one time on each new day, and deletes the rows of the older days (#133). So a game that was in front
    /// before a service restart is a suspend candidate again. A failed read or delete never stops the tick: it logs the
    /// first failure of the day and tries again at the next tick. Call it with the lock (a test calls it alone).
    /// </summary>
    internal void RestoreForegroundHistory(DateOnly today)
    {
        if (_foregroundRestoredDay == today)
            return;
        try
        {
            var restored = 0;
            foreach (var (userId, paths) in ForegroundHistoryRepository.GetDay(today))
                restored += _foregroundHistory.Restore(userId, today, paths);
            var deleted = ForegroundHistoryRepository.DeleteOlderDays(today);
            _foregroundRestoredDay = today;
            _logger.Information("Foreground history of {Day}: {Restored} stored exe paths restored, {Deleted} rows of older days deleted",
                today, restored, deleted);
        }
        catch (Exception ex)
        {
            if (_foregroundFailureLoggedDay != today)
                _logger.Error(ex, "Could not read the stored Foreground history of {Day}; the next tick tries again", today);
            _foregroundFailureLoggedDay = today;
        }
    }

    /// <summary>
    /// Restores the stored Resume Locks one time after the start of the service (lock-after-repeated-resume D6). The next
    /// <c>Release</c> of this tick ends a lock whose reason ended. A failed read never stops the tick: it logs the first
    /// failure and tries again at the next tick. Call it with the lock.
    /// </summary>
    private void RestoreResumeLocks()
    {
        if (_resumeLocksRestored)
            return;
        List<ResumeLockState> stored;
        try
        {
            stored = ResumeLockRepository.GetAll();
        }
        catch (Exception ex)
        {
            if (!_resumeLockReadFailureLogged)
                _logger.Error(ex, "Could not read the stored Resume Locks; the next tick tries again");
            _resumeLockReadFailureLogged = true;
            return;
        }

        _resumeLocksRestored = true;
        foreach (var state in stored)
        {
            if (_resumes.Restore(state))
                _logger.Warning("Resume Lock of user {UserId} restored after a restart: {Exes} (day {Day}, Bonus Minutes at start {Bonus})",
                    state.UserId, string.Join(", ", state.ExePaths.Select(WindowsPath.GetFileName)), state.Day, state.BonusAtStart);
        }
    }

    /// <summary>Stores the Resume Lock of the user, or deletes the stored lock if none runs. Call it with the lock.</summary>
    private void StoreResumeLock(int userId)
    {
        var state = _resumes.LockState(userId);
        if (state is null)
            _health.TryWrite(() => ResumeLockRepository.Delete(userId), "delete of a Resume Lock", _logger);
        else
            _health.TryWrite(() => ResumeLockRepository.Save(state), "write of a Resume Lock", _logger);
    }

    /// <summary>
    /// Ends the Resume Locks whose reason ended, counts the Child Resumes of this tick, writes the event and sends the
    /// alert for each new Resume Lock, and collects the unlocked sessions of each user with a Resume Lock. Call it with the
    /// lock, after the plan.
    /// </summary>
    private void CheckResumeLocks(SuspensionPlan plan, IReadOnlyList<ResumedProcess> seenSuspended, DateOnly today,
        IReadOnlyDictionary<int, User> users, IReadOnlyDictionary<int, int> restrictedSessions, Func<int, string, ExeVerdict> verdict,
        List<(int SessionId, int UserId)> lockSessions)
    {
        static int Bonus(int userId, DateOnly day) => UsageRepository.GetUsage(userId, day)?.BonusMinutes ?? 0;
        string Name(int userId) => users.TryGetValue(userId, out var u) ? u.Username : UserRepository.GetById(userId)?.Username ?? userId.ToString();

        // A resumed exe keeps the lock due while it has no time left, is still a Blocked Program, or is still in a Category
        // Break. A user without a session has no limits in this tick: keep the lock; the next day or Bonus Minutes still end it.
        var ended = _resumes.Release(today, userId => Bonus(userId, today), (userId, path) =>
        {
            if (!restrictedSessions.Values.Contains(userId))
                return true;
            var v = verdict(userId, path);
            return v.HasLimitOrBreak
                   || (v.Category != AppCategory.System && v.IsBlocked && !_blockEnforcer.ProtectedPrograms.IsProtected(path));
        });
        foreach (var end in ended)
        {
            _logger.Information("Resume Lock of {Username} ended: {Reason}", Name(end.UserId), end.Reason);
            StoreResumeLock(end.UserId);
        }

        var resumed = plan.ToSuspend.Where(a => a.IsRecorded)
            .Select(a => new ResumedProcess(a.Process.Pid, a.Process.StartTimeUtc, a.UserId, a.ExePath, a.Process.CpuTime));
        var check = _resumes.Check(resumed, seenSuspended, SessionLocker.MonotonicNow(), today, userId => Bonus(userId, today));
        // The thread check sees these processes running, but they used less than 50 ms of CPU time: no Child Resume (D10).
        foreach (var u in check.Unproven)
            _logger.Information("No Child Resume: {Exe} (pid {Pid}) of {Username} looks resumed, but {Evidence} (CPU time +{Growth} ms, at least {Min} ms needed); suspended again",
                WindowsPath.GetFileName(u.Process.ExePath), u.Process.Pid, Name(u.Process.UserId), u.Evidence,
                u.CpuGrowth is { } g ? Math.Round(g.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture) : "?",
                ChildResumeEvidence.MinCpuGrowth.TotalMilliseconds);
        foreach (var userId in check.Counted)
        {
            var started = check.Started.Any(s => s.UserId == userId);
            _logger.Warning("Child Resume of {Username}: a paused program runs again ({State})", Name(userId),
                started ? $"{ResumeLocks.Threshold} of {ResumeLocks.Threshold} in {ResumeLocks.Window.TotalMinutes} min: Resume Lock starts"
                : _resumes.IsLocked(userId) ? "during the Resume Lock"
                : $"{_resumes.ChildResumes(userId)} of {ResumeLocks.Threshold} in {ResumeLocks.Window.TotalMinutes} min");
        }

        // A new exe of a running lock is stored too: without it, a restart can end the lock early by "no reason left".
        foreach (var userId in check.Extended)
            StoreResumeLock(userId);

        // The texts of each running lock: the end of a Category Break if it is the only reason, else the rest of the day.
        var lockedUsers = _resumes.LockedUsers;
        foreach (var userId in _resumeLockBreakEnds.Keys.Except(lockedUsers))
            _resumeLockBreakEnds.TryRemove(userId, out _);
        foreach (var userId in lockedUsers)
            _resumeLockBreakEnds[userId] = ResumeLockBreakEndOf(userId, verdict);

        foreach (var start in check.Started)
        {
            StoreResumeLock(start.UserId);
            var username = Name(start.UserId);
            var exes = string.Join(", ", start.ExePaths.Select(WindowsPath.GetFileName));
            _logger.Warning("Resume Lock of {Username} started: {Exes} resumed again and again. The sessions lock until the next day, Bonus Minutes, or no reason left",
                username, exes);
            var sid = users.TryGetValue(start.UserId, out var user) ? user.Sid : UserRepository.GetById(start.UserId)?.Sid;
            if (sid is not null)
                _health.TryWrite(() => EventRepository.LogEvent(sid, EventType.SECURITY_ALERT,
                    $"Paused programs resumed again and again ({exes}): session locked (Resume Lock)"), "security alert event", _logger);
            if (_sentToday.Add($"resumelock:{start.UserId}"))
                SendParentAlert(ResumeLockTexts.ParentAlert(username, Environment.MachineName, exes,
                    _resumeLockBreakEnds.GetValueOrDefault(start.UserId), ControlTime.Zone));
        }

        foreach (var (sessionId, userId) in restrictedSessions)
        {
            if (_resumes.IsLocked(userId)
                && _sessionTracker.ActiveSessions.TryGetValue(sessionId, out var session) && !session.IsLocked)
                lockSessions.Add((sessionId, userId));
        }
    }

    /// <summary>
    /// The Category Break that ends the Resume Lock of the user, or null if the lock stays for the rest of the day
    /// (change category-break-messages, design D4). It uses the same reasons as the end check of the lock: no time left,
    /// a Blocked Program that is not protected, or a Category Break. Call it with the lock.
    /// </summary>
    private ResumeLockBreakEnd? ResumeLockBreakEndOf(int userId, Func<int, string, ExeVerdict> verdict)
    {
        var breaks = CategoryBreaks.RunningBreaks(userId);
        return ResumeLockTexts.BreakEnd(_resumes.LockedExes(userId).Select(path =>
        {
            var v = verdict(userId, path);
            if (v.Category == AppCategory.System)
                return new ResumeLockExeReason(false, null, null);
            var blocked = v.IsBlocked && !_blockEnforcer.ProtectedPrograms.IsProtected(path);
            var running = v.IsInBreak ? breaks.Where(b => b.Category == v.Category).Select(b => (DateTime?)b.EndsUtc).FirstOrDefault() : null;
            return new ResumeLockExeReason(v.IsExhausted || blocked, running is null ? null : v.Category, running);
        }));
    }

    /// <summary>
    /// Locks a session of a Resume Lock: first the message (at most one shown message in 10 seconds per session), then the
    /// Enforced Workstation Lock. During a Lock Deferral it sends no message and does not lock; the lock is owed, and the
    /// tick at the end of the deferral locks again if the Resume Lock still runs. While another tick sends the message
    /// to the session, it does nothing: that tick locks after its message (issue #115). It never closes a program. Call
    /// it without the lock: the message waits up to some seconds outside the gate. The lock itself runs in the gate,
    /// after a new check that the service did not stop and that the Resume Lock of the user still runs (for example,
    /// Bonus Minutes ended it).
    /// </summary>
    private void LockForResumeLock(int sessionId, int userId)
    {
        const string reason = "Resume Lock";
        if (_stopped || !_resumes.IsLocked(userId) || _locker.ShouldDefer(sessionId, reason))
            return;

        var start = _resumeLockMessages.TryStart(sessionId, DateTime.UtcNow);
        if (start == LockMessageStart.Busy)
            return;

        DateTime? shownAtUtc = null;
        try
        {
            if (start == LockMessageStart.Message)
                shownAtUtc = SendResumeLockMessage(sessionId, userId);

            lock (_gate)
            {
                if (_stopped || !_resumes.IsLocked(userId))
                {
                    _logger.Information("Session {SessionId} not locked: the Resume Lock ended before the lock", sessionId);
                    return;
                }
                if (_locker.Lock(sessionId, reason))
                {
                    _sessionTracker.OnSessionLock(sessionId, $"{reason} - workstation locked");
                    _logger.Information("Session {SessionId} locked: {Reason}", sessionId, reason);
                }
            }
        }
        finally
        {
            _resumeLockMessages.Finish(sessionId, shownAtUtc);
        }
    }

    /// <summary>
    /// Sends the message of a Resume Lock and waits until the child closes it or its timeout ends. A message that closes
    /// at once did not show (right after an unlock, the switch from the Winlogon desktop closes it), so it is sent again
    /// as <see cref="LockMessageRetry"/> decides (issue #115). Returns the start of the message that showed, or null.
    /// </summary>
    private DateTime? SendResumeLockMessage(int sessionId, int userId)
    {
        var (title, body) = ResumeLockTexts.ChildMessage(SettingsRepository.GetLanguagePreset(),
            _resumeLockBreakEnds.GetValueOrDefault(userId), ControlTime.Zone);
        var timeout = TimeSpan.FromSeconds(ResumeLockMessageSeconds);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var attempt = 1; ; attempt++)
        {
            var startedUtc = DateTime.UtcNow;
            var result = NotificationManager.Send(sessionId, title, body,
                isWarning: true, timeoutSeconds: ResumeLockMessageSeconds, wait: true);
            if (LockMessageRetry.WasShown(result))
            {
                _logger.Information("Message of the Resume Lock shown in session {SessionId} (try {Attempt}, {Ms} ms)",
                    sessionId, attempt, Math.Round(result.Elapsed.TotalMilliseconds));
                return startedUtc;
            }

            var delay = LockMessageRetry.NextDelay(result, attempt, watch.Elapsed, timeout);
            if (delay is null)
            {
                _logger.Warning("Message of the Resume Lock not shown in session {SessionId} after {Attempts} tries (last try: sent {Sent}, response {Response}, error {Error}, {Ms} ms); locking without it",
                    sessionId, attempt, result.Sent, result.Response, result.Win32Error, Math.Round(result.Elapsed.TotalMilliseconds));
                return null;
            }
            _logger.Information("Message of the Resume Lock not shown in session {SessionId} (try {Attempt}: sent {Sent}, response {Response}, error {Error}, {Ms} ms); sending it again in {Delay} ms",
                sessionId, attempt, result.Sent, result.Response, result.Win32Error, Math.Round(result.Elapsed.TotalMilliseconds), delay.Value.TotalMilliseconds);
            Thread.Sleep(delay.Value);
            if (_stopped || !_resumes.IsLocked(userId))
                return null;
        }
    }

    /// <summary>
    /// A session-end request of the Session Agent arrives. The agent resumed the Suspended Apps of the session already, so
    /// a check before <see cref="ResumeSessionForEnd"/> gets the gate must not count them as a Child Resume
    /// (lock-after-repeated-resume D12). It unwatches each recorded process of the session under the small lock of
    /// <see cref="ResumeLocks"/>, without the gate. A failed read never stops the request: it only logs.
    /// </summary>
    public void UnwatchSessionForEnd(int sessionId)
    {
        try
        {
            foreach (var record in SuspensionRepository.GetAll().Where(r => r.SessionId == sessionId))
                _resumes.MarkResumedByService(record.Pid, record.StartTimeUtc);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Could not read the suspension records of session {SessionId} at a session-end request", sessionId);
        }
    }

    /// <summary>
    /// The Pending Suspensions of the user (pid and start time). The Session Agent minimizes their windows.
    /// It reads a copy, so it does not wait for a tick.
    /// </summary>
    public IReadOnlyList<(int Pid, DateTime StartTimeUtc)> GetPendingApps(int userId) =>
        _pendingSnapshot.Where(a => a.UserId == userId).Select(a => (a.Process.Pid, a.Process.StartTimeUtc)).ToList();

    /// <summary>
    /// The session ends (sign-out, restart, shutdown or Forced Logoff). Starts a Session End Hold if the rate limit permits it,
    /// and then resumes every recorded process of the session. The records stay: after a completed sign-out the planner
    /// drops them, and if the session goes on, the processes are suspended again after the hold.
    /// A <paramref name="trusted"/> request (Forced Logoff from the admin page) is never refused.
    /// </summary>
    public HoldRequestResult ResumeSessionForEnd(int sessionId, User user, bool trusted, string reason)
    {
        lock (_gate)
        {
            if (_stopped)
                return HoldRequestResult.Refused;

            var result = _holds.Request(sessionId, user.Id, DateTime.UtcNow, trusted);

            // The service, or after a refused hold the Session Agent, resumes these processes for the end of the session.
            // A run of them again is no Child Resume until the service suspends them again (lock-after-repeated-resume D2).
            foreach (var record in SuspensionRepository.GetAll().Where(r => r.SessionId == sessionId))
                _resumes.MarkResumedByService(record.Pid, record.StartTimeUtc);
            switch (result)
            {
                case HoldRequestResult.Refused:
                    _logger.Warning("Session end hold refused for {Username} (session {SessionId}, {Reason}): an unconfirmed hold in the last {Minutes} min",
                        user.Username, sessionId, reason, SessionEndHolds.UnconfirmedWindow.TotalMinutes);
                    // A failed write must not stop the Session End Guard (storage-failure).
                    _health.TryWrite(() => EventRepository.LogEvent(user.Sid, EventType.SECURITY_ALERT,
                        $"Session end request refused ({reason}): an earlier sign-out did not complete"),
                        "security alert event", _logger);
                    StartGuard(sessionId, user);
                    PublishAndSchedule();
                    return result;
                case HoldRequestResult.AlreadyHeld:
                    _logger.Information("Session end request for {Username} (session {SessionId}, {Reason}): the session is already held",
                        user.Username, sessionId, reason);
                    break;
                default:
                    _logger.Information("Session end hold started for {Username} (session {SessionId}, {Reason}, trusted {Trusted}) for {Seconds} s",
                        user.Username, sessionId, reason, trusted, SessionEndHolds.HoldDuration.TotalSeconds);
                    break;
            }

            foreach (var record in SuspensionRepository.GetAll().Where(r => r.SessionId == sessionId))
            {
                var resumed = ProcessControl.Resume(record.Pid, record.StartTimeUtc, out var detail);
                if (resumed is ProcessOpResult.Ok or ProcessOpResult.NotFound)
                    _guards.MarkResumed(record.Pid, record.StartTimeUtc);
                _logger.Information("Resumed {Exe} (pid {Pid}, {Category}) for the session end: {Result} {Detail}",
                    record.ExePath, record.Pid, record.Category, resumed, detail);
            }

            PublishAndSchedule();
            return result;
        }
    }

    /// <summary>
    /// The hold was refused, but the Session Agent resumed the Suspended Apps already. Starts a Session End Guard that
    /// covers each eligible record of the session. A repeated guard (an earlier guard of the user in 15 min ended
    /// without the end of the session) writes an event and alerts the parent once per day. The guard never locks the
    /// session: a lock in the first second of a sign-out makes Windows end a program with unsaved data. Call it with the lock.
    /// </summary>
    private void StartGuard(int sessionId, User user)
    {
        var keys = SuspensionRepository.GetAll().Where(r => r.SessionId == sessionId).Select(r => (r.Pid, r.StartTimeUtc));
        var start = _guards.Start(sessionId, user.Id, keys, DateTime.UtcNow);
        switch (start.Outcome)
        {
            case GuardStartOutcome.AlreadyRunning:
                _logger.Information("Session end guard of {Username} (session {SessionId}) runs already: not extended", user.Username, sessionId);
                return;
            case GuardStartOutcome.NothingToCover:
                _logger.Information("No session end guard for {Username} (session {SessionId}): no process to cover", user.Username, sessionId);
                return;
        }

        var guard = start.Guard!;
        _logger.Information("Session end guard started for {Username} (session {SessionId}) for {Seconds} s, covers pids [{Pids}]{Repeated}",
            user.Username, sessionId, SessionEndGuards.Duration.TotalSeconds, string.Join(", ", guard.Covered.Select(c => c.Pid)),
            guard.Repeated ? ", repeated: an earlier guard in the last 15 min ended without the end of the session" : "");
        if (!guard.Repeated)
            return;

        _health.TryWrite(() => EventRepository.LogEvent(user.Sid, EventType.SECURITY_ALERT,
            "Repeated sign-out that did not complete: the paused programs ran for about one minute again"),
            "security alert event", _logger);
        if (_sentToday.Add($"guard:{user.Id}"))
            SendParentAlert($"Parental Control: {user.Username} auf {Environment.MachineName} hat immer wieder eine Abmeldung gestartet " +
                            "und nicht beendet. Jedes Mal laufen die pausierten Programme etwa eine Minute, dann pausieren sie wieder.");
    }

    private void OnSessionEnded(int sessionId)
    {
        lock (_gate)
        {
            if (_holds.SessionEnded(sessionId))
                _logger.Information("Session end hold of session {SessionId} confirmed: the session ended", sessionId);
            if (_guards.SessionEnded(sessionId))
                _logger.Information("Session end guard of session {SessionId} ended: the session ended", sessionId);
            PublishAndSchedule();
        }
    }

    private void OnHoldExpired(ExpiredHold hold)
    {
        if (hold.Confirmed)
        {
            _logger.Information("Session end hold of session {SessionId} confirmed: the session does not exist any more", hold.SessionId);
            return;
        }

        var user = UserRepository.GetById(hold.UserId);
        var username = user?.Username ?? hold.UserId.ToString();
        _logger.Warning("Session end hold of {Username} (session {SessionId}) ended without the end of the session; alert {Alert}",
            username, hold.SessionId, hold.Alert);
        if (user is not null)
            _health.TryWrite(() => EventRepository.LogEvent(user.Sid, EventType.SECURITY_ALERT,
                "A sign-out did not complete: the paused programs ran for the end of the session and are paused again"),
                "security alert event", _logger);
        if (hold.Alert)
            SendParentAlert($"Parental Control: Eine Abmeldung von {username} auf {Environment.MachineName} ist nicht fertig geworden. " +
                            "Die pausierten Programme liefen etwa eine Minute und sind wieder pausiert.");
    }

    /// <summary>Publishes the Pending Suspensions for the status route and sets the follow-up timer. Call it with the lock.</summary>
    private void PublishAndSchedule()
    {
        _pendingSnapshot = _pending.Pending;

        var next = _pending.NextDueUtc;
        if (_holds.NextEndUtc is { } holdEnd && (next is null || holdEnd < next))
            next = holdEnd;
        if (_guards.NextEndUtc is { } guardEnd && (next is null || guardEnd < next))
            next = guardEnd;

        if (_stopped || next is null)
        {
            _followUp.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }

        var delay = next.Value - DateTime.UtcNow;
        if (delay < TimeSpan.Zero)
            delay = TimeSpan.Zero;
        _followUp.Change(delay + FollowUpMargin, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Stops the block enforcer, resumes every recorded process (also a blocked one) and stops further suspensions.
    /// The service calls it when it stops.
    /// </summary>
    public void ResumeAll()
    {
        _blockEnforcer.Stop();
        lock (_gate)
        {
            _stopped = true;
            _pending.Clear();
            PublishAndSchedule();
            foreach (var record in SuspensionRepository.GetAll())
                ResumeRecord(record, "service stop");
        }
    }

    private void ResumeRecord(SuspensionRecord record, string reason)
    {
        var result = ProcessControl.Resume(record.Pid, record.StartTimeUtc, out var detail);
        if (result is ProcessOpResult.Ok or ProcessOpResult.NotFound)
        {
            _guards.MarkResumed(record.Pid, record.StartTimeUtc);
            _resumes.MarkResumedByService(record.Pid, record.StartTimeUtc);
            // A failed delete keeps the record; the next tick resumes the process again (no effect) and tries the delete.
            _health.TryWrite(() => SuspensionRepository.Delete(record.Pid, record.StartTimeUtc), "delete of a suspension record", _logger);
            _logger.Information("Resumed {Exe} (pid {Pid}, {Category}): {Reason} ({Result})",
                record.ExePath, record.Pid, record.Category, reason, result);
        }
        else
        {
            // Keep the record: the next tick tries again.
            _logger.Warning("Could not resume {Exe} (pid {Pid}): {Result} {Detail}", record.ExePath, record.Pid, result, detail);
        }
    }

    private void Suspend(SuspendAction action, IReadOnlyDictionary<int, User> users,
        IReadOnlyDictionary<int, DayLimits> dayLimits, CategoryResolver resolver)
    {
        var p = action.Process;
        var record = new SuspensionRecord(p.Pid, p.StartTimeUtc, p.SessionId, action.UserId, action.Category, action.ExePath, action.Reason);

        // Record before the suspension: a crash between the two then leaves no suspended process without a record.
        // No suspension without a record (storage-failure): a failed write does not suspend this process, and the tick
        // counts as failed. The session locks in its place (harden-storage-lockdown, D4). The operation label keeps the
        // path of the exe out of event 1015 and the alert (D2).
        if (!action.IsRecorded &&
            !_health.TryWrite(() => SuspensionRepository.Insert(record), $"suspension record of {action.ExePath}", _logger, "suspension record"))
        {
            var owner = users.GetValueOrDefault(action.UserId);
            try
            {
                Fallback(action, owner, owner?.Username ?? action.UserId.ToString(), "the suspension record could not be stored");
            }
            catch (Exception ex)
            {
                // The lock runs first in Fallback. A failed read of its alert must not stop the other suspensions of the tick.
                _health.ReportFailure("suspension fallback", ex);
                _logger.Error(ex, "Error in the fallback for {Exe} after a failed suspension record", action.ExePath);
            }
            return;
        }

        ProcessOpResult result;
        string detail;
        TimeSpan? cpuAfter = null;
        if (!string.IsNullOrWhiteSpace(_testSuspendFailExe) &&
            string.Equals(WindowsPath.GetFileName(action.ExePath), _testSuspendFailExe.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            result = ProcessOpResult.AccessDenied;
            detail = $"forced by {TestSuspendFailEnv}";
        }
        else
        {
            result = ProcessControl.Suspend(p.Pid, p.StartTimeUtc, out detail, out cpuAfter);
        }

        var username = users.TryGetValue(action.UserId, out var user) ? user.Username : action.UserId.ToString();
        switch (result)
        {
            case ProcessOpResult.Ok:
                _guards.MarkSuspended(p.Pid, p.StartTimeUtc);
                // The CPU time after the suspension, not the one of the tick: the process ran during its Pending Suspension.
                _resumes.MarkSuspended(p.Pid, p.StartTimeUtc, cpuAfter);
                _logger.Information("Suspended {Exe} (pid {Pid}, {Category}, {Reason}) of {Username}{Again}",
                    action.ExePath, p.Pid, action.Category, action.Reason, username, action.IsRecorded ? " again" : "");
                if (action.Reason == SuspensionReason.Blocked)
                {
                    if (!action.IsRecorded && user is not null)
                        _blockEnforcer.OnBlockedSuspended(p.Pid, action.ExePath, user);
                }
                else if (action.Reason == SuspensionReason.CategoryBreak)
                {
                    // The start message of the Category Break named the category; the end message goes out only after a suspension.
                    CategoryBreaks.MarkSuspended(action.UserId, action.Category);
                }
                else if (!action.IsRecorded && user is not null)
                {
                    // One message per limit and day. An App Limit names the app, a Category Limit names the category.
                    var limit = dayLimits.GetValueOrDefault(action.UserId)?.LimitFor(resolver.Resolve(action.ExePath));
                    var notice = SuspensionNotice.For(action.Category,
                        limit, CategoryNames.For(action.Category, SettingsRepository.GetLanguagePreset()));
                    if (_sentToday.Add($"suspended:{action.UserId}:{notice.Key}"))
                    {
                        var eventText = notice.IsAppLimit
                            ? $"{notice.Name} App Limit reached ({action.Category}): programs paused"
                            : $"{action.Category} limit reached: programs paused";
                        _health.TryWrite(() => EventRepository.LogEvent(user.Sid, EventType.LIMIT_REACHED, eventText),
                            "category limit event", _logger);
                        SendToUser(action.UserId, SettingsRepository.GetMessage(SettingsRepository.KeyMsgCategorySuspended,
                            new Dictionary<string, string> { ["name"] = notice.Name, ["category"] = notice.CategoryName }));
                    }
                }
                break;

            case ProcessOpResult.NotFound:
                if (!action.IsRecorded)
                    _health.TryWrite(() => SuspensionRepository.Delete(record.Pid, record.StartTimeUtc), "delete of a suspension record", _logger);
                break;

            default:
                if (!action.IsRecorded)
                    _health.TryWrite(() => SuspensionRepository.Delete(record.Pid, record.StartTimeUtc), "delete of a suspension record", _logger);
                Fallback(action, user, username, $"{result} {detail}");
                break;
        }
    }

    /// <summary>
    /// The suspension failed: lock the session and tell the parent (one alert per exe and day). During a Lock Deferral
    /// (the session ends) it neither locks nor alerts: the tick at the end of the deferral tries the suspension again.
    /// </summary>
    private void Fallback(SuspendAction action, User? user, string username, string reason)
    {
        var sessionId = action.Process.SessionId;
        var alreadyLocked = _sessionTracker.ActiveSessions.TryGetValue(sessionId, out var session) && session.IsLocked;
        var lockReason = $"{action.Category} program cannot be paused";

        // Check the deferral before the alert: the alert says "locked", and its daily marker would hide the alert of the
        // real lock later.
        if (!alreadyLocked && _locker.ShouldDefer(sessionId, lockReason))
        {
            _logger.Warning("Could not suspend {Exe} (pid {Pid}) of {Username}: {Reason}. The lock of session {SessionId} is deferred",
                action.ExePath, action.Process.Pid, username, reason, sessionId);
            return;
        }

        _logger.Warning("Could not suspend {Exe} (pid {Pid}) of {Username}: {Reason}. Locking session {SessionId}",
            action.ExePath, action.Process.Pid, username, reason, sessionId);

        // The lock first, then the writes (storage-failure). A sign-out that starts between the check above and this
        // call still defers the lock: then no alert either, and the next tick tries the suspension again.
        if (!alreadyLocked)
        {
            if (!_locker.Lock(sessionId, lockReason))
                return;
            _sessionTracker.OnSessionLock(sessionId, $"{lockReason} - workstation locked");
        }

        // No message during the break while its fallback lock runs: the next lock would keep it for a later unlock
        // (change category-break-messages, design D2).
        if (action.Reason == SuspensionReason.CategoryBreak)
            CategoryBreaks.MarkFallbackLock(action.UserId, action.Category);

        if (_sentToday.Add($"alert:{action.UserId}:{action.ExePath}"))
        {
            if (user is not null)
                _health.TryWrite(() => EventRepository.LogEvent(user.Sid, EventType.SECURITY_ALERT, $"Cannot pause {WindowsPath.GetFileName(action.ExePath)} ({action.Category}): session locked"),
                    "security alert event", _logger);
            SendParentAlert($"Parental Control: {WindowsPath.GetFileName(action.ExePath)} ({CategoryNames.For(action.Category, LanguagePreset.De)}) " +
                            $"von {username} auf {Environment.MachineName} lässt sich nicht pausieren. Die Sitzung ist gesperrt.\nPfad: {action.ExePath}\nGrund: {reason}");
        }
    }

    /// <summary>
    /// The resolved exes of the processes that run in the sessions of each Restricted User, from the process list
    /// of the service. An App Limit warning needs a running process of its app.
    /// </summary>
    private static Dictionary<int, List<CategoryResolution>> RunningExes(
        IReadOnlyList<SessionProcess> processes, IReadOnlyDictionary<int, int> restrictedSessions, CategoryResolver resolver)
    {
        var running = new Dictionary<int, List<CategoryResolution>>();
        foreach (var process in processes)
        {
            if (process.ExePath is null || !restrictedSessions.TryGetValue(process.SessionId, out var userId))
                continue;
            if (!running.TryGetValue(userId, out var list))
                running[userId] = list = [];
            list.Add(resolver.Resolve(process.ExePath));
        }
        return running;
    }

    private void SendWarnings(IReadOnlyDictionary<int, User> users, IReadOnlyDictionary<int, DayLimits> dayLimits,
        IReadOnlyDictionary<int, List<CategoryResolution>> runningExes)
    {
        foreach (var (userId, day) in dayLimits)
        {
            foreach (var status in day.DueWarnings(runningExes.GetValueOrDefault(userId) ?? []))
            {
                if (!_sentToday.Add($"warn:{userId}:{status.Key}:{status.DueWarning}"))
                    continue;

                // A category message names the category in the language of the preset. An App Limit names the app.
                var categoryName = CategoryNames.For(status.Category, SettingsRepository.GetLanguagePreset());
                var name = status.Rule?.DisplayName ?? categoryName;
                var message = SettingsRepository.GetMessage(SettingsRepository.KeyMsgCategoryWarn, new Dictionary<string, string>
                {
                    ["name"] = name,
                    ["category"] = categoryName,
                    ["minutes"] = status.RemainingMinutes.ToString(),
                });
                var sent = SendToUser(userId, message);
                if (sent == 0)
                {
                    // All sessions of the user are locked. Try again at the next tick (also the tick after an unlock).
                    _sentToday.Remove($"warn:{userId}:{status.Key}:{status.DueWarning}");
                    continue;
                }
                _logger.Information("Category warning {Key} ({Remaining} min left) to {Username}: sent to {Sessions} session(s)",
                    status.Key, status.RemainingMinutes, users[userId].Username, sent);
            }
        }
    }

    /// <summary>
    /// Decides the block of each process of a restricted session that has no suspension record, and closes each
    /// Blocked Start through the block enforcer. Returns the Blocked Starts, so that the planner skips them.
    /// </summary>
    private HashSet<(int Pid, DateTime Start)> CloseBlockedStarts(IReadOnlyList<SessionProcess> processes,
        IReadOnlyDictionary<int, int> restrictedSessions, IReadOnlyDictionary<int, User> users,
        IReadOnlyList<SuspensionRecord> records, CategoryConfigCache.Snapshot config)
    {
        var pending = new HashSet<(int Pid, DateTime Start)>();
        var recorded = records.Select(r => (r.Pid, r.StartTimeUtc)).ToHashSet();
        foreach (var process in processes)
        {
            if (process.ExePath is null || recorded.Contains((process.Pid, process.StartTimeUtc)))
                continue;
            if (!restrictedSessions.TryGetValue(process.SessionId, out var userId) || !users.TryGetValue(userId, out var user))
                continue;
            if (_blockEnforcer.Decide(process, isRestrictedSession: true, config) != BlockDecision.Close)
                continue;

            pending.Add((process.Pid, process.StartTimeUtc));
            _blockEnforcer.Close(process.Pid, process.StartTimeUtc, process.ExePath, user);
        }
        return pending;
    }

    /// <summary>True if the user has a session that is not locked, so that a session message can show.</summary>
    internal bool HasUnlockedSession(int userId)
    {
        foreach (var (_, session) in _sessionTracker.ActiveSessions)
        {
            if (!session.IsLocked && UserRepository.GetBySid(session.UserSid)?.Id == userId)
                return true;
        }
        return false;
    }

    /// <summary>Sends a session message to each unlocked session of the user. Returns the number of sessions.</summary>
    internal int SendToUser(int userId, string message)
    {
        var count = 0;
        foreach (var (sessionId, session) in _sessionTracker.ActiveSessions)
        {
            if (session.IsLocked)
                continue;
            var user = UserRepository.GetBySid(session.UserSid);
            if (user?.Id != userId)
                continue;
            NotificationManager.SendMessage(sessionId, MessageTitle, message, isWarning: true, timeoutSeconds: 30);
            count++;
        }
        return count;
    }

    internal void SendParentAlert(string text)
    {
        // Server Mode (server-telegram, design D6): a text alert in memory for the server, which sends it without markup.
        if (ServerMode.IsServerMode)
        {
            ParentalControl.Core.ServerSync.ServerAlertQueue.PostText(text);
            return;
        }

        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(chatId))
        {
            _logger.Warning("No Telegram chat configured; alert not sent: {Text}", text);
            return;
        }

        // The alert is sent as Telegram Markdown. Exe names and paths are untrusted text: escape the markup characters.
        var escaped = text.Replace("_", "\\_").Replace("*", "\\*").Replace("`", "\\`").Replace("[", "\\[");
        _ = Task.Run(async () =>
        {
            var ok = await _telegram.SendTextMessageAsync(chatId, escaped);
            _logger.Information("Parent alert to Telegram: {Result}", ok ? "sent" : "failed");
        });
    }
}
