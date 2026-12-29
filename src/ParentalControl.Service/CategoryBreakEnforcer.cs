using System.Collections.Concurrent;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Core.Services;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;

namespace ParentalControl.Service;

/// <summary>The Category Break Rule and the state of one App Category of one Restricted User, for the admin API and Telegram.</summary>
/// <param name="Rule">The stored rule, or null if the category has no rule.</param>
/// <param name="TodayPlan">The Break Plan of the whole day of a category with a Category Limit (even-break-pacing, design
/// D8), or null.</param>
/// <param name="BreakPointMinutes">The Break Point of the current cycle, or null before its first tick.</param>
public sealed record CategoryBreakStatus(AppCategory Category, CategoryBreakRule? Rule, int PlayMinutes, DateTime? BreakStartedUtc,
    DateTime? BreakEndsUtc, BreakPace? TodayPlan = null, int? BreakPointMinutes = null, bool OffToday = false);

/// <summary>
/// Runs the Category Breaks of the Restricted Users (change <c>category-breaks</c>, design D4, D5, D13). It stores the
/// rules and the states through <see cref="CategoryBreakRepository"/>, calls the pure <see cref="CategoryBreakPlanner"/>
/// under one lock, and sends the messages after the lock. It never suspends, closes or kills a program itself:
/// <see cref="CategoryEnforcer"/> reads <see cref="IsRunning"/> into the verdict of its planner and suspends the processes
/// of a category in a Category Break with the existing suspension path (Pending Suspension, holds, guards, Child Resume,
/// Resume Lock, fallback lock).
/// </summary>
public sealed class CategoryBreakEnforcer
{
    /// <summary>The message during a Category Break goes out at most one time in this time per user and category (design D6).</summary>
    public static readonly TimeSpan RunningMessageInterval = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly SessionTracker _tracker;
    private readonly BreakEnforcer _breaks;
    private readonly Serilog.ILogger _logger;
    private readonly StorageHealth _health = StorageHealth.Shared;
    private readonly IMessageSender _messages;

    // The states that the database did not store (storage-failure). A read goes through this overlay, so a failed write
    // never loses Category Play Time and never ends a running Category Break. In memory only.
    private readonly Dictionary<(int UserId, AppCategory Category), CategoryBreakState> _unsaved = new();

    // The rule of each user and category at the last step of this process (null: no rule). A stored rule that differs runs
    // the change step first: a Policy Revision, or another process (the Admin app at a Pairing), changed it.
    private readonly Dictionary<(int UserId, AppCategory Category), CategoryBreakRule?> _seenRules = new();

    // The running Category Breaks, for IsRunning without a database read in each verdict. Updated with each step.
    private readonly ConcurrentDictionary<(int UserId, AppCategory Category), (DateTime StartUtc, DateTime EndsUtc)> _running = new();
    private volatile bool _runningLoaded;

    private readonly ConcurrentDictionary<(int UserId, AppCategory Category), DateTime> _lastRunningMessage = new();

    // The start of the Category Break whose fallback lock ran for the user and category (change category-break-messages,
    // design D2). While that break runs, no message during the break goes out for it. In memory only.
    private readonly ConcurrentDictionary<(int UserId, AppCategory Category), DateTime> _fallbackLocked = new();

    // The Category Play Time at the first tick in which the Category Limit was reached. The limit comes first until the
    // play grew after it (design, "Notes from the build").
    private readonly Dictionary<(int UserId, AppCategory Category), int> _playAtLimit = new();

    // The service start step runs one time per process, before any other step (design D3). Each other step waits for it.
    private readonly object _startGate = new();
    private volatile bool _started;

    /// <summary>The suspension planner must run soon: a Category Break ended or a rule changed outside a tick.</summary>
    public event Action? Changed;

    /// <summary>A Category Break started (for the Telegram notice).</summary>
    public event Action<User, AppCategory, DateTime, DateTime>? Started;

    public CategoryBreakEnforcer(SessionTracker tracker, BreakEnforcer breaks, Serilog.ILogger logger)
        : this(tracker, breaks, logger, new SessionMessageSender()) { }

    /// <summary>For a test: a message sender of its own.</summary>
    public CategoryBreakEnforcer(SessionTracker tracker, BreakEnforcer breaks, Serilog.ILogger logger, IMessageSender messages)
    {
        _tracker = tracker;
        _breaks = breaks;
        _logger = logger;
        _messages = messages;
    }

    /// <summary>Sends a session message without a wait.</summary>
    public interface IMessageSender
    {
        void Send(int sessionId, string title, string body);
    }

    private sealed class SessionMessageSender : IMessageSender
    {
        public void Send(int sessionId, string title, string body) =>
            NotificationManager.SendMessage(sessionId, title, body, isWarning: true, timeoutSeconds: 30);
    }

    /// <summary>
    /// Connects Telegram (category-breaks, design D8, D9): the lines and buttons of <c>/break</c>, the end button, and the
    /// notice at a Category Break start (setting <c>telegram_notify_break</c>). The chat check is in
    /// <see cref="TelegramBotService"/>.
    /// </summary>
    public void AttachTelegram(TelegramBotService telegram)
    {
        TelegramBotService.OnCategoryBreakStatusRequested = () =>
        {
            IReadOnlyList<RunningCategoryBreak> list = UserRepository.GetAll().Where(u => u.IsRestricted)
                .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                .SelectMany(u => RunningBreaks(u.Id).Select(b => new RunningCategoryBreak(u.Id, u.Username, b.Category, b.StartUtc, b.EndsUtc)))
                .ToList();
            return Task.FromResult(list);
        };
        TelegramBotService.OnEndCategoryBreakRequested = (userId, category, breakStart) =>
        {
            var user = UserRepository.GetById(userId);
            if (user is null || !user.IsRestricted) return Task.FromResult((ParentEndOutcome.NoBreak, string.Empty));
            return Task.FromResult((EndByParent(user, category, breakStart), user.Username));
        };
        Started += (user, category, startUtc, endsUtc) =>
        {
            if (!SettingsRepository.IsTelegramNotifyBreakEnabled()) return;
            _ = Task.Run(async () =>
            {
                try { await telegram.SendCategoryBreakStartedNoticeAsync(user.Id, user.Username, category, startUtc, endsUtc); }
                catch (Exception ex) { _logger.Warning(ex, "Telegram notice of the Category Break start failed"); }
            });
        };
    }

    // --- Read ---

    /// <summary>True if a Category Break of the category of the user runs now. System never has one.</summary>
    public bool IsRunning(int userId, AppCategory category)
    {
        if (!CategoryBreakRule.IsAllowedCategory(category)) return false;
        LoadRunning();
        return _running.TryGetValue((userId, category), out var b) && DateTime.UtcNow < b.EndsUtc;
    }

    /// <summary>The running Category Breaks of the user, ordered by category.</summary>
    public IReadOnlyList<(AppCategory Category, DateTime StartUtc, DateTime EndsUtc)> RunningBreaks(int userId)
    {
        LoadRunning();
        var now = DateTime.UtcNow;
        return _running.Where(e => e.Key.UserId == userId && now < e.Value.EndsUtc)
            .Select(e => (e.Key.Category, e.Value.StartUtc, e.Value.EndsUtc))
            .OrderBy(e => e.Category)
            .ToList();
    }

    /// <summary>The rule and the state of each App Category except System of the user.</summary>
    public IReadOnlyList<CategoryBreakStatus> GetStatus(int userId)
    {
        EnsureStarted();
        var list = new List<CategoryBreakStatus>();
        DayLimits? dayLimits = null;
        var bonus = 0;
        try
        {
            var today = ControlTime.Current.Today;
            bonus = Math.Max(0, UsageRepository.GetUsage(userId, today)?.BonusMinutes ?? 0);
            dayLimits = CategoryConfigCache.Current.Calculator.Evaluate(today, UsageLedger.Shared.CategoryUsage(userId, today), bonus);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Category Limits of user {UserId} for the Break Plan failed", userId);
        }
        foreach (var category in CategoryBreakRule.AllowedCategories)
        {
            var (result, effective) = Apply(userId, category, (r, state, _) => (new CategoryBreakResult(state, []), r));
            // A rule that changed outside the enforcer runs its change step here; its actions (an end) must not get lost.
            RunActions(userId, category, result.Actions);
            var s = result.State;
            // bonus-into-current-block, design D5: the blocks of the limit without the Bonus Minutes, the bonus on top.
            var plan = effective is null ? null
                : BreakPacing.CategoryDayPlan(effective.Enabled, effective.UseMinutes, effective.BreakMinutes,
                    dayLimits?.CategoryLimit(category)?.LimitMinutes - bonus, bonus);
            // bedtime-extension, design D5: the admin sees the stored rule and the day off as its own flag.
            list.Add(new CategoryBreakStatus(category, CategoryBreakRepository.GetRule(userId, category), s.PlayMinutes, s.BreakStartedUtc,
                s.BreakEndsUtc, plan, s.PlannedPlayMinutes, BreakEnforcer.IsOffToday(userId)));
        }
        return list;
    }

    /// <summary>
    /// The service may send the message during a Category Break now (design D6): at most one time in
    /// <see cref="RunningMessageInterval"/> per user and category. It takes the slot.
    /// </summary>
    public bool TryTakeRunningMessage(int userId, AppCategory category, DateTime nowUtc)
    {
        var key = (userId, category);
        while (true)
        {
            if (_lastRunningMessage.TryGetValue(key, out var last))
            {
                if (nowUtc - last < RunningMessageInterval) return false;
                if (_lastRunningMessage.TryUpdate(key, nowUtc, last)) return true;
            }
            else if (_lastRunningMessage.TryAdd(key, nowUtc))
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Sends the message during a Category Break to a session, before the suspension of a new process. A locked or
    /// untracked session gets no message, and the message does not go out later; the slot of 60 seconds stays free, so
    /// the first Pending Suspension after the unlock can send a current message. While the fallback lock of the break
    /// runs, no message goes out (change category-break-messages, design D1, D2).
    /// </summary>
    public void SendRunningMessage(int sessionId, int userId, AppCategory category)
    {
        var now = DateTime.UtcNow;
        var key = (userId, category);
        if (!_running.TryGetValue(key, out var b) || now >= b.EndsUtc)
            return;
        if (!_tracker.ActiveSessions.TryGetValue(sessionId, out var session) || session.IsLocked)
        {
            _logger.Information("No Category Break message for {Category} of user {UserId}: session {SessionId} is locked or not tracked",
                category, userId, sessionId);
            return;
        }
        if (_fallbackLocked.TryGetValue(key, out var lockedBreak) && lockedBreak == b.StartUtc)
        {
            _logger.Information("No Category Break message for {Category} of user {UserId}: the fallback lock of this break runs",
                category, userId);
            return;
        }
        if (!TryTakeRunningMessage(userId, category, now))
            return;
        var message = CategoryBreakTexts.Running(SettingsRepository.GetLanguagePreset(), category, now, b.EndsUtc, ControlTime.Zone);
        _messages.Send(sessionId, message.Title, message.Body);
        _logger.Information("Category Break message for {Category} of user {UserId} on session {SessionId} (until {End:o})",
            category, userId, sessionId, b.EndsUtc);
    }

    /// <summary>
    /// The fallback lock of a Category Break locked the session of the user, because a process of the category could not
    /// be suspended (change category-break-messages, design D2). Until the end of this break, no message during the
    /// break goes out for it: the next lock would keep the message, and Windows would show it after a later unlock.
    /// </summary>
    public void MarkFallbackLock(int userId, AppCategory category)
    {
        if (!CategoryBreakRule.IsAllowedCategory(category)) return;
        LoadRunning();
        var key = (userId, category);
        if (!_running.TryGetValue(key, out var b) || DateTime.UtcNow >= b.EndsUtc)
            return;
        if (_fallbackLocked.TryGetValue(key, out var marked) && marked == b.StartUtc)
            return;
        _fallbackLocked[key] = b.StartUtc;
        _logger.Information("Fallback lock of the Category Break {Category} of user {UserId}: no message during the break until {End:o}",
            category, userId, b.EndsUtc);
    }

    // --- Count (called by SessionProbeHost) ---

    /// <summary>
    /// Adds the whole minutes of Category Usage of a Session Probe sample to the Category Play Time (design D2). The only
    /// caller is <see cref="SessionProbeHost"/>, next to its one call of <c>UsageLedger.AddCategory</c>.
    /// </summary>
    public void AddPlay(int userId, AppCategory category, int minutes)
    {
        if (minutes <= 0 || !CategoryBreakRule.IsAllowedCategory(category)) return;
        EnsureStarted();
        var result = Apply(userId, category, (rule, state, now) => CategoryBreakPlanner.AddPlay(rule, state, now, minutes));
        RunActions(userId, category, result.Actions);
    }

    /// <summary>A suspension because of the Category Break worked: the end message goes out at its end.</summary>
    public void MarkSuspended(int userId, AppCategory category)
    {
        if (!CategoryBreakRule.IsAllowedCategory(category)) return;
        // The start step first: it sets the flag from the suspension records, and it must not reset this suspension later.
        EnsureStarted();
        var result = Apply(userId, category, (_, state, now) => new CategoryBreakResult(CategoryBreakPlanner.MarkSuspended(state, now), []));
        RunActions(userId, category, result.Actions);
    }

    // --- Parent ---

    /// <summary>The parent ends the running Category Break. With a start (a button or a command), only the break with that start ends.</summary>
    public ParentEndOutcome EndByParent(User user, AppCategory category, long? expectedStartUnixSeconds = null)
    {
        if (!user.IsRestricted || !CategoryBreakRule.IsAllowedCategory(category)) return ParentEndOutcome.NoBreak;
        var (result, outcome) = Apply(user.Id, category,
            (rule, state, now) => CategoryBreakPlanner.EndByParent(rule, state, now, expectedStartUnixSeconds));
        RunActions(user.Id, category, result.Actions);
        _logger.Information("End of the Category Break {Category} of {Username} by the parent: {Outcome}", category, user.Username, outcome);
        if (outcome == ParentEndOutcome.Ended) Changed?.Invoke();
        return outcome;
    }

    /// <summary>
    /// Applies a change of Breaks Off Today at once (change bedtime-extension, design D5): the step of each category sees
    /// the effective rule, so the start ends a running Category Break and resumes its programs, and the end starts a new
    /// cycle. Without a change it does nothing.
    /// </summary>
    public void CheckOffToday(User user)
    {
        if (!user.IsRestricted) return;
        GetStatus(user.Id);
        Changed?.Invoke();
    }

    /// <summary>Stores a new rule (null removes it) and runs the change step (design D11 of the spec). The caller checks the range.</summary>
    public void ChangeRule(User user, AppCategory category, CategoryBreakRule? newRule)
    {
        if (!CategoryBreakRule.IsAllowedCategory(category))
            throw new ArgumentOutOfRangeException(nameof(category), category, "System has no Category Break.");
        var result = Apply(user.Id, category, (oldRule, state, now) =>
        {
            if (newRule is null)
                CategoryBreakRepository.DeleteRule(user.Id, category);
            else
                CategoryBreakRepository.SetRule(user.Id, category, newRule);
            return CategoryBreakPlanner.ChangeRule(oldRule, Effective(user.Id, newRule), state, now);
        }, ruleWritten: true);
        RunActions(user.Id, category, result.Actions);
        _logger.Information("Category Break Rule {Category} of {Username} changed to {Rule}", category, user.Username,
            (object?)newRule ?? "none");
        Changed?.Invoke();
    }

    // --- Tick (called by UsageMonitorWorker) ---

    /// <summary>
    /// The Category Break check of a tick, for each Restricted User and each category with a rule or a state. It runs after
    /// the checks of the Allowance Time and the Schedule Window and after the session Break (design D5), and before the
    /// category check, so a Category Break that starts in this tick suspends in the same tick. An error fails the tick:
    /// it is a limit check (fail closed into the Storage Lockdown count).
    /// </summary>
    public void Tick()
    {
        EnsureStarted();
        var clock = ControlTime.Current;
        var config = CategoryConfigCache.Current;
        Exception? first = null;
        foreach (var user in UserRepository.GetAll().Where(u => u.IsRestricted))
        {
            try
            {
                TickUser(user, clock, config);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error during the Category Break check of {Username}", user.Username);
                first ??= ex;
            }
        }
        if (first is not null)
            throw new InvalidOperationException("The Category Break check failed.", first);
    }

    private void TickUser(User user, Domain.Time.ControlClock clock, CategoryConfigCache.Snapshot config)
    {
        var rules = CategoryBreakRepository.GetRules(user.Id);
        var states = CategoryBreakRepository.GetStates(user.Id);
        IEnumerable<AppCategory> categories;
        lock (_gate)
        {
            categories = rules.Keys.Concat(states.Keys)
                .Concat(_seenRules.Keys.Where(k => k.UserId == user.Id).Select(k => k.Category))
                .Concat(_unsaved.Keys.Where(k => k.UserId == user.Id).Select(k => k.Category))
                .Where(CategoryBreakRule.IsAllowedCategory)
                .Distinct()
                .OrderBy(c => c)
                .ToList();
        }
        if (!categories.Any()) return;

        var unlocked = UnlockedSessions(user);
        var sessionBreakRuns = _breaks.GetRunningBreakEnd(user.Id) is not null;
        var (minutesUntilSessionEnd, scheduleEndUtc) = BreakEnforcer.OtherLockTimes(user.Id, clock);
        var minutesUntilSessionBreak = _breaks.MinutesUntilNextBreak(user.Id);
        var today = clock.Today;
        var bonus = Math.Max(0, UsageRepository.GetUsage(user.Id, today)?.BonusMinutes ?? 0);
        var dayLimits = config.Calculator.Evaluate(today, UsageLedger.Shared.CategoryUsage(user.Id, today), bonus);

        var day = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var category in categories)
        {
            // even-break-pacing, design D4, D7: the basis of the plan is the day and the Category Limit. A reached limit that
            // no longer stops the play (an exe with a longer App Limit) is a new basis: the Break Point of the limit plan no
            // longer applies. bonus-into-current-block, design D1: the basis has the limit without the Bonus Minutes, which
            // the Category Limit has; the planner puts new Bonus Minutes into the current block.
            var limitMinutes = dayLimits.CategoryLimit(category)?.LimitMinutes;
            var minutesUntilLimit = MinutesUntilCategoryLimit(user.Id, category, dayLimits);
            var tick = new CategoryBreakTick(
                SessionBlocked: sessionBreakRuns || unlocked.Count == 0,
                MinutesUntilSessionEnd: minutesUntilSessionEnd,
                MinutesUntilSessionBreak: minutesUntilSessionBreak,
                MinutesUntilCategoryLimit: minutesUntilLimit,
                ScheduleEndUtc: scheduleEndUtc,
                PlanBasis: CategoryBreakPlanner.PlanBasis(day, limitMinutes - bonus, limitEnded: limitMinutes is not null && minutesUntilLimit is null),
                Day: day,
                BonusMinutes: limitMinutes is null ? 0 : bonus);
            var result = Apply(user.Id, category, (rule, state, now) => CategoryBreakPlanner.Tick(rule, state, now, tick));
            RunActions(user.Id, category, result.Actions, user, unlocked);
        }
    }

    /// <summary>
    /// The minutes until the Category Limit of the category ends today: 0 if it is reached in this tick, null without a
    /// limit or if it was reached already at the last tick (design, "Notes from the build").
    /// </summary>
    private int? MinutesUntilCategoryLimit(int userId, AppCategory category, DayLimits dayLimits)
    {
        var limit = dayLimits.CategoryLimit(category);
        var key = (userId, category);
        lock (_gate)
        {
            if (limit is null || !limit.IsReached)
            {
                _playAtLimit.Remove(key);
                return limit?.RemainingMinutes;
            }
            // The limit is reached. It comes first until the Category Play Time grew after the tick in which the limit was
            // reached: only an exe with a longer App Limit can still add play, and its Category Break applies.
            var play = ReadState(userId, category).PlayMinutes;
            if (!_playAtLimit.TryGetValue(key, out var playThen))
            {
                _playAtLimit[key] = play;
                return 0;
            }
            return play > playThen ? null : 0;
        }
    }

    private List<int> UnlockedSessions(User user) =>
        _tracker.ActiveSessions.Values.Where(s => s.UserSid == user.Sid && !s.IsLocked).Select(s => s.SessionId).ToList();

    // --- Service start ---

    /// <summary>
    /// The service start step of design D3 for each Restricted User and each category with a state, one time per process.
    /// It runs before the first count and the first tick.
    /// </summary>
    private void EnsureStarted()
    {
        if (_started) return;
        lock (_startGate)
        {
            if (_started) return;
            var bootUtc = DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);
            // The stop of the service deletes each record; a record that is still there is a process that stayed
            // suspended (for example after a crash). Only such a suspension counts for the end message (design D5).
            var recorded = SuspensionRepository.GetAll().Where(r => r.Reason == SuspensionReason.CategoryBreak)
                .Select(r => (r.UserId, r.Category)).ToHashSet();
            foreach (var user in UserRepository.GetAll().Where(u => u.IsRestricted))
            {
                var hasUnlocked = UnlockedSessions(user).Count > 0;
                foreach (var category in CategoryBreakRepository.GetStates(user.Id).Keys.Where(CategoryBreakRule.IsAllowedCategory))
                {
                    var hasRecord = recorded.Contains((user.Id, category));
                    var result = Apply(user.Id, category,
                        (rule, state, now) => CategoryBreakPlanner.ServiceStart(rule, state, now, hasUnlocked, bootUtc, hasRecord));
                    RunActions(user.Id, category, result.Actions);
                    _logger.Information("Category Break state {Category} of {Username} at the service start: {State} (unlocked session: {Unlocked}, boot {Boot:o}, suspension record: {Record})",
                        category, user.Username, ReadState(user.Id, category), hasUnlocked, bootUtc, hasRecord);
                }
            }
            // Set only after the whole step: a failed read leaves it for the next call, so no step sees an old last play.
            _started = true;
        }
    }

    // --- Core ---

    private CategoryBreakResult Apply(int userId, AppCategory category,
        Func<CategoryBreakRule?, CategoryBreakState, DateTime, CategoryBreakResult> step, bool ruleWritten = false) =>
        Apply(userId, category, (rule, state, now) => (step(rule, state, now), true), ruleWritten).Result;

    /// <summary>
    /// Reads the rule and the state, runs the change step for a rule that changed outside this process, then one planner
    /// step, and stores a changed state, in one lock. If the store fails, it reports the failure and still returns the
    /// result, so the actions run.
    /// </summary>
    private (CategoryBreakResult Result, T Extra) Apply<T>(int userId, AppCategory category,
        Func<CategoryBreakRule?, CategoryBreakState, DateTime, (CategoryBreakResult, T)> step, bool ruleWritten = false)
    {
        lock (_gate)
        {
            var key = (userId, category);
            var now = DateTime.UtcNow;
            // bedtime-extension, design D5: the rule that applies today. The seen rule is the effective rule too, so the
            // start or the end of Breaks Off Today runs the change step below (a running Category Break ends at the start,
            // a new cycle starts at the end).
            var rule = Effective(userId, CategoryBreakRepository.GetRule(userId, category));
            var before = ReadState(userId, category);
            var state = before;
            var actions = new List<CategoryBreakAction>();

            if (_seenRules.TryGetValue(key, out var seen) && seen != rule)
            {
                var changed = CategoryBreakPlanner.ChangeRule(seen, rule, state, now);
                state = changed.State;
                actions.AddRange(changed.Actions);
                _logger.Information("Category Break Rule {Category} of user {UserId} changed outside this step from {Old} to {New}",
                    category, userId, (object?)seen ?? "none", (object?)rule ?? "none");
            }

            var (result, extra) = step(rule, state, now);
            actions.AddRange(result.Actions);
            // A step that stores a new rule (ChangeRule): the next step must not see it as a change from outside.
            _seenRules[key] = ruleWritten ? Effective(userId, CategoryBreakRepository.GetRule(userId, category)) : rule;

            if (result.State != before || _unsaved.ContainsKey(key))
            {
                if (_health.TryWrite(() => CategoryBreakRepository.SaveState(userId, category, result.State), "category break state", _logger))
                    _unsaved.Remove(key);
                else
                    _unsaved[key] = result.State;
            }

            // The start message counts as the message during the break: take its slot before the break is visible, so a
            // category check in between sends no running message before the start message.
            foreach (var started in actions.OfType<StartCategoryBreak>())
                _lastRunningMessage[key] = started.StartUtc;
            if (result.State.BreakEndsUtc is { } end && result.State.BreakStartedUtc is { } start && now < end)
                _running[key] = (start, end);
            else
                _running.TryRemove(key, out _);

            return (result with { Actions = actions }, extra);
        }
    }

    /// <summary>The rule that applies today: off on a day with Breaks Off Today (change bedtime-extension, design D5).</summary>
    private static CategoryBreakRule? Effective(int userId, CategoryBreakRule? stored) =>
        stored is { Enabled: true } && BreakEnforcer.IsOffToday(userId) ? stored with { Enabled = false } : stored;

    /// <summary>The state: the unsaved state of this process if one exists, else the stored state.</summary>
    private CategoryBreakState ReadState(int userId, AppCategory category)
    {
        lock (_gate)
            return _unsaved.TryGetValue((userId, category), out var unsaved) ? unsaved : CategoryBreakRepository.GetState(userId, category);
    }

    /// <summary>Loads the running Category Breaks one time per process. A failed read is tried again at the next call.</summary>
    private void LoadRunning()
    {
        if (_runningLoaded) return;
        lock (_gate)
        {
            if (_runningLoaded) return;
            foreach (var (userId, category, start, end) in CategoryBreakRepository.GetRunning(DateTime.UtcNow))
                if (CategoryBreakRule.IsAllowedCategory(category))
                    _running[(userId, category)] = (start, end);
            _runningLoaded = true;
        }
    }

    /// <summary>
    /// Runs the actions of a step after the lock: the messages to the unlocked sessions of the user, the events, and the
    /// Telegram notice. A failed write never stops a message.
    /// </summary>
    private void RunActions(int userId, AppCategory category, IReadOnlyList<CategoryBreakAction> actions, User? user = null,
        IReadOnlyList<int>? sessions = null)
    {
        if (actions.Count == 0) return;
        user ??= UserRepository.GetById(userId);
        if (user is null) return;
        sessions ??= UnlockedSessions(user);
        var preset = SettingsRepository.GetLanguagePreset();
        var zone = ControlTime.Zone;

        foreach (var action in actions)
        {
            switch (action)
            {
                case SendCategoryBreakWarning warning:
                {
                    var message = CategoryBreakTexts.Warning(preset, category, warning.MinutesLeft);
                    foreach (var sessionId in sessions)
                        _messages.Send(sessionId, message.Title, message.Body);
                    _logger.Information("Dispatched the {Minutes}m Category Break warning for {Category} to {Username}",
                        warning.MinutesLeft, category, user.Username);
                    break;
                }
                case StartCategoryBreak start:
                {
                    var message = CategoryBreakTexts.Start(preset, category, start.StartUtc, start.EndsUtc, zone);
                    foreach (var sessionId in sessions)
                        _messages.Send(sessionId, message.Title, message.Body);
                    var endText = BreakTexts.EndText(start.EndsUtc, zone);
                    var minutes = BreakPlanner.MinutesLeft(start.StartUtc, start.EndsUtc);
                    _logger.Information("Category Break {Category} of {Username} starts: {Minutes} min until {End}", category,
                        user.Username, minutes, endText);
                    var sid = user.Sid;
                    _health.TryWrite(() => EventRepository.LogEvent(sid, EventType.CATEGORY_BREAK_STARTED,
                        $"{category} until {endText} ({minutes} min)"), "category break start event", _logger);
                    try { Started?.Invoke(user, category, start.StartUtc, start.EndsUtc); }
                    catch (Exception ex) { _logger.Warning(ex, "The notice of the Category Break start failed"); }
                    break;
                }
                case EndCategoryBreak end:
                {
                    var reason = BreakPlanner.ReasonText(end.Reason);
                    var sid = user.Sid;
                    _health.TryWrite(() => EventRepository.LogEvent(sid, EventType.CATEGORY_BREAK_ENDED, $"{category}: {reason}"),
                        "category break end event", _logger);
                    _logger.Information("Category Break {Category} of {Username} ended ({Reason}, suspended a process: {Any})", category,
                        user.Username, reason, end.SuspendedAny);
                    // bedtime-extension, design D5: Breaks Off Today turns the rule off. The child then gets the message of
                    // Breaks Off Today from BreakEnforcer, not the end message of the Category Break.
                    var breaksOffToday = end.Reason == BreakEndReason.RuleOff && IsBreaksOffToday(user.Id);
                    if (end.SuspendedAny && !breaksOffToday)
                    {
                        var message = CategoryBreakTexts.End(preset, category);
                        foreach (var sessionId in sessions)
                            _messages.Send(sessionId, message.Title, message.Body);
                    }
                    break;
                }
            }
        }
    }

    /// <summary>True if the parent turned the Breaks off for today. A read error gives false, so the end message goes out.</summary>
    private bool IsBreaksOffToday(int userId)
    {
        try { return TodayOverrideRepository.GetBreaksOffDate(userId) == ControlTime.Current.Today; }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Breaks Off Today of user {UserId} could not be read", userId);
            return false;
        }
    }
}
