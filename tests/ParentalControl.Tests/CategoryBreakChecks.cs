using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Service;

/// <summary>
/// Self-checks of change category-breaks (tasks 4.1 to 4.4): the upgrade of a database without the new tables, the
/// repository, and <see cref="CategoryBreakEnforcer"/> with a fake message sender. Program.cs calls them; a failed
/// Debug.Assert stops the run.
/// </summary>
internal static class CategoryBreakChecks
{
    private static readonly Serilog.ILogger Logger = new Serilog.LoggerConfiguration().CreateLogger();
    private const int SessionId = 9901;

    private sealed class FakeSender : CategoryBreakEnforcer.IMessageSender
    {
        public List<(int SessionId, string Title, string Body)> Sent { get; } = [];
        public void Send(int sessionId, string title, string body) => Sent.Add((sessionId, title, body));
    }

    public static void Run()
    {
        CheckUpgrade();
        CheckBonusIntoCurrentBlock();
        CheckEnforcer();
        CheckMessagesAndStart();
        Console.WriteLine("✅ Category Breaks (category-breaks) Passed.");
    }

    /// <summary>Task 4.1: a database of v1.6.0 (without the two tables) gets them at the start and keeps its rows.</summary>
    private static void CheckUpgrade()
    {
        const string envName = "PARENTAL_CONTROL_DATA_DIR";
        var mainDir = Environment.GetEnvironmentVariable(envName);
        var oldDir = Path.Combine(Path.GetTempPath(), "ParentalControlCategoryBreaks_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(oldDir);
        try
        {
            Environment.SetEnvironmentVariable(envName, oldDir);
            DatabaseManager.Initialize();
            var start = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
            using (var c = new SqliteConnection($"Data Source={Path.Combine(oldDir, "data.db")};Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                // The state of v1.6.0: no category break tables, and a suspension record of a limit.
                cmd.CommandText = """
                    DROP TABLE category_break_rules;
                    DROP TABLE category_break_state;
                    ALTER TABLE break_state DROP COLUMN planned_use_minutes;
                    ALTER TABLE break_state DROP COLUMN plan_basis;
                    ALTER TABLE break_state DROP COLUMN bonus_day;
                    ALTER TABLE break_state DROP COLUMN bonus_seen_minutes;
                    ALTER TABLE break_state DROP COLUMN cycle_bonus_minutes;
                    INSERT INTO suspended_processes (pid, start_time_utc, session_id, user_id, category, exe_path, suspended_at, reason)
                        VALUES (4242, '2026-12-01T09:00:00.0000000Z', 1, 1, 'Games', 'C:\Games\game.exe', '2026-12-01T09:01:00Z', 'limit');
                    """;
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();

            DatabaseManager.Initialize();
            // The tables reference users(id), and the database checks the foreign keys.
            var uid = UserRepository.Upsert("S-1-5-21-999999999-999999999-999999999-9994", "UpgradeKid", true).Id;
            Debug.Assert(CategoryBreakRepository.GetRules(uid).Count == 0, "4.1: an upgraded database should have no Category Break Rule");
            Debug.Assert(CategoryBreakRepository.GetState(uid, AppCategory.Games) == CategoryBreakState.Empty, "4.1: an upgraded database should have no state");
            var record = SuspensionRepository.GetAll().Single(r => r.Pid == 4242);
            Debug.Assert(record.Reason == SuspensionReason.Limit && record.StartTimeUtc == start, "4.1: an old limit record should keep its reason");

            // The repository round trip.
            var rule = new CategoryBreakRule(true, 60, 15);
            CategoryBreakRepository.SetRule(uid, AppCategory.Games, rule);
            Debug.Assert(CategoryBreakRepository.GetRule(uid, AppCategory.Games) == rule, "4.1: a rule should round-trip");
            var refused = false;
            try { CategoryBreakRepository.SetRule(uid, AppCategory.System, rule); }
            catch (ArgumentException) { refused = true; }
            Debug.Assert(refused && CategoryBreakRepository.GetRule(uid, AppCategory.System) is null, "4.1: a rule for System should be refused");
            var state = new CategoryBreakState(12, start, start, start.AddMinutes(15), true, true, false);
            CategoryBreakRepository.SaveState(uid, AppCategory.Games, state);
            Debug.Assert(CategoryBreakRepository.GetState(uid, AppCategory.Games) == state, "4.1: a state should round-trip");
            Debug.Assert(CategoryBreakRepository.GetRunning(start.AddMinutes(5)).Single() == (uid, AppCategory.Games, start, start.AddMinutes(15)),
                "4.1: GetRunning should list the running Category Break");
            Debug.Assert(CategoryBreakRepository.GetRunning(start.AddMinutes(15)).Count == 0, "4.1: an ended Category Break is not running");
            CategoryBreakRepository.DeleteRule(uid, AppCategory.Games);
            Debug.Assert(CategoryBreakRepository.GetRule(uid, AppCategory.Games) is null, "4.1: DeleteRule should remove the rule");

            DatabaseManager.Initialize();
            Debug.Assert(CategoryBreakRepository.GetState(uid, AppCategory.Games) == state, "4.1: a second start should keep the state");

            // even-break-pacing 2.1: the Break Point and its basis round-trip; a row without them reads as null.
            var planned = state with { PlannedPlayMinutes = 34, PlanBasis = "2026-12-08|100" };
            CategoryBreakRepository.SaveState(uid, AppCategory.Games, planned);
            Debug.Assert(CategoryBreakRepository.GetState(uid, AppCategory.Games) == planned, "even-break-pacing 2.1: a category plan should round-trip");
            using (var c = new SqliteConnection($"Data Source={Path.Combine(oldDir, "data.db")};Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO break_state (user_id, continuous_use_minutes, warned_5, warned_1) VALUES ($u, 30, 1, 0);";
                cmd.Parameters.AddWithValue("$u", uid);
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();
            var oldRow = BreakRepository.GetState(uid);
            Debug.Assert(oldRow.ContinuousUseMinutes == 30 && oldRow.Warned5 && oldRow.PlannedUseMinutes is null && oldRow.PlanBasis is null,
                "even-break-pacing 2.1: an old break_state row should read without a plan");
            Debug.Assert(oldRow.BonusDay is null && oldRow.BonusSeenMinutes == 0 && oldRow.CycleBonusMinutes == 0,
                "bonus-into-current-block 2.1: an old break_state row should read without seen Bonus Minutes");
            var sessionPlan = oldRow with { PlannedUseMinutes = 40, PlanBasis = "2026-12-08|120|20:00" };
            BreakRepository.SaveState(uid, sessionPlan);
            Debug.Assert(BreakRepository.GetState(uid) == sessionPlan, "even-break-pacing 2.1: a session plan should round-trip");

            // bonus-into-current-block 2.1: the bonus day, the seen Bonus Minutes and the Bonus Minutes of the cycle round-trip.
            var sessionBonus = sessionPlan with { PlannedUseMinutes = 75, BonusDay = "2026-12-29", BonusSeenMinutes = 15, CycleBonusMinutes = 15 };
            BreakRepository.SaveState(uid, sessionBonus);
            Debug.Assert(BreakRepository.GetState(uid) == sessionBonus, "bonus-into-current-block 2.1: the session bonus fields should round-trip");
            var categoryBonus = planned with { PlannedPlayMinutes = 64, BonusDay = "2026-12-29", BonusSeenMinutes = 30, CycleBonusMinutes = 30 };
            CategoryBreakRepository.SaveState(uid, AppCategory.Games, categoryBonus);
            Debug.Assert(CategoryBreakRepository.GetState(uid, AppCategory.Games) == categoryBonus,
                "bonus-into-current-block 2.1: the category bonus fields should round-trip");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, mainDir);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(oldDir, true); } catch { }
        }
    }

    /// <summary>
    /// Change bonus-into-current-block, task 2.3: the break tick of the service reads the basis without the Bonus Minutes
    /// and today's Bonus Minutes, and the Break Countdown puts the bonus into the current block (120 minutes, 60/15, +15).
    /// </summary>
    private static void CheckBonusIntoCurrentBlock()
    {
        var sid = "S-1-5-21-999999999-999999999-999999999-9996";
        var user = UserRepository.Upsert(sid, "BonusChild", true);
        var clock = ParentalControl.Core.ControlTime.Current;
        var moment = clock.Read();
        var day = moment.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        LimitRepository.Upsert(new LimitConfig { UserId = user.Id, DailyMinutes = 120, ScheduleStart = new(0, 0), ScheduleEnd = new(23, 59) });
        ScheduleRepository.SaveDaySchedule(new DaySchedule
        {
            UserId = user.Id, DayOfWeek = moment.DayOfWeek, DailyMinutes = 120, ScheduleStart = new(0, 0), ScheduleEnd = new(23, 59),
        });
        ScheduleExceptionRepository.DeleteForUserAndDate(user.Id, moment.Today);
        BreakRepository.SetRule(user.Id, new BreakRule(true, 60, 15));
        BreakRepository.SaveState(user.Id, BreakState.Empty);
        var before = UsageRepository.GetUsage(user.Id, moment.Today)?.BonusMinutes ?? 0;
        var breaks = new BreakEnforcer(Logger);
        try
        {
            var plain = BreakEnforcer.PlanInputs(user.Id, clock);
            UsageRepository.AddBonusMinutes(user.Id, moment.Today, 15);
            var inputs = BreakEnforcer.PlanInputs(user.Id, clock);
            Debug.Assert(inputs.PlanBasis == plain.PlanBasis && inputs.PlanBasis == $"{day}|120|-",
                "bonus-into-current-block 2.3: the basis should not have the Bonus Minutes, basis " + inputs.PlanBasis);
            Debug.Assert(inputs.Day == day && inputs.BonusMinutes == before + 15,
                "bonus-into-current-block 2.3: the tick should get today's Bonus Minutes");
            // Skipped late in the evening: the window end 23:59 then comes 5 minutes or less after the Break Point.
            if (before == 0 && inputs.MinutesUntilAllowanceEnd == 135 && inputs.MinutesUntilOtherLock > 80)
            {
                // A new cycle with all 15 Bonus Minutes unseen: 2 × 60 and the bonus in the first block gives 75.
                var seconds = breaks.SecondsUntilNextBreak(user.Id, 0);
                Debug.Assert(seconds == 75 * 60, "bonus-into-current-block 2.3: the countdown should be 75 minutes, got " + seconds);
                Debug.Assert(BreakRepository.GetState(user.Id) == BreakState.Empty, "bonus-into-current-block 2.3: the countdown should store nothing");
            }
        }
        finally
        {
            UsageRepository.AddBonusMinutes(user.Id, moment.Today, -15);
            BreakRepository.SetRule(user.Id, new BreakRule(false, 60, 15));
            ScheduleRepository.DeleteDaySchedule(user.Id, moment.DayOfWeek);
        }
    }

    /// <summary>Tasks 4.2 to 4.4: the count, the warnings, the start, the messages and the end through the enforcer.</summary>
    private static void CheckEnforcer()
    {
        var sid = "S-1-5-21-999999999-999999999-999999999-9995";
        var user = UserRepository.Upsert(sid, "CbChild", true);
        // No session Break and no schedule for this user, and Study has no Category Limit: only the Category Break acts.
        BreakRepository.SetRule(user.Id, new BreakRule(false, 45, 10));
        var tracker = new SessionTracker(Logger);
        tracker.TrackForTest(ActiveSession.Create(SessionId, sid, "CbChild"));
        var sender = new FakeSender();
        var enforcer = new CategoryBreakEnforcer(tracker, new BreakEnforcer(Logger), Logger, sender);
        try
        {
            Debug.Assert(CategoryBreakRepository.GetRules(user.Id).Count == 0 && !enforcer.IsRunning(user.Id, AppCategory.Study),
                "A new Restricted User should have no Category Break");
            enforcer.AddPlay(user.Id, AppCategory.Study, 30);
            Debug.Assert(CategoryBreakRepository.GetState(user.Id, AppCategory.Study).PlayMinutes == 0, "Without a rule nothing should count");

            enforcer.ChangeRule(user, AppCategory.Study, new CategoryBreakRule(true, 10, 5));
            Debug.Assert(CategoryBreakRepository.GetRule(user.Id, AppCategory.Study) == new CategoryBreakRule(true, 10, 5), "ChangeRule should store the rule");

            // 4.2: the minutes of a probe minute add to the Category Play Time.
            enforcer.AddPlay(user.Id, AppCategory.Study, 5);
            Debug.Assert(CategoryBreakRepository.GetState(user.Id, AppCategory.Study).PlayMinutes == 5, "AddPlay should add the minutes");
            enforcer.Tick();
            Debug.Assert(sender.Sent.Count == 1 && sender.Sent[0].SessionId == SessionId, "4.4: the 5-minute warning should go to the unlocked session");
            enforcer.Tick();
            Debug.Assert(sender.Sent.Count == 1, "4.4: each warning should go out one time");
            enforcer.AddPlay(user.Id, AppCategory.Study, 4);
            enforcer.Tick();
            Debug.Assert(sender.Sent.Count == 2, "4.4: the 1-minute warning should go out");

            enforcer.AddPlay(user.Id, AppCategory.Study, 1);
            enforcer.Tick();
            Debug.Assert(sender.Sent.Count == 3, "4.4: the start message should go out");
            Debug.Assert(enforcer.IsRunning(user.Id, AppCategory.Study), "The Category Break should run after the start");
            Debug.Assert(!enforcer.IsRunning(user.Id, AppCategory.Games), "Another category should not be in a Category Break");
            var running = enforcer.RunningBreaks(user.Id).Single();
            Debug.Assert(running.Category == AppCategory.Study && running.EndsUtc - running.StartUtc == TimeSpan.FromMinutes(5),
                "RunningBreaks should list the Category Break with its end");
            Debug.Assert(EventRepository.GetEvents(userSid: sid).Any(e => e.EventType == EventType.CATEGORY_BREAK_STARTED),
                "The start should write CATEGORY_BREAK_STARTED");

            // 4.4: the message during the break goes out at most one time in 60 seconds; the start counts as one.
            enforcer.SendRunningMessage(SessionId, user.Id, AppCategory.Study);
            Debug.Assert(sender.Sent.Count == 3, "4.4: no message during the break right after the start message");
            var now = DateTime.UtcNow;
            Debug.Assert(enforcer.TryTakeRunningMessage(user.Id, AppCategory.Video, now) && !enforcer.TryTakeRunningMessage(user.Id, AppCategory.Video, now.AddSeconds(59))
                && enforcer.TryTakeRunningMessage(user.Id, AppCategory.Video, now.AddSeconds(61)), "4.4: the running message should keep 60 seconds between two");

            // During the break the category counts nothing.
            enforcer.AddPlay(user.Id, AppCategory.Study, 3);
            Debug.Assert(CategoryBreakRepository.GetState(user.Id, AppCategory.Study).PlayMinutes == 10,
                "Play during the Category Break should count nothing (the value of the start stays until the end)");

            // The end by the parent: an old start refuses, the right start ends; the end message only after a suspension.
            enforcer.MarkSuspended(user.Id, AppCategory.Study);
            Debug.Assert(CategoryBreakRepository.GetState(user.Id, AppCategory.Study).SuspendedAny, "MarkSuspended should store SuspendedAny");
            Debug.Assert(enforcer.EndByParent(user, AppCategory.Study, BreakPlanner.ToUnixSeconds(running.StartUtc) - 60) == ParentEndOutcome.OtherBreak,
                "An old button should not end a later Category Break");
            Debug.Assert(enforcer.EndByParent(user, AppCategory.Video) == ParentEndOutcome.NoBreak, "A button of another category should end nothing");
            Debug.Assert(enforcer.IsRunning(user.Id, AppCategory.Study), "The Category Break should still run");
            Debug.Assert(enforcer.EndByParent(user, AppCategory.Study, BreakPlanner.ToUnixSeconds(running.StartUtc)) == ParentEndOutcome.Ended,
                "The button of the break should end it");
            Debug.Assert(!enforcer.IsRunning(user.Id, AppCategory.Study) && sender.Sent.Count == 4, "4.4: the end message should go out after a suspension");

            // A break without a suspension ends without a message.
            var start = DateTime.UtcNow.AddMinutes(-10);
            CategoryBreakRepository.SaveState(user.Id, AppCategory.Study, new CategoryBreakState(0, start, start, start.AddMinutes(5), false, true, true));
            enforcer.Tick();
            Debug.Assert(sender.Sent.Count == 4, "4.4: no end message for a break without a suspension");

            // A rule that a Policy Revision removed (no change step): the next tick ends the running break with "rule off".
            start = DateTime.UtcNow.AddMinutes(-1);
            CategoryBreakRepository.SaveState(user.Id, AppCategory.Study, new CategoryBreakState(0, start, start, start.AddMinutes(5), true, true, true));
            enforcer.Tick();
            CategoryBreakRepository.DeleteRule(user.Id, AppCategory.Study);
            enforcer.Tick();
            Debug.Assert(!enforcer.IsRunning(user.Id, AppCategory.Study), "A removed rule should end the running Category Break");
            Debug.Assert(EventRepository.GetEvents(userSid: sid).Any(e => e.EventType == EventType.CATEGORY_BREAK_ENDED && e.Details.Contains("rule off")),
                "The end of a removed rule should write CATEGORY_BREAK_ENDED with rule off");
            Debug.Assert(sender.Sent.All(m => m.SessionId == SessionId && !string.IsNullOrWhiteSpace(m.Body)), "Each message should go to the session of the child");

            // Spec "Limit and break together": the Creative limit ends in the tick in which the play reaches N. The limit comes
            // first, also in the next ticks, until the play grows again (only an exe with a longer App Limit can do that).
            var creativeBefore = CategoryRepository.GetLimits()[AppCategory.Creative];
            try
            {
                var today = ParentalControl.Core.ControlTime.Current.Today;
                CategoryRepository.SetLimit(AppCategory.Creative, new DailyLimit(20, 20));
                CategoryConfigCache.Invalidate();
                enforcer.ChangeRule(user, AppCategory.Creative, new CategoryBreakRule(true, 10, 5));
                enforcer.AddPlay(user.Id, AppCategory.Creative, 4);
                enforcer.Tick(); // 6 minutes left: no warning yet
                var sentBefore = sender.Sent.Count;
                CategoryUsageRepository.AddMinutes(user.Id, today, AppCategory.Creative, 20 - UsageLedger.Shared.CategoryUsage(user.Id, today).GetValueOrDefault(AppCategory.Creative));
                enforcer.AddPlay(user.Id, AppCategory.Creative, 6);
                enforcer.Tick();
                enforcer.Tick();
                Debug.Assert(!enforcer.IsRunning(user.Id, AppCategory.Creative) && sender.Sent.Count == sentBefore,
                    "A Category Limit that ends with the play should come first, also in the next tick, and send no break message");
                enforcer.AddPlay(user.Id, AppCategory.Creative, 1);
                enforcer.Tick();
                Debug.Assert(enforcer.IsRunning(user.Id, AppCategory.Creative), "Play that grows after the limit (an App Limit) should start the Category Break");
            }
            finally
            {
                CategoryRepository.SetLimit(AppCategory.Creative, creativeBefore);
                CategoryConfigCache.Invalidate();
            }
        }
        finally
        {
            tracker.RemoveSession(SessionId);
            UserRepository.DeleteBySid(sid);
        }
    }

    /// <summary>
    /// Change category-break-messages, tasks 2.1 to 2.3: no message during the break to a locked session and none while
    /// the fallback lock of the break runs; the start step counts a suspension from before the start only with its record.
    /// </summary>
    private static void CheckMessagesAndStart()
    {
        const int session = 9902;
        var sid = "S-1-5-21-999999999-999999999-999999999-9996";
        var user = UserRepository.Upsert(sid, "CbMsgChild", true);
        BreakRepository.SetRule(user.Id, new BreakRule(false, 45, 10));
        var tracker = new SessionTracker(Logger);
        tracker.TrackForTest(ActiveSession.Create(session, sid, "CbMsgChild"));
        var sender = new FakeSender();
        var enforcer = new CategoryBreakEnforcer(tracker, new BreakEnforcer(Logger), Logger, sender);
        const int pid = 4343;
        var processStart = new DateTime(2026, 12, 3, 13, 0, 0, DateTimeKind.Utc);
        try
        {
            CategoryBreakState RunningSince(DateTime start, bool suspendedAny) =>
                new(0, start, start, start.AddMinutes(5), suspendedAny, true, true);

            // 2.1: a running Study break; the session is locked.
            enforcer.ChangeRule(user, AppCategory.Study, new CategoryBreakRule(true, 10, 5));
            CategoryBreakRepository.SaveState(user.Id, AppCategory.Study, RunningSince(DateTime.UtcNow.AddMinutes(-2), false));
            enforcer.Tick();
            Debug.Assert(enforcer.IsRunning(user.Id, AppCategory.Study), "2.1: the stored Study break should run");
            tracker.TrackForTest(ActiveSession.Create(session, sid, "CbMsgChild", isLocked: true));
            enforcer.SendRunningMessage(session, user.Id, AppCategory.Study);
            Debug.Assert(sender.Sent.Count == 0, "2.1: no message during the break should go to a locked session");
            enforcer.SendRunningMessage(9999, user.Id, AppCategory.Study);
            Debug.Assert(sender.Sent.Count == 0, "2.1: no message during the break should go to an untracked session");
            tracker.TrackForTest(ActiveSession.Create(session, sid, "CbMsgChild"));
            enforcer.SendRunningMessage(session, user.Id, AppCategory.Study);
            Debug.Assert(sender.Sent.Count == 1 && sender.Sent[0].SessionId == session,
                "2.1: after the unlock the slot should be free, so one current message goes out");

            // 2.2: the fallback lock of a Video break stops its message until a new break starts.
            enforcer.ChangeRule(user, AppCategory.Video, new CategoryBreakRule(true, 10, 5));
            CategoryBreakRepository.SaveState(user.Id, AppCategory.Video, RunningSince(DateTime.UtcNow.AddMinutes(-2), false));
            enforcer.Tick();
            enforcer.MarkFallbackLock(user.Id, AppCategory.Video);
            enforcer.SendRunningMessage(session, user.Id, AppCategory.Video);
            Debug.Assert(sender.Sent.Count == 1, "2.2: no message during the break while its fallback lock runs");
            CategoryBreakRepository.SaveState(user.Id, AppCategory.Video, RunningSince(DateTime.UtcNow.AddMinutes(-1), false));
            enforcer.Tick();
            enforcer.SendRunningMessage(session, user.Id, AppCategory.Video);
            Debug.Assert(sender.Sent.Count == 2, "2.2: a new break of the category should send its message again");

            // 2.3: the start step of a new process. Study: SuspendedAny without a record. Video: with a record.
            CategoryBreakRepository.SaveState(user.Id, AppCategory.Study, RunningSince(DateTime.UtcNow.AddMinutes(-2), true));
            CategoryBreakRepository.SaveState(user.Id, AppCategory.Video, RunningSince(DateTime.UtcNow.AddMinutes(-2), true));
            SuspensionRepository.Insert(new SuspensionRecord(pid, processStart, session, user.Id, AppCategory.Video,
                @"C:\Videos\player.exe", SuspensionReason.CategoryBreak));
            var restarted = new CategoryBreakEnforcer(tracker, new BreakEnforcer(Logger), Logger, sender);
            restarted.GetStatus(user.Id);
            Debug.Assert(!CategoryBreakRepository.GetState(user.Id, AppCategory.Study).SuspendedAny,
                "2.3: a suspension from before the start without a record should not count for the end message");
            Debug.Assert(CategoryBreakRepository.GetState(user.Id, AppCategory.Video).SuspendedAny,
                "2.3: a suspension whose record stayed should count for the end message");
            restarted.MarkSuspended(user.Id, AppCategory.Study);
            Debug.Assert(CategoryBreakRepository.GetState(user.Id, AppCategory.Study).SuspendedAny,
                "2.3: a suspension after the start should count for the end message");
        }
        finally
        {
            SuspensionRepository.Delete(pid, processStart);
            tracker.RemoveSession(session);
            UserRepository.DeleteBySid(sid);
        }
    }
}
