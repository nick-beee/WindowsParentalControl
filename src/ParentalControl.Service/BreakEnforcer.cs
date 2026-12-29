using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Core.Services;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.Notices;

namespace ParentalControl.Service;

/// <summary>
/// Runs the Breaks of the Restricted Users (design D13). It stores the Break Rule and the break state through
/// <see cref="BreakRepository"/>, calls the pure <see cref="BreakPlanner"/> and runs its actions.
/// It does not depend on <see cref="SessionTracker"/>: <see cref="SessionTracker"/> calls it, and the tick gets
/// the tracker as an argument. A Break never closes a program: it locks the session.
/// </summary>
public sealed class BreakEnforcer
{
    private readonly object _gate = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _lastRunningMessage = new();
    private readonly TelegramBotService? _telegram;
    private readonly SessionLocker _locker;
    private readonly Serilog.ILogger _logger;
    private readonly StorageHealth _health = StorageHealth.Shared;

    // The break states that the database did not store (storage-failure). A read goes through this overlay, so a
    // failed write never loses Continuous Use and never ends a running Break. In memory only.
    private readonly Dictionary<int, BreakState> _unsaved = new();

    // The Break Rule of each user at the last step of this process. RecheckStoredRules compares it with the stored rule,
    // to find a rule that another process changed (the first Policy Revision that the Admin app applies at a Pairing).
    private readonly Dictionary<int, BreakRule> _seenRules = new();

    public BreakEnforcer(Serilog.ILogger logger) : this(null, new SessionLocker(logger), logger) { }

    public BreakEnforcer(TelegramBotService? telegram, SessionLocker locker, Serilog.ILogger logger)
    {
        _telegram = telegram;
        _locker = locker;
        _logger = logger;
    }

    /// <summary>Connects Telegram <c>/break</c> and the end button. The chat check is in <see cref="TelegramBotService"/>.</summary>
    public void AttachTelegram()
    {
        TelegramBotService.OnBreakStatusRequested = () => Task.FromResult(GetStatus());
        TelegramBotService.OnEndBreakRequested = (userId, breakStart) =>
        {
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted) return Task.FromResult((ParentEndOutcome.NoBreak, string.Empty));
            return Task.FromResult((EndByParent(user, breakStart), user.Username));
        };
    }

    // --- Parent (Telegram and the admin API) ---

    /// <summary>The Break Rule and the break state of each Restricted User.</summary>
    public IReadOnlyList<BreakStatus> GetStatus()
    {
        var list = new List<BreakStatus>();
        foreach (var user in UserRepository.GetAll().Where(u => u.IsRestricted).OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase))
        {
            var (result, effective) = Apply(user.Id, (r, state, now) => (new BreakResult(state, Array.Empty<BreakAction>()), r));
            var s = result.State;
            // bedtime-extension, design D5: the admin sees the stored rule and the day off as its own flag.
            var rule = BreakRepository.GetRule(user.Id);
            BreakPace? plan = null;
            try { plan = TodayPlan(user.Id, effective, ControlTime.Current); }
            catch (Exception ex) { _logger.Warning(ex, "Break Plan of {Username} for the web admin failed", user.Username); }
            list.Add(new BreakStatus(user.Id, user.Username, rule, s.ContinuousUseMinutes, s.BreakStartedUtc, s.BreakEndsUtc,
                s.PlannedUseMinutes, plan, IsOffToday(user.Id)));
        }
        return list;
    }

    /// <summary>
    /// The parent ends the running Break. With <paramref name="expectedStartUnixSeconds"/>, only the Break with that start ends.
    /// Continuous Use becomes 0. The session stays locked until the child unlocks it.
    /// </summary>
    public ParentEndOutcome EndByParent(User user, long? expectedStartUnixSeconds = null)
    {
        var (result, outcome) = Apply(user.Id, (rule, state, now) => BreakPlanner.EndByParent(rule, state, now, expectedStartUnixSeconds));
        Run(user, result);
        _logger.Information("End of the Break of {Username} by the parent: {Outcome}", user.Username, outcome);
        return outcome;
    }

    /// <summary>Stores a new Break Rule and applies design D11 to the state. The caller checks the range.</summary>
    public void ChangeRule(User user, BreakRule newRule)
    {
        var result = Apply(user.Id, (oldRule, state, now) =>
        {
            BreakRepository.SetRule(user.Id, newRule);
            return BreakPlanner.ChangeRule(oldRule, Effective(user.Id, newRule), state, now);
        });
        lock (_gate)
            _seenRules[user.Id] = newRule;
        Run(user, result);
        _logger.Information("Break Rule of {Username} changed to {Rule}", user.Username, newRule);
    }

    /// <summary>
    /// The break rule path for a rule that the apply of a Policy Revision already stored (central-policy-server, design
    /// D8): the same step as <see cref="ChangeRule"/> without the write of the rule. The stored rule is the new rule;
    /// <paramref name="oldRule"/> is the rule before the apply. A running Break continues, as with a local change.
    /// </summary>
    public void ApplyStoredRuleChange(User user, BreakRule oldRule)
    {
        BreakRule? stored = null;
        var result = Apply(user.Id, (newRule, state, now) =>
        {
            stored = newRule;
            return BreakPlanner.ChangeRule(oldRule, newRule, state, now);
        });
        Run(user, result);
        _logger.Information("Break Rule of {Username} changed by a Policy Revision from {Old} to {Rule}", user.Username, oldRule, stored);
    }

    /// <summary>
    /// The break rule path for the rules that another process stored (central-policy-server: the Admin app applies the
    /// first Policy Revision of a Pairing in its own process). For each Restricted User whose stored rule differs from the
    /// rule of the last step of this process, it runs <see cref="ApplyStoredRuleChange"/> with that rule as the old rule.
    /// A user without an earlier step has no known old rule; its next step reads the stored rule. Returns the number of
    /// users with a changed rule.
    /// </summary>
    public int RecheckStoredRules()
    {
        var changed = 0;
        foreach (var user in UserRepository.GetAll().Where(u => u.IsRestricted))
        {
            BreakRule? seen;
            lock (_gate)
                seen = _seenRules.TryGetValue(user.Id, out var rule) ? rule : null;
            if (seen is null || seen == BreakRepository.GetRule(user.Id))
                continue;
            ApplyStoredRuleChange(user, seen);
            changed++;
        }
        return changed;
    }

    // --- Count and Rest (called by SessionTracker) ---

    /// <summary>Adds the elapsed minutes that the service also added to the Allowance Time.</summary>
    public void OnMinutesCounted(User user, int minutes)
    {
        if (!user.IsRestricted || minutes <= 0) return;
        Run(user, Apply(user.Id, (rule, state, now) => BreakPlanner.CountMinutes(rule, state, now, minutes)));
    }

    /// <summary>A Rest starts: a session of the user that the service tracked as unlocked locks, signs out or sleeps.</summary>
    public void OnRestStart(User user)
    {
        if (!user.IsRestricted) return;
        Run(user, Apply(user.Id, BreakPlanner.RestStart));
    }

    /// <summary>A Rest ends: an accepted unlock, a sign-in or a wake.</summary>
    public void OnRestEnd(User user)
    {
        if (!user.IsRestricted) return;
        Run(user, Apply(user.Id, BreakPlanner.RestEnd));
    }

    /// <summary>The service starts. <paramref name="hasUnlockedSession"/>: a session of the user shows as unlocked.</summary>
    public void OnServiceStart(User user, bool hasUnlockedSession)
    {
        if (!user.IsRestricted) return;
        var bootUtc = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
        Run(user, Apply(user.Id, (rule, state, now) => BreakPlanner.ServiceStart(rule, state, now, hasUnlockedSession, bootUtc)));
        _logger.Information("Break state of {Username} at the service start: {State} (unlocked session: {Unlocked}, boot {Boot:o})",
            user.Username, ReadState(user.Id), hasUnlockedSession, bootUtc);
    }

    /// <summary>The end of the running Break of the user, or null if no Break runs.</summary>
    public DateTime? GetRunningBreakEnd(int userId)
    {
        var state = ReadState(userId);
        return state.IsBreakRunning(DateTime.UtcNow) ? state.BreakEndsUtc : null;
    }

    /// <summary>
    /// The minutes of Continuous Use until the next Break of the user, or null if the Break Rule is off or a Break runs
    /// (category-breaks, design D5: a session Break that comes first stops the Category Break warning and start).
    /// </summary>
    public int? MinutesUntilNextBreak(int userId)
    {
        // A read only: the tick of the Breaks runs first and ends a Break whose end time is past.
        var rule = Effective(userId, BreakRepository.GetRule(userId));
        var state = ReadState(userId);
        if (!rule.Enabled || state.IsBreakRunning(DateTime.UtcNow)) return null;
        // even-break-pacing, design D7: the Break Point of the plan, not N.
        return Math.Max(0, BreakPlanner.BreakPoint(rule, state) - state.ContinuousUseMinutes);
    }

    /// <summary>
    /// The Break Countdown of the status answer (widget-break-countdown, design D3): the seconds until the next Break of
    /// the user, or null if no Break comes today. A read only: it never stores the state or the plan.
    /// </summary>
    /// <param name="secondsSinceCount">The seconds since the last count of the session, as for the remaining time.</param>
    public int? SecondsUntilNextBreak(int userId, int secondsSinceCount)
    {
        var rule = Effective(userId, BreakRepository.GetRule(userId));
        var state = ReadState(userId);
        var inputs = PlanInputs(userId, ControlTime.Current);
        var tick = new BreakTick(
            SessionUnlocked: true,
            OtherLockInThisTick: false,
            MinutesUntilOtherLock: inputs.MinutesUntilOtherLock,
            ScheduleEndUtc: inputs.ScheduleEndUtc,
            MinutesUntilAllowanceEnd: inputs.MinutesUntilAllowanceEnd,
            MinutesUntilWindowCap: inputs.MinutesUntilWindowCap,
            PlanBasis: inputs.PlanBasis,
            Day: inputs.Day,
            BonusMinutes: inputs.BonusMinutes);
        return BreakCountdown.SecondsUntilBreak(rule, state, DateTime.UtcNow, tick, secondsSinceCount);
    }

    // --- Tick (called by UsageMonitorWorker) ---

    /// <summary>
    /// The break check of a tick, for each Restricted User. It runs after the checks of the Allowance Time and the
    /// Schedule Window (design D8): a session that they locked in this tick is locked now, so no Break starts for it.
    /// It also ends a Break at its end time for a user whose session is locked or signed out.
    /// </summary>
    public void Tick(SessionTracker tracker)
    {
        // control-clock: the day, the time of day and the Schedule Window end come from the Control Time Zone.
        var clock = ControlTime.Current;
        foreach (var user in UserRepository.GetAll().Where(u => u.IsRestricted))
        {
            try
            {
                TickUser(tracker, user, clock);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error during the break check of {Username}", user.Username);
            }
        }
    }

    private void TickUser(SessionTracker tracker, User user, Domain.Time.ControlClock clock)
    {
        CheckOffToday(user);
        var unlockedSessions = tracker.ActiveSessions.Values
            .Where(s => s.UserSid == user.Sid && !s.IsLocked)
            .Select(s => s.SessionId)
            .ToList();
        if (unlockedSessions.Count > 0) ShowPendingOffMessage(user);
        var inputs = PlanInputs(user.Id, clock);
        var tick = new BreakTick(
            SessionUnlocked: unlockedSessions.Count > 0,
            OtherLockInThisTick: false,
            MinutesUntilOtherLock: inputs.MinutesUntilOtherLock,
            ScheduleEndUtc: inputs.ScheduleEndUtc,
            MinutesUntilAllowanceEnd: inputs.MinutesUntilAllowanceEnd,
            MinutesUntilWindowCap: inputs.MinutesUntilWindowCap,
            PlanBasis: inputs.PlanBasis,
            Day: inputs.Day,
            BonusMinutes: inputs.BonusMinutes);

        var result = Apply(user.Id, (rule, state, now) => BreakPlanner.Tick(rule, state, now, tick));
        Run(user, result);

        foreach (var action in result.Actions)
        {
            switch (action)
            {
                case SendBreakWarning warning:
                    SendWarning(user, unlockedSessions, warning.MinutesLeft);
                    break;
                case StartBreak start:
                    StartBreakInSessions(tracker, user, unlockedSessions, start);
                    break;
                case LockAgain again:
                    // The unlock event was lost or the re-lock did not work (issue #14): lock within 60 seconds.
                    foreach (var sessionId in unlockedSessions)
                    {
                        _logger.Information("Session {SessionId} ({Username}) shows as unlocked during a Break; locking again",
                            sessionId, user.Username);
                        if (LockForRunningBreak(sessionId, again.EndsUtc))
                            tracker.OnSessionLock(sessionId, "Break running - workstation locked again");
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// The minutes until the Allowance Time or the Schedule Window ends, and today's Schedule Window end in UTC.
    /// Both are null without a schedule. The same rule as in <see cref="UsageMonitorWorker"/>: the day and the Schedule
    /// Window are in the Control Time Zone, and the used time includes the Pending Usage.
    /// </summary>
    internal static (int? MinutesUntilOtherLock, DateTime? ScheduleEndUtc) OtherLockTimes(int userId, Domain.Time.ControlClock clock)
    {
        var inputs = PlanInputs(userId, clock);
        return (inputs.MinutesUntilOtherLock, inputs.ScheduleEndUtc);
    }

    /// <summary>The inputs of a break tick from the limit of today (even-break-pacing, design D2, D3, D4).</summary>
    /// <param name="MinutesUntilAllowanceEnd">The remaining Allowance Time with today's Bonus Minutes; null without a daily
    /// allowance below 1440 minutes.</param>
    /// <param name="MinutesUntilWindowCap">The minutes to the Schedule Window end; null without a schedule or for an end at
    /// 23:59 or later.</param>
    /// <param name="PlanBasis">The day, the allowance without its Bonus Minutes and the window end
    /// (bonus-into-current-block, design D1: a change of the Bonus Minutes alone gives no new plan).</param>
    /// <param name="Day">Today in the Control Time Zone (yyyy-MM-dd).</param>
    /// <param name="BonusMinutes">Today's Bonus Minutes (bonus-into-current-block, design D2).</param>
    internal readonly record struct TickInputs(
        int? MinutesUntilOtherLock,
        DateTime? ScheduleEndUtc,
        int? MinutesUntilAllowanceEnd,
        int? MinutesUntilWindowCap,
        string PlanBasis,
        string Day,
        int BonusMinutes);

    internal static TickInputs PlanInputs(int userId, Domain.Time.ControlClock clock)
    {
        var moment = clock.Read();
        var today = moment.Today;
        var day = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var limit = ScheduleRepository.GetEffectiveLimit(userId, moment.DayOfWeek, today);
        if (limit is null) return new TickInputs(null, null, null, null, $"{day}|-|-", day, 0);

        var usage = UsageRepository.GetUsage(userId, today);
        var bonus = usage?.BonusMinutes ?? 0;
        var used = UsageLedger.Shared.AllowanceUsed(userId, today);
        var remainingDaily = Math.Max(0, limit.DailyMinutes + bonus - used);
        // bonus-into-current-block, design D1: the basis has the allowance without the Bonus Minutes. The planner puts new
        // Bonus Minutes into the current block, so they add no Break and move no Break earlier.
        var allowanceCap = BreakPacing.AllowanceCap(limit.DailyMinutes, 0);
        int? allowanceLeft = allowanceCap is null ? null : remainingDaily;
        var windowCaps = limit.ScheduleEnd < BreakPacing.NoWindowCapEnd;
        var basis = string.Join('|', day,
            allowanceCap?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-",
            windowCaps ? limit.ScheduleEnd.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "-");

        var now = moment.TimeOfDay;
        if (now >= limit.ScheduleEnd) return new TickInputs(0, null, allowanceLeft, windowCaps ? 0 : null, basis, day, bonus);
        var remainingSchedule = (int)(limit.ScheduleEnd.ToTimeSpan() - now.ToTimeSpan()).TotalMinutes;
        var scheduleEndUtc = clock.ToUtc(today, limit.ScheduleEnd);
        return new TickInputs(Math.Min(remainingDaily, remainingSchedule), scheduleEndUtc, allowanceLeft,
            windowCaps ? remainingSchedule : null, basis, day, bonus);
    }

    /// <summary>The Break Plan of the whole day of the user for the web admin (design D8), or null.</summary>
    internal static BreakPace? TodayPlan(int userId, BreakRule rule, Domain.Time.ControlClock clock)
    {
        var moment = clock.Read();
        var limit = ScheduleRepository.GetEffectiveLimit(userId, moment.DayOfWeek, moment.Today);
        if (limit is null) return null;
        var bonus = UsageRepository.GetUsage(userId, moment.Today)?.BonusMinutes ?? 0;
        return BreakPacing.DayPlan(rule.Enabled, rule.UseMinutes, rule.BreakMinutes, limit.DailyMinutes, bonus,
            limit.ScheduleStart, limit.ScheduleEnd);
    }

    private void SendWarning(User user, IReadOnlyList<int> sessions, int minutesLeft)
    {
        var title = SessionTexts.For(SettingsRepository.GetLanguagePreset())["break_title"];
        var message = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBreakWarn, BreakTexts.WarnValues(minutesLeft));
        foreach (var sessionId in sessions)
        {
            // The warning of the last minute stays in the Notice Overlay until the Break (child-overlay-notices, D4).
            var final = NoticeTiming.IsLastMinute(minutesLeft);
            NotificationManager.SendMessage(sessionId, title, message, isWarning: true,
                timeoutSeconds: final ? NoticeTiming.LastMinuteHoldSeconds : 30, final: final);
            _logger.Information("Dispatched the {Minutes}m break warning to {Username} on session {SessionId}",
                minutesLeft, user.Username, sessionId);
        }
    }

    /// <summary>
    /// Starts a Break: the message with the end time, then the Enforced Workstation Lock. The programs stay open.
    /// The state with the Break is already stored, so an unlock during the message is locked again.
    /// </summary>
    private void StartBreakInSessions(SessionTracker tracker, User user, IReadOnlyList<int> sessions, StartBreak start)
    {
        var zone = ControlTime.Zone;
        var endText = BreakTexts.EndText(start.EndsUtc, zone);
        var minutes = BreakPlanner.MinutesLeft(start.StartUtc, start.EndsUtc);
        _logger.Information("Break of {Username} starts: {Minutes} min until {End}", user.Username, minutes, endText);

        if (_telegram is not null && SettingsRepository.IsTelegramNotifyBreakEnabled())
        {
            _ = Task.Run(async () =>
            {
                try { await _telegram.SendBreakStartedNoticeAsync(user.Id, user.Username, start.StartUtc, start.EndsUtc); }
                catch (Exception ex) { _logger.Warning(ex, "Telegram notice of the Break start failed"); }
            });
        }

        var title = SessionTexts.For(SettingsRepository.GetLanguagePreset())["break_title"];
        var message = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBreakStart,
            BreakTexts.StartValues(start.StartUtc, start.EndsUtc, zone));
        foreach (var sessionId in sessions)
        {
            // A Lock Deferral (the session ends): no message and no lock now. The session stays unlocked in the
            // tracker, so the tick at the end of the deferral locks it again (LockAgain) while the Break runs.
            var reason = $"Break until {endText}";
            if (_locker.ShouldDefer(sessionId, reason))
                continue;
            NotificationManager.SendMessage(sessionId, title, message, isWarning: true, timeoutSeconds: 5, wait: true);
            if (_locker.Lock(sessionId, reason))
                tracker.OnSessionLock(sessionId, $"{reason} - workstation locked");
        }

        // The event after the lock: a failed write never stops the lock (storage-failure).
        _health.TryWrite(() => EventRepository.LogEvent(user.Sid, EventType.BREAK_STARTED, $"Until {endText} ({minutes} min)"),
            "break start event", _logger);
    }

    /// <summary>
    /// Locks a session again during a Break: first the message with the end time and the remaining minutes
    /// (at most one time in 10 seconds per session), then the Enforced Workstation Lock. It never signs the child out.
    /// During a Lock Deferral it sends no message and does not lock; then it returns false. The caller updates the lock
    /// state of <see cref="SessionTracker"/> only for true.
    /// </summary>
    public bool LockForRunningBreak(int sessionId, DateTime endsUtc)
    {
        const string reason = "Break running";
        if (_locker.ShouldDefer(sessionId, reason))
            return false;

        var now = DateTime.UtcNow;
        var notify = !_lastRunningMessage.TryGetValue(sessionId, out var last) || now - last > TimeSpan.FromSeconds(10);
        if (notify)
        {
            _lastRunningMessage[sessionId] = now;
            var title = SessionTexts.For(SettingsRepository.GetLanguagePreset())["break_title"];
            var message = SettingsRepository.GetMessage(SettingsRepository.KeyMsgBreakRunning,
                BreakTexts.RunningValues(now, endsUtc, ControlTime.Zone));
            Thread.Sleep(300);
            NotificationManager.SendMessage(sessionId, title, message, isWarning: true, timeoutSeconds: 5, wait: true);
        }

        // A session that is already disconnected stays as it is; the result of the WinAPI call does not matter.
        return _locker.Lock(sessionId, reason);
    }

    // --- Breaks Off Today (change bedtime-extension, design D5, D8) ---

    /// <summary>The last seen day-off state of each user in this process; null before the first look.</summary>
    private readonly Dictionary<int, bool> _seenOffToday = new();

    /// <summary>True if the user has Breaks Off Today on today of the Control Time Zone.</summary>
    public static bool IsOffToday(int userId) =>
        TodayOverrideRepository.GetBreaksOffDate(userId) == ControlTime.Current.Today;

    /// <summary>The rule that applies today: <paramref name="stored"/>, or the same rule off on a day off.</summary>
    private static BreakRule Effective(int userId, BreakRule stored) =>
        stored.Enabled && IsOffToday(userId) ? stored with { Enabled = false } : stored;

    /// <summary>
    /// Applies a change of Breaks Off Today: the start ends a running Break and resets the cycle, the end starts a new
    /// cycle at 0. The first look in this process changes nothing, but it ends a Break that still runs on a day off. The
    /// parent's change (not the day change) shows a message to the child. The stored rule never changes.
    /// </summary>
    public void CheckOffToday(User user)
    {
        if (!user.IsRestricted) return;
        var offDate = TodayOverrideRepository.GetBreaksOffDate(user.Id);
        var off = offDate == ControlTime.Current.Today;
        bool? seen;
        lock (_gate)
        {
            seen = _seenOffToday.TryGetValue(user.Id, out var value) ? value : null;
            _seenOffToday[user.Id] = off;
        }
        if (seen == off) return;
        if (seen is null)
        {
            if (off && GetRunningBreakEnd(user.Id) is not null)
                Run(user, Apply(user.Id, (rule, state, now) => BreakPlanner.ChangeRule(BreakRepository.GetRule(user.Id), rule, state, now)));
            return;
        }

        var stored = BreakRepository.GetRule(user.Id);
        var on = stored with { Enabled = true };
        // A running Break keeps the session locked after its end (hard rule). Windows does not show a session message
        // in a locked session (VM 102 check 6.3), so the message waits for the first tick with an unlocked session.
        var breakWasRunning = off && GetRunningBreakEnd(user.Id) is not null;
        var result = off
            ? Apply(user.Id, (_, state, now) => BreakPlanner.ChangeRule(on, on with { Enabled = false }, state, now))
            : Apply(user.Id, (_, state, now) => BreakPlanner.ChangeRule(on with { Enabled = false }, stored, state, now));
        Run(user, result);
        _logger.Information("Breaks Off Today of {Username}: {State}", user.Username, off ? "off today" : "on again");

        // The parent turned the Breaks off, or on again (the date is cleared). The day change keeps the old date: no message.
        if (off || offDate is null)
        {
            if (breakWasRunning)
            {
                lock (_gate) _pendingOffMessage[user.Id] = ControlTime.Current.Today;
                _logger.Information("Breaks Off Today message to {Username} waits for the unlock", user.Username);
            }
            else
                ShowOffTodayMessage(user, off);
        }
    }

    /// <summary>The day of a Breaks Off Today message that waits for an unlocked session of the user (design D8).</summary>
    private readonly Dictionary<int, DateOnly> _pendingOffMessage = new();

    /// <summary>
    /// Shows a waiting Breaks Off Today message in the first tick with an unlocked session, if the day off still applies.
    /// The tick and not the unlock event sends it: a message at the moment of the unlock did not show on VM 102.
    /// </summary>
    private void ShowPendingOffMessage(User user)
    {
        DateOnly day;
        lock (_gate)
        {
            if (!_pendingOffMessage.Remove(user.Id, out day)) return;
        }
        if (day != ControlTime.Current.Today || !IsOffToday(user.Id)) return;
        ShowOffTodayMessage(user, off: true);
        _logger.Information("Breaks Off Today message to {Username} sent after the unlock", user.Username);
    }

    private void ShowOffTodayMessage(User user, bool off)
    {
        try
        {
            var texts = SessionTexts.For(SettingsRepository.GetLanguagePreset());
            var (title, body) = TodayNotices.BreaksMessage(texts, off);
            TodayNotices.ShowInSessions(user.Sid, title, body);
        }
        catch (Exception ex) { _logger.Warning(ex, "Breaks Off Today message to {Username} failed", user.Username); }
    }

    // --- Core ---

    private BreakResult Apply(int userId, Func<BreakRule, BreakState, DateTime, BreakResult> step) =>
        Apply(userId, (rule, state, now) => (step(rule, state, now), true)).Result;

    /// <summary>
    /// Reads the rule and the state, runs one planner step and stores a changed state, in one lock. If the store fails,
    /// it reports the failure and still returns the result, so the actions (a Break start, a lock again) run.
    /// </summary>
    private (BreakResult Result, T Extra) Apply<T>(int userId, Func<BreakRule, BreakState, DateTime, (BreakResult, T)> step)
    {
        lock (_gate)
        {
            var stored = BreakRepository.GetRule(userId);
            _seenRules[userId] = stored;
            var rule = Effective(userId, stored);
            var state = ReadState(userId);
            var (result, extra) = step(rule, state, DateTime.UtcNow);
            if (result.State != state || _unsaved.ContainsKey(userId))
            {
                if (_health.TryWrite(() => BreakRepository.SaveState(userId, result.State), "break state", _logger))
                    _unsaved.Remove(userId);
                else
                    _unsaved[userId] = result.State;
            }
            return (result, extra);
        }
    }

    /// <summary>The break state: the unsaved state of this process if one exists, else the stored state.</summary>
    private BreakState ReadState(int userId)
    {
        lock (_gate)
            return _unsaved.TryGetValue(userId, out var unsaved) ? unsaved : BreakRepository.GetState(userId);
    }

    /// <summary>Runs the actions that need no session: the events of an ended Break.</summary>
    private void Run(User user, BreakResult result)
    {
        foreach (var action in result.Actions)
        {
            if (action is EndBreak end)
            {
                var reason = BreakPlanner.ReasonText(end.Reason);
                _health.TryWrite(() => EventRepository.LogEvent(user.Sid, EventType.BREAK_ENDED, reason), "break end event", _logger);
                _logger.Information("Break of {Username} ended ({Reason})", user.Username, reason);
            }
        }
    }
}
