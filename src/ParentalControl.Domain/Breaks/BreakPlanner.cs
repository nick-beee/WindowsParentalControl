namespace ParentalControl.Domain.Breaks;

/// <summary>The reason why a Break ends. <see cref="BreakPlanner.ReasonText"/> gives the text of the event <c>BREAK_ENDED</c>.</summary>
public enum BreakEndReason
{
    Elapsed,
    ScheduleEnd,
    Parent,
    RuleOff,
}

/// <summary>A thing that the service must do after a planner step.</summary>
public abstract record BreakAction;

/// <summary>Send the break warning with the minutes of use that remain before the Break.</summary>
public sealed record SendBreakWarning(int MinutesLeft) : BreakAction;

/// <summary>Send the break start message, then lock the session with the Enforced Workstation Lock.</summary>
public sealed record StartBreak(DateTime StartUtc, DateTime EndsUtc) : BreakAction;

/// <summary>A Break ended. Write the event. The service does not unlock the session.</summary>
public sealed record EndBreak(BreakEndReason Reason, DateTime StartUtc) : BreakAction;

/// <summary>The session shows as unlocked during a Break: send the running message and lock the session again.</summary>
public sealed record LockAgain(DateTime EndsUtc) : BreakAction;

/// <summary>The result of a planner step: the new state (to store) and the actions (to run after the store).</summary>
public sealed record BreakResult(BreakState State, IReadOnlyList<BreakAction> Actions);

/// <summary>The input of a tick for one Restricted User.</summary>
/// <param name="SessionUnlocked">A session of the user shows as unlocked after the checks of the Allowance Time and the Schedule Window.</param>
/// <param name="OtherLockInThisTick">The Allowance Time or the Schedule Window locked a session of the user in this tick.</param>
/// <param name="MinutesUntilOtherLock">The minutes until the Allowance Time or the Schedule Window ends, or null without a limit.</param>
/// <param name="ScheduleEndUtc">The end of today's Schedule Window, or null without a schedule.</param>
/// <param name="MinutesUntilAllowanceEnd">The remaining Allowance Time (with today's Bonus Minutes), or null without a
/// daily allowance below 1440 minutes: then there is no Break Plan (even-break-pacing, design D2), and the Bonus Minutes
/// move no Break Point.</param>
/// <param name="MinutesUntilWindowCap">The minutes until today's Schedule Window end, or null if the window ends at 23:59
/// or later or there is no schedule (design D3).</param>
/// <param name="PlanBasis">The basis of the plan: the day, the allowance without its Bonus Minutes and the window end. A
/// new basis gives a new plan (design D4). Null: the basis never changes.</param>
/// <param name="Day">Today in the Control Time Zone (yyyy-MM-dd): the day of <paramref name="BonusMinutes"/>. Null in a
/// test without days.</param>
/// <param name="BonusMinutes">Today's Bonus Minutes (bonus-into-current-block, design D2).</param>
public readonly record struct BreakTick(
    bool SessionUnlocked,
    bool OtherLockInThisTick,
    int? MinutesUntilOtherLock,
    DateTime? ScheduleEndUtc,
    int? MinutesUntilAllowanceEnd = null,
    int? MinutesUntilWindowCap = null,
    string? PlanBasis = null,
    string? Day = null,
    int BonusMinutes = 0);

/// <summary>The result of an end of a Break by the parent.</summary>
public enum ParentEndOutcome
{
    /// <summary>The Break ended.</summary>
    Ended,

    /// <summary>No Break runs.</summary>
    NoBreak,

    /// <summary>A Break runs, but it is not the Break of the button.</summary>
    OtherBreak,
}

/// <summary>
/// The pure logic of the Breaks: the count of Continuous Use, the Rest, the warnings, the start and the end of a Break,
/// the end by the parent and the change of the Break Rule. All times are UTC. The planner does no I/O.
/// Each step first ends a stored Break whose end time is past, so that no step works on an old Break.
/// </summary>
public static class BreakPlanner
{
    /// <summary>Adds counted minutes of unlocked use. A gap of M minutes or more since the last use is a Rest.</summary>
    public static BreakResult CountMinutes(BreakRule rule, BreakState state, DateTime nowUtc, int minutes)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        if (!rule.Enabled || minutes <= 0 || settled.IsBreakRunning(nowUtc))
            return new BreakResult(settled, actions);

        if (settled.LastUseUtc is { } last && (nowUtc - last).TotalMinutes - minutes >= rule.BreakMinutes)
            settled = settled.ResetCycle();

        settled = settled with
        {
            ContinuousUseMinutes = settled.ContinuousUseMinutes + minutes,
            LastUseUtc = nowUtc,
        };
        return new BreakResult(settled, actions);
    }

    /// <summary>A Rest starts: a session that was unlocked locks, signs out or sleeps.</summary>
    public static BreakResult RestStart(BreakRule rule, BreakState state, DateTime nowUtc)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        return new BreakResult(settled with { LastUseUtc = nowUtc }, actions);
    }

    /// <summary>
    /// A Rest ends: an accepted unlock, a sign-in or a wake. A Rest of M minutes or more sets Continuous Use to 0.
    /// The time of the last use becomes the end of the Rest.
    /// </summary>
    public static BreakResult RestEnd(BreakRule rule, BreakState state, DateTime nowUtc)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        if (settled.IsBreakRunning(nowUtc))
            return new BreakResult(settled, actions);

        if (settled.LastUseUtc is { } last && nowUtc - last >= TimeSpan.FromMinutes(rule.BreakMinutes))
            settled = settled.ResetCycle();

        return new BreakResult(settled with { LastUseUtc = nowUtc }, actions);
    }

    /// <summary>
    /// The service starts. If the PC started after the last use, the PC was off, and the time since the last use is a Rest.
    /// Else, with an unlocked session, the down time counts neither as use nor as a Rest.
    /// Else, the Rest started at the last use.
    /// </summary>
    public static BreakResult ServiceStart(BreakRule rule, BreakState state, DateTime nowUtc, bool hasUnlockedSession, DateTime bootUtc)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        if (settled.IsBreakRunning(nowUtc))
            return new BreakResult(settled, actions);

        var pcWasOff = settled.LastUseUtc is { } last && bootUtc > last;
        if (pcWasOff)
        {
            if (!hasUnlockedSession) return new BreakResult(settled, actions);
            var ended = RestEnd(rule, settled, nowUtc);
            return new BreakResult(ended.State, actions.Concat(ended.Actions).ToList());
        }

        return hasUnlockedSession
            ? new BreakResult(settled with { LastUseUtc = nowUtc }, actions)
            : new BreakResult(settled, actions);
    }

    /// <summary>
    /// The tick of one Restricted User: ends a Break at its end time, locks an unlocked session during a Break again,
    /// sends the warnings and starts a Break when Continuous Use reaches N.
    /// </summary>
    public static BreakResult Tick(BreakRule rule, BreakState state, DateTime nowUtc, BreakTick tick)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        var list = actions.ToList();

        if (settled.IsBreakRunning(nowUtc))
        {
            if (tick.SessionUnlocked) list.Add(new LockAgain(settled.BreakEndsUtc!.Value));
            return new BreakResult(settled, list);
        }

        // No Break starts when the Allowance Time or the Schedule Window already ended, also if a Lock Deferral keeps
        // the session unlocked for a short time (widget-shows-schedule-lock-after-break, design D3). The lock of the
        // day applies instead, and a Break would only run past the Schedule Window end.
        if (!rule.Enabled || !tick.SessionUnlocked || tick.OtherLockInThisTick || tick.MinutesUntilOtherLock is 0)
            return new BreakResult(settled, list);

        settled = WithBreakPoint(rule, settled, tick);
        var minutesLeft = settled.PlannedUseMinutes!.Value - settled.ContinuousUseMinutes;

        // The Allowance Time or the Schedule Window ends at the Break Point, before it, or at most 5 minutes after it
        // (even-break-pacing, design D5): its own warnings and its own lock come instead, and no short block follows.
        var otherLockFirst = tick.MinutesUntilOtherLock is { } other && other <= Math.Max(0, minutesLeft) + BreakPacing.EndMarginMinutes;

        if (minutesLeft <= 0)
        {
            if (otherLockFirst)
                return new BreakResult(settled, list);

            var end = nowUtc.AddMinutes(rule.BreakMinutes);
            if (tick.ScheduleEndUtc is { } scheduleEnd && scheduleEnd > nowUtc && scheduleEnd < end)
                end = scheduleEnd;

            settled = settled with { BreakStartedUtc = nowUtc, BreakEndsUtc = end, Warned5 = true, Warned1 = true };
            list.Add(new StartBreak(nowUtc, end));
            return new BreakResult(settled, list);
        }

        if (!otherLockFirst)
        {
            if (minutesLeft <= BreakRule.LastWarningMinutes && !settled.Warned1)
            {
                settled = settled with { Warned5 = true, Warned1 = true };
                list.Add(new SendBreakWarning(minutesLeft));
            }
            else if (minutesLeft <= BreakRule.FirstWarningMinutes && !settled.Warned5)
            {
                settled = settled with { Warned5 = true };
                list.Add(new SendBreakWarning(minutesLeft));
            }
        }

        return new BreakResult(settled, list);
    }

    /// <summary>
    /// The state with the Break Point of the cycle (even-break-pacing, design D4; bonus-into-current-block, design D2, D3).
    /// A stored point with the same basis stays. After a warning of the cycle, the stored point stays also with a new
    /// basis, so the promise to the child holds. New Bonus Minutes move a stored point later by their minutes and clear
    /// the warnings, so that new warnings come before the later Break. Else the point comes from the Break Plan of the
    /// remaining time without the Bonus Minutes of the cycle, at least 5 minutes ahead and at most N, plus these Bonus
    /// Minutes. Bonus Minutes never add a Break and never move a Break earlier.
    /// </summary>
    public static BreakState WithBreakPoint(BreakRule rule, BreakState state, BreakTick tick)
    {
        var day = tick.Day ?? "";
        var bonus = BonusPlacement.Of(state.BonusDay, state.BonusSeenMinutes, state.CycleBonusMinutes,
            state.PlannedUseMinutes is not null, day, tick.BonusMinutes, tick.MinutesUntilAllowanceEnd is not null);
        var seen = state with { BonusDay = day, BonusSeenMinutes = Math.Max(0, tick.BonusMinutes), PlanBasis = tick.PlanBasis };

        // A warning from before even-break-pacing promised N (a state without a stored point).
        int? kept = state.PlannedUseMinutes is { } stored && (state.PlanBasis == tick.PlanBasis || state.Warned5) ? stored
            : state.PlannedUseMinutes is null && state.Warned5 ? rule.UseMinutes
            : null;
        if (kept is { } point)
        {
            var moved = seen with { PlannedUseMinutes = point + bonus.Unseen, CycleBonusMinutes = bonus.Total };
            return bonus.Unseen > 0 ? moved with { Warned5 = false, Warned1 = false } : moved;
        }

        var used = state.ContinuousUseMinutes;
        var planned = BonusPlacement.NewBreakPoint(rule.UseMinutes, rule.BreakMinutes, used,
            used + tick.MinutesUntilAllowanceEnd, used + tick.MinutesUntilWindowCap, bonus.Total);
        return seen with { PlannedUseMinutes = planned, CycleBonusMinutes = bonus.Total };
    }

    /// <summary>The Break Point of the state: the stored one, or N before the first tick of the cycle.</summary>
    public static int BreakPoint(BreakRule rule, BreakState state) => state.PlannedUseMinutes ?? rule.UseMinutes;

    /// <summary>
    /// The parent ends the running Break. With <paramref name="expectedStartUnixSeconds"/> (a Telegram button),
    /// only the Break with that start ends. The session stays locked.
    /// </summary>
    public static (BreakResult Result, ParentEndOutcome Outcome) EndByParent(
        BreakRule rule, BreakState state, DateTime nowUtc, long? expectedStartUnixSeconds = null)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        if (!settled.IsBreakRunning(nowUtc))
            return (new BreakResult(settled, actions), ParentEndOutcome.NoBreak);

        var start = settled.BreakStartedUtc!.Value;
        if (expectedStartUnixSeconds is { } expected && expected != ToUnixSeconds(start))
            return (new BreakResult(settled, actions), ParentEndOutcome.OtherBreak);

        var list = actions.ToList();
        list.Add(new EndBreak(BreakEndReason.Parent, start));
        return (new BreakResult(settled.ResetCycle(), list), ParentEndOutcome.Ended);
    }

    /// <summary>
    /// The parent changes the Break Rule. Off ends a running Break and resets the state. On after off starts at 0.
    /// A new N gives Continuous Use = min(value, N − 5), resets the warnings and the plan. A new M does not move a running
    /// Break; it resets the plan if no warning of the cycle went out.
    /// </summary>
    public static BreakResult ChangeRule(BreakRule oldRule, BreakRule newRule, BreakState state, DateTime nowUtc)
    {
        var (settled, actions) = Settle(oldRule, state, nowUtc);
        var list = actions.ToList();

        if (!newRule.Enabled)
        {
            if (settled.IsBreakRunning(nowUtc))
                list.Add(new EndBreak(BreakEndReason.RuleOff, settled.BreakStartedUtc!.Value));
            return new BreakResult(settled.ResetCycle(), list);
        }

        if (!oldRule.Enabled)
            return new BreakResult(settled.ResetCycle(), list);

        if (newRule.UseMinutes != oldRule.UseMinutes)
        {
            var cap = Math.Max(0, newRule.UseMinutes - BreakRule.FirstWarningMinutes);
            settled = settled.ClearPlan() with
            {
                ContinuousUseMinutes = Math.Min(settled.ContinuousUseMinutes, cap),
                Warned5 = false,
                Warned1 = false,
            };
        }
        else if (newRule.BreakMinutes != oldRule.BreakMinutes && !settled.Warned5)
        {
            // even-break-pacing, design D4: M changes the plan under a Schedule Window cap; a promised Break stays.
            settled = settled.ClearPlan();
        }

        return new BreakResult(settled, list);
    }

    /// <summary>The whole minutes from now to the end, rounded up. A past end gives 0.</summary>
    public static int MinutesLeft(DateTime nowUtc, DateTime endUtc)
    {
        var minutes = (endUtc - nowUtc).TotalMinutes;
        return minutes <= 0 ? 0 : (int)Math.Ceiling(minutes - 1e-9);
    }

    public static long ToUnixSeconds(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    /// <summary>The detail text of the event <c>BREAK_ENDED</c>.</summary>
    public static string ReasonText(BreakEndReason reason) => reason switch
    {
        BreakEndReason.Elapsed => "elapsed",
        BreakEndReason.ScheduleEnd => "schedule end",
        BreakEndReason.Parent => "parent",
        BreakEndReason.RuleOff => "rule off",
        _ => reason.ToString(),
    };

    /// <summary>Ends a stored Break whose end time is past. Continuous Use becomes 0.</summary>
    private static (BreakState State, IReadOnlyList<BreakAction> Actions) Settle(BreakRule rule, BreakState state, DateTime nowUtc)
    {
        if (!state.HasBreak || state.IsBreakRunning(nowUtc))
            return (state, Array.Empty<BreakAction>());

        var start = state.BreakStartedUtc ?? state.BreakEndsUtc!.Value;
        var end = state.BreakEndsUtc!.Value;
        var reason = end < start.AddMinutes(rule.BreakMinutes) ? BreakEndReason.ScheduleEnd : BreakEndReason.Elapsed;
        return (state.ResetCycle(), new BreakAction[] { new EndBreak(reason, start) });
    }
}
