namespace ParentalControl.Domain.Breaks;

/// <summary>A thing that the service must do after a step of <see cref="CategoryBreakPlanner"/>.</summary>
public abstract record CategoryBreakAction;

/// <summary>Send the Category Break warning with the minutes of Category Play Time that remain before the Category Break.</summary>
public sealed record SendCategoryBreakWarning(int MinutesLeft) : CategoryBreakAction;

/// <summary>Send the start message and write the event. The suspension planner then suspends the processes of the category.</summary>
public sealed record StartCategoryBreak(DateTime StartUtc, DateTime EndsUtc) : CategoryBreakAction;

/// <summary>
/// A Category Break ended. Write the event. The suspension planner resumes the processes of the category in the same tick.
/// <see cref="SuspendedAny"/> is true if the Category Break suspended a process: only then the end message goes out.
/// </summary>
public sealed record EndCategoryBreak(BreakEndReason Reason, DateTime StartUtc, bool SuspendedAny) : CategoryBreakAction;

/// <summary>The result of a planner step: the new state (to store) and the actions (to run after the store).</summary>
public sealed record CategoryBreakResult(CategoryBreakState State, IReadOnlyList<CategoryBreakAction> Actions);

/// <summary>
/// The input of a tick for one Restricted User and App Category: what comes before a Category Break (design D5; spec
/// "The session limits and the session Break come first", "A Category Limit comes first").
/// </summary>
/// <param name="SessionBlocked">The Allowance Time or the Schedule Window locked a session of the user in this tick, the
/// session Break locked in this tick, or a session Break runs.</param>
/// <param name="MinutesUntilSessionEnd">The minutes until the Allowance Time or the Schedule Window ends (the earlier), or
/// null without a limit. 0 if one of them already ended (also while a Lock Deferral keeps the session unlocked).</param>
/// <param name="MinutesUntilSessionBreak">The minutes of Continuous Use until the next session Break, or null if the
/// session Break Rule is off.</param>
/// <param name="MinutesUntilCategoryLimit">The minutes until the Category Limit of this category ends today (without App
/// Limits): 0 if it ends in this tick. Null if the category has no limit, or if the limit already ended in an earlier tick
/// (then only an exe with a longer App Limit can still add play time, and its Category Break applies).</param>
/// <param name="ScheduleEndUtc">The end of today's Schedule Window, or null without a schedule.</param>
/// <param name="PlanBasis">The basis of the Break Plan: the day and the Category Limit without its Bonus Minutes. A new
/// basis gives a new plan (even-break-pacing, design D4, D7). Null: the basis never changes.</param>
/// <param name="Day">Today in the Control Time Zone (yyyy-MM-dd): the day of <paramref name="BonusMinutes"/>. Null in a
/// test without days.</param>
/// <param name="BonusMinutes">Today's Bonus Minutes of the Category Limit, 0 without a Category Limit
/// (bonus-into-current-block, design D2).</param>
public readonly record struct CategoryBreakTick(
    bool SessionBlocked,
    int? MinutesUntilSessionEnd,
    int? MinutesUntilSessionBreak,
    int? MinutesUntilCategoryLimit,
    DateTime? ScheduleEndUtc,
    string? PlanBasis = null,
    string? Day = null,
    int BonusMinutes = 0)
{
    /// <summary>A tick without a limit, a schedule and a session Break.</summary>
    public static CategoryBreakTick Free { get; } = new(false, null, null, null, null);
}

/// <summary>
/// The pure logic of the Category Breaks of one Restricted User and App Category (change <c>category-breaks</c>, design
/// D2, D3, D5, D8, D13): the count of the Category Play Time, the Category Rest, the warnings, the start and the end of a
/// Category Break, the end by the parent and the change of the Category Break Rule. A null rule is a category without a
/// rule; it acts as a rule that is off. All times are UTC. The planner does no I/O.
/// Each step first ends a stored Category Break whose end time is past, so that no step works on an old Category Break.
/// </summary>
public static class CategoryBreakPlanner
{
    /// <summary>
    /// The margin before and after the end of the Allowance Time or the Schedule Window in which no Category Break starts
    /// (spec "The session limits and the session Break come first").
    /// </summary>
    public const int SessionEndMarginMinutes = 1;

    /// <summary>
    /// Adds the whole minutes of Category Usage of one Session Probe sample (the only caller is the probe host, next to
    /// <c>UsageLedger.AddCategory</c>). A gap of M minutes or more since the last play before these minutes is a Category
    /// Rest. Nothing counts without a rule that is on, or while a Category Break runs.
    /// </summary>
    public static CategoryBreakResult AddPlay(CategoryBreakRule? rule, CategoryBreakState state, DateTime nowUtc, int minutes)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        if (rule is not { Enabled: true } || minutes <= 0 || settled.IsBreakRunning(nowUtc))
            return new CategoryBreakResult(settled, actions);

        if (settled.LastPlayUtc is { } last && (nowUtc - last).TotalMinutes - minutes >= rule.BreakMinutes)
            settled = settled.ResetCycle();

        settled = settled with { PlayMinutes = settled.PlayMinutes + minutes, LastPlayUtc = nowUtc };
        return new CategoryBreakResult(settled, actions);
    }

    /// <summary>
    /// The service starts (design D3). If the PC did not start after the last play and a session of the user is unlocked,
    /// the down time counts neither as play nor as a Category Rest: the last play becomes now. Else the time since the last
    /// play counts toward a Category Rest. A running Category Break continues until its stored end.
    /// </summary>
    /// <param name="hasSuspensionRecord">
    /// A suspension record of the reason "category break" of this user and category is still there. The stop of the
    /// service resumes each process and deletes its record, so a suspension from before the start counts for the end
    /// message only if its record stayed, for example after a crash (change <c>category-break-messages</c>, design D5).
    /// </param>
    public static CategoryBreakResult ServiceStart(CategoryBreakRule? rule, CategoryBreakState state, DateTime nowUtc,
        bool hasUnlockedSession, DateTime bootUtc, bool hasSuspensionRecord)
    {
        state = state with { SuspendedAny = state.SuspendedAny && hasSuspensionRecord };
        var (settled, actions) = Settle(rule, state, nowUtc);
        if (settled.IsBreakRunning(nowUtc))
            return new CategoryBreakResult(settled, actions);

        if (hasUnlockedSession && settled.LastPlayUtc is { } last && bootUtc <= last)
            settled = settled with { LastPlayUtc = nowUtc };
        return new CategoryBreakResult(settled, actions);
    }

    /// <summary>
    /// The tick of one Restricted User and App Category: ends a Category Break at its end time (or because the rule is
    /// off), finds a Category Rest, sends the warnings and starts a Category Break when the Category Play Time reaches the Break
    /// Point (even-break-pacing). A running Category Break continues while the session is locked (design D5).
    /// </summary>
    public static CategoryBreakResult Tick(CategoryBreakRule? rule, CategoryBreakState state, DateTime nowUtc, CategoryBreakTick tick)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        var list = actions.ToList();

        if (rule is not { Enabled: true })
        {
            // A rule that went away without a change step (for example a policy apply): end its Category Break.
            if (settled.IsBreakRunning(nowUtc))
                list.Add(new EndCategoryBreak(BreakEndReason.RuleOff, settled.BreakStartedUtc!.Value, settled.SuspendedAny));
            return new CategoryBreakResult(settled.HasBreak || settled.PlayMinutes != 0 ? settled.ResetCycle() : settled, list);
        }

        if (settled.IsBreakRunning(nowUtc))
            return new CategoryBreakResult(settled, list);

        if (settled.LastPlayUtc is { } last && nowUtc - last >= TimeSpan.FromMinutes(rule.BreakMinutes) && settled.PlayMinutes != 0)
            settled = settled.ResetCycle();

        // The session limits and the session Break come first: no start and no warning in a tick in which they lock or
        // run, or within the margin of the end of the Allowance Time or the Schedule Window.
        if (tick.SessionBlocked || tick.MinutesUntilSessionEnd is { } sessionEnd && sessionEnd <= SessionEndMarginMinutes)
            return new CategoryBreakResult(settled, list);

        settled = WithBreakPoint(rule, settled, tick);
        var minutesLeft = settled.PlannedPlayMinutes!.Value - settled.PlayMinutes;

        // A limit or a session Break that comes at the same time as the Category Break or before it: its own warnings and
        // its own stop come instead.
        var otherFirst = OtherFirst(tick, Math.Max(0, minutesLeft));

        if (minutesLeft <= 0)
        {
            if (otherFirst)
                return new CategoryBreakResult(settled, list);

            var end = nowUtc.AddMinutes(rule.BreakMinutes);
            if (tick.ScheduleEndUtc is { } scheduleEnd && scheduleEnd > nowUtc && scheduleEnd < end)
                end = scheduleEnd;

            settled = settled with
            {
                BreakStartedUtc = nowUtc,
                BreakEndsUtc = end,
                SuspendedAny = false,
                Warned5 = true,
                Warned1 = true,
            };
            list.Add(new StartCategoryBreak(nowUtc, end));
            return new CategoryBreakResult(settled, list);
        }

        if (!otherFirst)
        {
            if (minutesLeft <= CategoryBreakRule.LastWarningMinutes && !settled.Warned1)
            {
                settled = settled with { Warned5 = true, Warned1 = true };
                list.Add(new SendCategoryBreakWarning(minutesLeft));
            }
            else if (minutesLeft <= CategoryBreakRule.FirstWarningMinutes && !settled.Warned5)
            {
                settled = settled with { Warned5 = true };
                list.Add(new SendCategoryBreakWarning(minutesLeft));
            }
        }

        return new CategoryBreakResult(settled, list);
    }

    /// <summary>
    /// The basis of the Break Plan of a category (design D4, D7): the day and the Category Limit without its Bonus Minutes
    /// (bonus-into-current-block, design D1). A reached limit that no longer stops the play (<paramref name="limitEnded"/>)
    /// is a basis of its own: the Break Point becomes N.
    /// </summary>
    public static string PlanBasis(string day, int? limitMinutes, bool limitEnded) =>
        $"{day}|{limitMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}{(limitEnded ? "|ended" : "")}";

    /// <summary>
    /// The state with the Break Point of the cycle (even-break-pacing, design D4, D7; bonus-into-current-block, design D2,
    /// D3). A stored point with the same basis stays; after a warning of the cycle it stays also with a new basis. New
    /// Bonus Minutes move a stored point later by their minutes and clear the warnings. Else the point comes from the Break
    /// Plan of the Category Play Time and the remaining Category Limit without the Bonus Minutes of the cycle (N without a
    /// limit), at least 5 minutes ahead and at most N, plus these Bonus Minutes.
    /// </summary>
    public static CategoryBreakState WithBreakPoint(CategoryBreakRule rule, CategoryBreakState state, CategoryBreakTick tick)
    {
        var day = tick.Day ?? "";
        var bonus = BonusPlacement.Of(state.BonusDay, state.BonusSeenMinutes, state.CycleBonusMinutes,
            state.PlannedPlayMinutes is not null, day, tick.BonusMinutes, tick.MinutesUntilCategoryLimit is not null);
        var seen = state with { BonusDay = day, BonusSeenMinutes = Math.Max(0, tick.BonusMinutes), PlanBasis = tick.PlanBasis };

        // A warning from before even-break-pacing promised N (a state without a stored point).
        int? kept = state.PlannedPlayMinutes is { } stored && (state.PlanBasis == tick.PlanBasis || state.Warned5) ? stored
            : state.PlannedPlayMinutes is null && state.Warned5 ? rule.UseMinutes
            : null;
        if (kept is { } point)
        {
            var moved = seen with { PlannedPlayMinutes = point + bonus.Unseen, CycleBonusMinutes = bonus.Total };
            return bonus.Unseen > 0 ? moved with { Warned5 = false, Warned1 = false } : moved;
        }

        var played = state.PlayMinutes;
        var planned = BonusPlacement.NewBreakPoint(rule.UseMinutes, rule.BreakMinutes, played,
            played + tick.MinutesUntilCategoryLimit, null, bonus.Total);
        return seen with { PlannedPlayMinutes = planned, CycleBonusMinutes = bonus.Total };
    }

    /// <summary>The Category Break suspended a process: the end message goes out at its end.</summary>
    public static CategoryBreakState MarkSuspended(CategoryBreakState state, DateTime nowUtc) =>
        state.IsBreakRunning(nowUtc) ? state with { SuspendedAny = true } : state;

    /// <summary>
    /// The parent ends the running Category Break. With <paramref name="expectedStartUnixSeconds"/> (a Telegram button or
    /// a Server Command with a start), only the Category Break with that start ends. The Category Play Time becomes 0.
    /// </summary>
    public static (CategoryBreakResult Result, ParentEndOutcome Outcome) EndByParent(
        CategoryBreakRule? rule, CategoryBreakState state, DateTime nowUtc, long? expectedStartUnixSeconds = null)
    {
        var (settled, actions) = Settle(rule, state, nowUtc);
        if (!settled.IsBreakRunning(nowUtc))
            return (new CategoryBreakResult(settled, actions), ParentEndOutcome.NoBreak);

        var start = settled.BreakStartedUtc!.Value;
        if (expectedStartUnixSeconds is { } expected && expected != BreakPlanner.ToUnixSeconds(start))
            return (new CategoryBreakResult(settled, actions), ParentEndOutcome.OtherBreak);

        var list = actions.ToList();
        list.Add(new EndCategoryBreak(BreakEndReason.Parent, start, settled.SuspendedAny));
        return (new CategoryBreakResult(settled.ResetCycle(), list), ParentEndOutcome.Ended);
    }

    /// <summary>
    /// The parent changes the Category Break Rule (null: removed). Off or removed ends a running Category Break and sets
    /// the Category Play Time to 0. On after off starts at 0. A new N gives the Category Play Time min(value, N − 5) and
    /// resets the warnings, so that the 5-minute warning comes before the Category Break. A new M does not move a running
    /// Category Break.
    /// </summary>
    public static CategoryBreakResult ChangeRule(CategoryBreakRule? oldRule, CategoryBreakRule? newRule, CategoryBreakState state,
        DateTime nowUtc)
    {
        var (settled, actions) = Settle(oldRule, state, nowUtc);
        var list = actions.ToList();

        if (newRule is not { Enabled: true })
        {
            if (settled.IsBreakRunning(nowUtc))
                list.Add(new EndCategoryBreak(BreakEndReason.RuleOff, settled.BreakStartedUtc!.Value, settled.SuspendedAny));
            return new CategoryBreakResult(settled.ResetCycle(), list);
        }

        if (oldRule is not { Enabled: true })
            return new CategoryBreakResult(settled.ResetCycle() with { LastPlayUtc = nowUtc }, list);

        if (newRule.UseMinutes != oldRule.UseMinutes)
        {
            var cap = Math.Max(0, newRule.UseMinutes - CategoryBreakRule.FirstWarningMinutes);
            settled = settled.ClearPlan() with
            {
                PlayMinutes = Math.Min(settled.PlayMinutes, cap),
                Warned5 = false,
                Warned1 = false,
            };
        }

        return new CategoryBreakResult(settled, list);
    }

    private static bool OtherFirst(CategoryBreakTick tick, int minutesLeft) =>
        tick.MinutesUntilSessionEnd is { } sessionEnd && sessionEnd <= minutesLeft
        || tick.MinutesUntilSessionBreak is { } sessionBreak && sessionBreak <= minutesLeft
        // even-break-pacing, design D5: no Category Break when the Category Limit ends at most 5 minutes after it.
        || tick.MinutesUntilCategoryLimit is { } limit && limit <= minutesLeft + BreakPacing.EndMarginMinutes;

    /// <summary>Ends a stored Category Break whose end time is past. The Category Play Time becomes 0.</summary>
    private static (CategoryBreakState State, IReadOnlyList<CategoryBreakAction> Actions) Settle(
        CategoryBreakRule? rule, CategoryBreakState state, DateTime nowUtc)
    {
        if (!state.HasBreak || state.IsBreakRunning(nowUtc))
            return (state, Array.Empty<CategoryBreakAction>());

        var start = state.BreakStartedUtc ?? state.BreakEndsUtc!.Value;
        var end = state.BreakEndsUtc!.Value;
        var reason = rule is not null && end < start.AddMinutes(rule.BreakMinutes) ? BreakEndReason.ScheduleEnd : BreakEndReason.Elapsed;
        return (state.ResetCycle(), new CategoryBreakAction[] { new EndCategoryBreak(reason, start, state.SuspendedAny) });
    }
}
