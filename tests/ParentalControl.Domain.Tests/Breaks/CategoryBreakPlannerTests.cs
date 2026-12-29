using ParentalControl.Domain.Breaks;

namespace ParentalControl.Domain.Tests.Breaks;

public class CategoryBreakPlannerTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);
    private static readonly CategoryBreakRule Games = new(true, 60, 15);

    private static DateTime At(double minutes) => T0.AddMinutes(minutes);

    private static CategoryBreakTick Free => CategoryBreakTick.Free;

    /// <summary>Counts one minute of play per minute from minute <paramref name="from"/> and runs a tick after each, as the service does.</summary>
    private static (CategoryBreakState State, List<CategoryBreakAction> Actions) Play(CategoryBreakState state, int from, int minutes,
        CategoryBreakRule? rule = null, CategoryBreakTick? tick = null)
    {
        var actions = new List<CategoryBreakAction>();
        for (var i = 1; i <= minutes; i++)
        {
            var added = CategoryBreakPlanner.AddPlay(rule ?? Games, state, At(from + i), 1);
            actions.AddRange(added.Actions);
            var ticked = CategoryBreakPlanner.Tick(rule ?? Games, added.State, At(from + i), tick ?? Free);
            actions.AddRange(ticked.Actions);
            state = ticked.State;
        }
        return (state, actions);
    }

    private static CategoryBreakState WithPlay(int minutes, double lastPlayAt = 0) =>
        CategoryBreakState.Empty with { PlayMinutes = minutes, LastPlayUtc = At(lastPlayAt) };

    private static CategoryBreakState Running(double startAt = 0, int minutes = 15, bool suspendedAny = false) =>
        CategoryBreakState.Empty with
        {
            LastPlayUtc = At(startAt),
            BreakStartedUtc = At(startAt),
            BreakEndsUtc = At(startAt + minutes),
            SuspendedAny = suspendedAny,
            Warned5 = true,
            Warned1 = true,
        };

    // --- Count the Category Play Time ---

    [Fact]
    public void Game_in_front_for_20_minutes_gives_20()
    {
        // Spec scenario "Game in front".
        Assert.Equal(20, Play(CategoryBreakState.Empty, 0, 20).State.PlayMinutes);
    }

    [Fact]
    public void Sample_of_several_minutes_adds_them_all()
    {
        var state = CategoryBreakPlanner.AddPlay(Games, WithPlay(10, 0), At(3), 3).State;
        Assert.Equal(13, state.PlayMinutes);
        Assert.Equal(At(3), state.LastPlayUtc);
    }

    [Fact]
    public void No_rule_counts_nothing()
    {
        Assert.Equal(0, CategoryBreakPlanner.AddPlay(null, CategoryBreakState.Empty, At(1), 5).State.PlayMinutes);
    }

    [Fact]
    public void Rule_off_counts_nothing()
    {
        var off = Games with { Enabled = false };
        Assert.Equal(0, CategoryBreakPlanner.AddPlay(off, CategoryBreakState.Empty, At(1), 5).State.PlayMinutes);
    }

    [Fact]
    public void Play_during_a_Category_Break_counts_nothing()
    {
        var state = CategoryBreakPlanner.AddPlay(Games, Running(0), At(5), 1).State;
        Assert.Equal(0, state.PlayMinutes);
        Assert.Equal(At(0), state.LastPlayUtc);
    }

    // --- Category Rest ---

    [Fact]
    public void Homework_for_20_minutes_is_a_Category_Rest()
    {
        // Spec scenario "Homework for 20 minutes": no Games play for 20 minutes, the ticks find the Category Rest.
        var state = WithPlay(40, 0);
        for (var m = 1; m <= 20; m++)
            state = CategoryBreakPlanner.Tick(Games, state, At(m), Free).State;
        Assert.Equal(0, state.PlayMinutes);
    }

    [Fact]
    public void Category_Rest_is_found_at_exactly_M_minutes_in_a_tick()
    {
        Assert.Equal(40, CategoryBreakPlanner.Tick(Games, WithPlay(40, 0), At(14.99), Free).State.PlayMinutes);
        Assert.Equal(0, CategoryBreakPlanner.Tick(Games, WithPlay(40, 0), At(15), Free).State.PlayMinutes);
    }

    [Fact]
    public void Short_switch_keeps_the_value()
    {
        // Spec scenario "Short switch": 5 minutes of Study, then Games again.
        var state = WithPlay(40, 0);
        for (var m = 1; m <= 5; m++)
            state = CategoryBreakPlanner.Tick(Games, state, At(m), Free).State;
        state = CategoryBreakPlanner.AddPlay(Games, state, At(6), 1).State;
        Assert.Equal(41, state.PlayMinutes);
    }

    [Fact]
    public void Play_after_a_long_gap_starts_at_the_new_minutes()
    {
        // The service did not tick in the gap (for example sleep): the first sample after it finds the Category Rest.
        var state = CategoryBreakPlanner.AddPlay(Games, WithPlay(40, 0), At(17), 1).State;
        Assert.Equal(1, state.PlayMinutes);
    }

    [Fact]
    public void Gap_that_is_one_minute_short_keeps_the_value()
    {
        // 15 minutes after the last play, a sample of 1 minute: only 14 minutes without play.
        Assert.Equal(41, CategoryBreakPlanner.AddPlay(Games, WithPlay(40, 0), At(15), 1).State.PlayMinutes);
    }

    [Fact]
    public void Sign_out_for_30_minutes_is_a_Category_Rest()
    {
        // Spec scenario "Sign-out and sign-in": no tick sees play, the first tick after the sign-in finds the rest.
        Assert.Equal(0, CategoryBreakPlanner.Tick(Games, WithPlay(40, 0), At(30), Free).State.PlayMinutes);
    }

    [Fact]
    public void Session_Break_shorter_than_M_keeps_the_value()
    {
        // Spec scenario "Session Break shorter than M": a session Break of 10 minutes, M = 15.
        var blocked = new CategoryBreakTick(true, null, null, null, null);
        var state = WithPlay(30, 0);
        for (var m = 1; m <= 10; m++)
            state = CategoryBreakPlanner.Tick(Games, state, At(m), blocked).State;
        state = CategoryBreakPlanner.AddPlay(Games, state, At(11), 1).State;
        Assert.Equal(31, state.PlayMinutes);
    }

    [Fact]
    public void Play_over_midnight_counts_on()
    {
        // Spec scenario "Play over midnight": no reset at the change of the day.
        var evening = new DateTime(2026, 12, 1, 22, 50, 0, DateTimeKind.Utc);
        var state = CategoryBreakState.Empty;
        for (var m = 1; m <= 20; m++)
        {
            state = CategoryBreakPlanner.AddPlay(Games, state, evening.AddMinutes(m), 1).State;
            state = CategoryBreakPlanner.Tick(Games, state, evening.AddMinutes(m), Free).State;
        }
        Assert.Equal(20, state.PlayMinutes);
    }

    // --- Service start ---

    [Fact]
    public void Service_restart_while_the_child_plays_keeps_the_value()
    {
        // Spec scenario "Service restart while the child plays": 20 minutes of down time, the session stays unlocked.
        var boot = At(-120);
        var state = CategoryBreakPlanner.ServiceStart(Games, WithPlay(30, 0), At(20), hasUnlockedSession: true, boot, hasSuspensionRecord: false).State;
        Assert.Equal(At(20), state.LastPlayUtc);
        state = CategoryBreakPlanner.Tick(Games, state, At(20.5), Free).State;
        Assert.Equal(30, state.PlayMinutes);
    }

    [Fact]
    public void PC_off_for_an_hour_is_a_Category_Rest()
    {
        // Spec scenario "PC off for an hour": the PC started after the last play, the child signed in before the service.
        var boot = At(60);
        var state = CategoryBreakPlanner.ServiceStart(Games, WithPlay(30, 0), At(62), hasUnlockedSession: true, boot, hasSuspensionRecord: false).State;
        Assert.Equal(At(0), state.LastPlayUtc);
        Assert.Equal(0, CategoryBreakPlanner.Tick(Games, state, At(62), Free).State.PlayMinutes);
    }

    [Fact]
    public void Service_start_without_an_unlocked_session_counts_the_time_toward_a_rest()
    {
        var state = CategoryBreakPlanner.ServiceStart(Games, WithPlay(30, 0), At(20), hasUnlockedSession: false, At(-120), hasSuspensionRecord: false).State;
        Assert.Equal(At(0), state.LastPlayUtc);
        Assert.Equal(0, CategoryBreakPlanner.Tick(Games, state, At(20), Free).State.PlayMinutes);
    }

    [Fact]
    public void Restart_before_a_Category_Break_keeps_the_value()
    {
        // Spec scenario "Restart before a Category Break".
        var state = CategoryBreakPlanner.ServiceStart(Games, WithPlay(30, 0), At(0.5), hasUnlockedSession: true, At(-120), hasSuspensionRecord: false).State;
        Assert.Equal(30, state.PlayMinutes);
    }

    [Fact]
    public void Restart_during_a_Category_Break_keeps_it_until_its_end()
    {
        // Spec scenario "Restart during a Category Break": a break until minute 15, a restart at minute 4.
        var result = CategoryBreakPlanner.ServiceStart(Games, Running(0), At(4), hasUnlockedSession: true, At(3), hasSuspensionRecord: false);
        Assert.True(result.State.IsBreakRunning(At(4)));
        Assert.Equal(At(15), result.State.BreakEndsUtc);
        Assert.Empty(result.Actions);
    }

    // Change category-break-messages, task 1.3 (design D5): spec category-breaks "Message at the end of a Category Break".

    [Fact]
    public void Restart_without_a_record_sends_no_end_message()
    {
        // Spec scenario "Restart and the game closed": the stop resumed the game and deleted its record.
        var started = CategoryBreakPlanner.ServiceStart(Games, Running(0, suspendedAny: true), At(4), hasUnlockedSession: true, At(-120),
            hasSuspensionRecord: false).State;
        Assert.False(started.SuspendedAny);
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(CategoryBreakPlanner.Tick(Games, started, At(15), Free).Actions));
        Assert.False(end.SuspendedAny);
    }

    [Fact]
    public void Restart_and_a_new_suspension_sends_the_end_message()
    {
        // Spec scenario "Restart and the game suspended again".
        var started = CategoryBreakPlanner.ServiceStart(Games, Running(0, suspendedAny: true), At(4), hasUnlockedSession: true, At(-120),
            hasSuspensionRecord: false).State;
        var suspended = CategoryBreakPlanner.MarkSuspended(started, At(5));
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(CategoryBreakPlanner.Tick(Games, suspended, At(15), Free).Actions));
        Assert.True(end.SuspendedAny);
    }

    [Fact]
    public void Record_after_a_crash_keeps_the_end_message()
    {
        // Spec scenario "Service ended without its stop": the game stayed suspended with its record.
        var started = CategoryBreakPlanner.ServiceStart(Games, Running(0, suspendedAny: true), At(4), hasUnlockedSession: true, At(-120),
            hasSuspensionRecord: true).State;
        Assert.True(started.SuspendedAny);
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(CategoryBreakPlanner.Tick(Games, started, At(15), Free).Actions));
        Assert.True(end.SuspendedAny);
    }

    [Fact]
    public void Record_alone_does_not_make_an_end_message()
    {
        // A record of a break that suspended nothing (it cannot happen, but the flag must not come from the record alone).
        Assert.False(CategoryBreakPlanner.ServiceStart(Games, Running(0), At(4), hasUnlockedSession: true, At(-120),
            hasSuspensionRecord: true).State.SuspendedAny);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Break_that_ended_while_the_service_was_down_follows_the_same_rule(bool hasRecord, bool message)
    {
        var result = CategoryBreakPlanner.ServiceStart(Games, Running(0, suspendedAny: true), At(30), hasUnlockedSession: true, At(-120),
            hasSuspensionRecord: hasRecord);
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(result.Actions));
        Assert.Equal(message, end.SuspendedAny);
    }

    // --- Warnings and start ---

    [Fact]
    public void Five_minute_warning_at_55_of_60()
    {
        // Spec scenario "Five minutes before a Games break".
        var (state, actions) = Play(WithPlay(54, 0), 0, 1);
        Assert.Equal(55, state.PlayMinutes);
        Assert.Equal(5, Assert.IsType<SendCategoryBreakWarning>(Assert.Single(actions)).MinutesLeft);
        Assert.True(state.Warned5);
    }

    [Fact]
    public void Each_warning_goes_out_one_time()
    {
        var (_, actions) = Play(WithPlay(50, 0), 0, 9);
        Assert.Equal([5, 1], actions.OfType<SendCategoryBreakWarning>().Select(w => w.MinutesLeft));
    }

    [Fact]
    public void Category_Break_starts_at_N_with_the_end_after_M()
    {
        // Spec scenario "Games rule": after 60 minutes of play a break of 15 minutes.
        var (state, actions) = Play(CategoryBreakState.Empty, 0, 60);
        var start = Assert.Single(actions.OfType<StartCategoryBreak>());
        Assert.Equal(At(60), start.StartUtc);
        Assert.Equal(At(75), start.EndsUtc);
        Assert.Equal(At(60), state.BreakStartedUtc);
        Assert.False(state.SuspendedAny);
        Assert.Equal([5, 1], actions.OfType<SendCategoryBreakWarning>().Select(w => w.MinutesLeft));
    }

    [Fact]
    public void Category_Break_ends_at_the_Schedule_Window_end()
    {
        // Spec scenario "Break near the end of the evening": the window ends 5 minutes after the start, M = 15.
        var tick = Free with { ScheduleEndUtc = At(5) };
        var result = CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0), tick);
        Assert.Equal(At(5), Assert.IsType<StartCategoryBreak>(Assert.Single(result.Actions)).EndsUtc);

        var ended = CategoryBreakPlanner.Tick(Games, result.State, At(5), Free);
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(ended.Actions));
        Assert.Equal(BreakEndReason.ScheduleEnd, end.Reason);
    }

    [Fact]
    public void Next_morning_has_no_Category_Break_and_no_play()
    {
        // Spec scenario "Next morning": a break that ended at the Schedule Window end yesterday.
        var yesterday = Running(0, 5) with { PlayMinutes = 0 };
        var morning = At(60 * 14);
        var result = CategoryBreakPlanner.Tick(Games, yesterday, morning, Free);
        Assert.False(result.State.HasBreak);
        Assert.Equal(0, result.State.PlayMinutes);
        Assert.Single(result.Actions.OfType<EndCategoryBreak>());
        Assert.Empty(result.Actions.OfType<StartCategoryBreak>());
    }

    [Fact]
    public void Running_Category_Break_continues_while_the_session_is_locked()
    {
        // Spec scenario "Category Break ends during a session Break": the session Break locks; the Category Break ends by its time.
        var locked = new CategoryBreakTick(true, null, null, null, null);
        Assert.Empty(CategoryBreakPlanner.Tick(Games, Running(0), At(10), locked).Actions);
        var ended = CategoryBreakPlanner.Tick(Games, Running(0), At(15), locked);
        Assert.Equal(BreakEndReason.Elapsed, Assert.IsType<EndCategoryBreak>(Assert.Single(ended.Actions)).Reason);
        Assert.False(ended.State.HasBreak);
    }

    [Fact]
    public void End_of_a_Category_Break_sets_the_play_to_0_and_reports_the_suspension()
    {
        var result = CategoryBreakPlanner.Tick(Games, Running(0, suspendedAny: true) with { PlayMinutes = 3 }, At(15), Free);
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(result.Actions));
        Assert.True(end.SuspendedAny);
        Assert.Equal(At(0), end.StartUtc);
        Assert.Equal(0, result.State.PlayMinutes);
        Assert.False(result.State.SuspendedAny);
    }

    [Fact]
    public void Category_Break_without_a_suspension_reports_none()
    {
        // Spec scenario "No game ran": the end message goes out only after a suspension.
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(CategoryBreakPlanner.Tick(Games, Running(0), At(15), Free).Actions));
        Assert.False(end.SuspendedAny);
    }

    [Fact]
    public void Mark_suspended_needs_a_running_Category_Break()
    {
        Assert.True(CategoryBreakPlanner.MarkSuspended(Running(0), At(1)).SuspendedAny);
        Assert.False(CategoryBreakPlanner.MarkSuspended(WithPlay(10), At(1)).SuspendedAny);
    }

    // --- Order with the other limits (design D5) ---

    [Fact]
    public void Session_Break_in_the_same_tick_comes_first()
    {
        // Spec scenario "Session Break and Category Break in the same tick".
        var tick = new CategoryBreakTick(SessionBlocked: true, null, null, null, null);
        var result = CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0.5), tick);
        Assert.Empty(result.Actions);
        Assert.False(result.State.HasBreak);
        Assert.Equal(60, result.State.PlayMinutes);
    }

    [Fact]
    public void Allowance_Time_end_in_the_same_tick_comes_first()
    {
        // Spec scenario "Allowance Time ends": the session limit locks in this tick.
        var tick = new CategoryBreakTick(SessionBlocked: true, MinutesUntilSessionEnd: 0, null, null, null);
        Assert.Empty(CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0.5), tick).Actions);
    }

    [Fact]
    public void Ended_Allowance_Time_under_a_Lock_Deferral_starts_no_Category_Break()
    {
        var tick = new CategoryBreakTick(false, MinutesUntilSessionEnd: 0, null, null, null);
        Assert.Empty(CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0.5), tick).Actions);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void No_Category_Break_starts_within_one_minute_of_the_Schedule_Window_end(int minutesUntilEnd, bool starts)
    {
        var tick = new CategoryBreakTick(false, minutesUntilEnd, null, null, At(minutesUntilEnd));
        var result = CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0), tick);
        Assert.Equal(starts, result.Actions.OfType<StartCategoryBreak>().Any());
    }

    [Fact]
    public void Session_Break_that_comes_first_suppresses_the_warning()
    {
        // Spec scenario "Session Break comes first": 55 of 60, the session Break in 2 minutes.
        var tick = new CategoryBreakTick(false, null, MinutesUntilSessionBreak: 2, null, null);
        Assert.Empty(CategoryBreakPlanner.Tick(Games, WithPlay(55, 0), At(0.5), tick).Actions);
    }

    [Fact]
    public void Games_limit_that_ends_first_suppresses_the_warning()
    {
        // Spec scenario "Games limit ends first": 55 of 60, 3 minutes of the Games Category Limit remain.
        var tick = new CategoryBreakTick(false, null, null, MinutesUntilCategoryLimit: 3, null);
        Assert.Empty(CategoryBreakPlanner.Tick(Games, WithPlay(55, 0), At(0.5), tick).Actions);
    }

    [Fact]
    public void Limit_that_ends_at_the_same_time_as_the_break_suppresses_the_warning()
    {
        var tick = new CategoryBreakTick(false, null, null, MinutesUntilCategoryLimit: 5, null);
        Assert.Empty(CategoryBreakPlanner.Tick(Games, WithPlay(55, 0), At(0.5), tick).Actions);
    }

    [Fact]
    public void Limit_that_ends_later_keeps_the_warning()
    {
        // even-break-pacing D5: the limit must end more than 5 minutes after the Break Point. The stored Break Point is
        // N here, so the plan of the limit does not move it.
        var tick = new CategoryBreakTick(false, 30, 20, MinutesUntilCategoryLimit: 11, null);
        var state = WithPlay(55, 0) with { PlannedPlayMinutes = 60 };
        Assert.Single(CategoryBreakPlanner.Tick(Games, state, At(0.5), tick).Actions.OfType<SendCategoryBreakWarning>());
    }

    [Fact]
    public void Limit_and_break_in_the_same_tick_start_no_Category_Break()
    {
        // Spec scenario "Limit and break together": the Games Category Limit ends in this tick.
        var tick = new CategoryBreakTick(false, null, null, MinutesUntilCategoryLimit: 0, null);
        var result = CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0.5), tick);
        Assert.Empty(result.Actions);
        Assert.False(result.State.HasBreak);
    }

    [Fact]
    public void Limit_that_ended_in_an_earlier_tick_does_not_stop_the_Category_Break()
    {
        // Spec scenario "Game with a longer App Limit": Games is exhausted since an earlier tick (the caller passes null),
        // Minecraft adds play under its App Limit, and the play reaches N.
        var tick = new CategoryBreakTick(false, null, null, MinutesUntilCategoryLimit: null, null);
        Assert.Single(CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0.5), tick).Actions.OfType<StartCategoryBreak>());
    }

    [Fact]
    public void Blocked_start_comes_in_the_first_free_tick()
    {
        var blocked = new CategoryBreakTick(true, null, null, null, null);
        var state = CategoryBreakPlanner.Tick(Games, WithPlay(60, 0), At(0.5), blocked).State;
        Assert.Single(CategoryBreakPlanner.Tick(Games, state, At(1.5), Free).Actions.OfType<StartCategoryBreak>());
    }

    // --- End by the parent ---

    [Fact]
    public void Parent_ends_the_running_Category_Break()
    {
        var (result, outcome) = CategoryBreakPlanner.EndByParent(Games, Running(0, suspendedAny: true), At(5));
        Assert.Equal(ParentEndOutcome.Ended, outcome);
        var end = Assert.IsType<EndCategoryBreak>(Assert.Single(result.Actions));
        Assert.Equal(BreakEndReason.Parent, end.Reason);
        Assert.True(end.SuspendedAny);
        Assert.False(result.State.HasBreak);
        Assert.Equal(0, result.State.PlayMinutes);
    }

    [Fact]
    public void Parent_end_without_a_running_Category_Break_changes_nothing()
    {
        var (result, outcome) = CategoryBreakPlanner.EndByParent(Games, WithPlay(30), At(5));
        Assert.Equal(ParentEndOutcome.NoBreak, outcome);
        Assert.Equal(30, result.State.PlayMinutes);
    }

    [Fact]
    public void Old_button_does_not_end_a_later_Category_Break()
    {
        // Spec scenario "Old button".
        var oldStart = BreakPlanner.ToUnixSeconds(At(-60));
        var (result, outcome) = CategoryBreakPlanner.EndByParent(Games, Running(0), At(5), oldStart);
        Assert.Equal(ParentEndOutcome.OtherBreak, outcome);
        Assert.True(result.State.IsBreakRunning(At(5)));
    }

    [Fact]
    public void Button_with_the_start_ends_its_Category_Break()
    {
        var (_, outcome) = CategoryBreakPlanner.EndByParent(Games, Running(0), At(5), BreakPlanner.ToUnixSeconds(At(0)));
        Assert.Equal(ParentEndOutcome.Ended, outcome);
    }

    // --- Change of the rule ---

    [Fact]
    public void Rule_off_during_a_Category_Break_ends_it()
    {
        // Spec scenario "Rule off during a break".
        var off = Games with { Enabled = false };
        var result = CategoryBreakPlanner.ChangeRule(Games, off, Running(0, suspendedAny: true), At(5));
        Assert.Equal(BreakEndReason.RuleOff, Assert.IsType<EndCategoryBreak>(Assert.Single(result.Actions)).Reason);
        Assert.False(result.State.HasBreak);
        Assert.Empty(CategoryBreakPlanner.Tick(off, result.State, At(6), Free).Actions);
    }

    [Fact]
    public void Rule_removed_resets_the_play()
    {
        var result = CategoryBreakPlanner.ChangeRule(Games, null, WithPlay(40), At(1));
        Assert.Equal(0, result.State.PlayMinutes);
        Assert.Empty(result.Actions);
    }

    [Fact]
    public void Rule_that_went_away_without_a_change_step_ends_the_Category_Break_in_the_tick()
    {
        var result = CategoryBreakPlanner.Tick(null, Running(0), At(5), Free);
        Assert.Equal(BreakEndReason.RuleOff, Assert.IsType<EndCategoryBreak>(Assert.Single(result.Actions)).Reason);
        Assert.False(result.State.HasBreak);
    }

    [Fact]
    public void Rule_on_after_off_starts_at_0()
    {
        var result = CategoryBreakPlanner.ChangeRule(Games with { Enabled = false }, Games, WithPlay(40), At(1));
        Assert.Equal(0, result.State.PlayMinutes);
        Assert.Equal(At(1), result.State.LastPlayUtc);
    }

    [Fact]
    public void New_rule_starts_at_0()
    {
        Assert.Equal(0, CategoryBreakPlanner.ChangeRule(null, Games, WithPlay(40), At(1)).State.PlayMinutes);
    }

    [Fact]
    public void Shorter_N_gives_N_minus_5_and_the_warning()
    {
        // Spec scenario "Shorter N": 40 minutes of play, N from 60 to 30.
        var shorter = Games with { UseMinutes = 30 };
        var state = CategoryBreakPlanner.ChangeRule(Games, shorter, WithPlay(40, 0) with { Warned5 = true }, At(0.5)).State;
        Assert.Equal(25, state.PlayMinutes);
        Assert.False(state.Warned5);

        var tick = CategoryBreakPlanner.Tick(shorter, state, At(0.6), Free);
        Assert.Equal(5, Assert.IsType<SendCategoryBreakWarning>(Assert.Single(tick.Actions)).MinutesLeft);

        var (_, actions) = Play(tick.State, 0, 5, shorter);
        Assert.Single(actions.OfType<StartCategoryBreak>());
    }

    [Fact]
    public void Longer_N_keeps_a_smaller_value()
    {
        Assert.Equal(20, CategoryBreakPlanner.ChangeRule(Games, Games with { UseMinutes = 90 }, WithPlay(20), At(0.5)).State.PlayMinutes);
    }

    [Fact]
    public void New_M_does_not_move_a_running_Category_Break()
    {
        var result = CategoryBreakPlanner.ChangeRule(Games, Games with { BreakMinutes = 30 }, Running(0), At(5));
        Assert.Equal(At(15), result.State.BreakEndsUtc);
        Assert.Empty(result.Actions);
    }

    // --- Bonus Minutes and Grace Requests ---

    [Fact]
    public void Nothing_but_play_and_the_parent_changes_a_running_Category_Break()
    {
        // Spec scenario "Bonus during a Category Break": the Bonus Minutes of the tick change no running break.
        var state = Running(0);
        for (var m = 1; m < 15; m++)
            state = CategoryBreakPlanner.Tick(Games, state, At(m), Free with { MinutesUntilCategoryLimit = 60, Day = "d", BonusMinutes = 30 }).State;
        Assert.True(state.IsBreakRunning(At(14.9)));
        Assert.Equal(At(15), state.BreakEndsUtc);
    }
}
