namespace ParentalControl.Domain.Breaks;

/// <summary>
/// The Break Countdown (change <c>widget-break-countdown</c>, design D2): the seconds until the next Break starts, for
/// the status answer of the Agent Channel. It uses the same Break Point and the same end-of-day rule as
/// <see cref="BreakPlanner.Tick"/>, so it never promises a Break that the planner does not start. It is a read only: it
/// stores nothing and changes no Break.
/// </summary>
public static class BreakCountdown
{
    /// <summary>
    /// The seconds until the next Break starts, or null if no Break comes before the end of the day.
    /// </summary>
    /// <param name="rule">The effective Break Rule: the stored rule, off on a day with Breaks Off Today.</param>
    /// <param name="state">The break state of the user.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="tick">The inputs of the next break tick (the plan basis, the remaining Allowance Time and the
    /// Schedule Window end).</param>
    /// <param name="secondsSinceCount">The seconds since the service last counted the minutes of the session. The
    /// service counts Continuous Use in whole minutes, so the countdown takes off at most 59 of them, as for the
    /// remaining time.</param>
    public static int? SecondsUntilBreak(BreakRule rule, BreakState state, DateTime nowUtc, BreakTick tick, int secondsSinceCount)
    {
        if (!rule.Enabled || state.IsBreakRunning(nowUtc)) return null;

        // A stored Break whose end is past: the next planner step ends it and starts a new cycle at 0.
        if (state.HasBreak) state = state.ResetCycle();

        // The Allowance Time or the Schedule Window already ended: the lock of the day comes, no Break.
        if (tick.MinutesUntilOtherLock is 0) return null;

        var point = BreakPlanner.WithBreakPoint(rule, state, tick).PlannedUseMinutes!.Value;
        var minutesLeft = point - state.ContinuousUseMinutes;

        // The same rule as BreakPlanner.Tick (even-break-pacing, design D5): the day ends at the Break Point, before it,
        // or at most 5 minutes after it, so no Break starts.
        if (tick.MinutesUntilOtherLock is { } other && other <= Math.Max(0, minutesLeft) + BreakPacing.EndMarginMinutes)
            return null;

        return Math.Max(0, minutesLeft * 60 - Math.Clamp(secondsSinceCount, 0, 59));
    }
}
