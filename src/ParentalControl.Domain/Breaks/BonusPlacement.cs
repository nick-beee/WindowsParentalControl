namespace ParentalControl.Domain.Breaks;

/// <summary>
/// Where the Bonus Minutes go in a Break Plan (change <c>bonus-into-current-block</c>, design D1 to D4). New Bonus Minutes
/// go into the current block: they move the Break Point of the cycle later by their minutes. They never add a Break and
/// never move a Break earlier. The planner of the session and the planner of the Category Breaks use the same rule.
/// </summary>
public static class BonusPlacement
{
    /// <summary>The Bonus Minutes of a planner step.</summary>
    /// <param name="Unseen">The Bonus Minutes of today that no Break Point has yet.</param>
    /// <param name="InCycle">The Bonus Minutes that the Break Point of the cycle already has.</param>
    public readonly record struct Split(int Unseen, int InCycle)
    {
        /// <summary>All the Bonus Minutes that the Break Point of the cycle gets.</summary>
        public int Total => Unseen + InCycle;
    }

    /// <summary>
    /// The Bonus Minutes of a planner step (design D2). Without a cap (no daily allowance below 1440 minutes, or no
    /// Category Limit that has not ended) the Bonus Minutes change no Break Point: both parts are 0. A state from before
    /// the change (a stored Break Point without a bonus day) counts today's Bonus Minutes as seen, because its plan
    /// already had them. On another day the seen Bonus Minutes and the Bonus Minutes of the cycle count as 0.
    /// </summary>
    /// <param name="storedDay">The bonus day of the state, or null.</param>
    /// <param name="storedSeen">The seen Bonus Minutes of the state.</param>
    /// <param name="storedInCycle">The Bonus Minutes in the Break Point of the cycle of the state.</param>
    /// <param name="hasStoredPoint">The state has a Break Point.</param>
    /// <param name="day">The day of the tick (never null; an empty text in a test without a day).</param>
    /// <param name="bonusMinutes">Today's Bonus Minutes.</param>
    /// <param name="capped">The plan has a cap: the remaining Allowance Time or the remaining Category Limit.</param>
    public static Split Of(string? storedDay, int storedSeen, int storedInCycle, bool hasStoredPoint, string day,
        int bonusMinutes, bool capped)
    {
        if (!capped) return new Split(0, 0);
        var bonus = Math.Max(0, bonusMinutes);
        int seen, inCycle;
        if (storedDay is null && hasStoredPoint)
            (seen, inCycle) = (bonus, 0);
        else if (storedDay == day || storedDay is null)
            (seen, inCycle) = (Math.Max(0, storedSeen), Math.Max(0, storedInCycle));
        else
            (seen, inCycle) = (0, 0);
        return new Split(Math.Max(0, bonus - seen), inCycle);
    }

    /// <summary>
    /// The Break Point of a new plan in a cycle with Bonus Minutes (design D3): the plan of the time without the Bonus
    /// Minutes of the cycle, plus these Bonus Minutes. <paramref name="allowance"/> and <paramref name="window"/> are the
    /// use of the cycle plus the remaining time (with all Bonus Minutes), as for <see cref="BreakPacing.Plan"/>. The Bonus
    /// Minutes use time of the Schedule Window too, so the window of the plan is shorter by them.
    /// </summary>
    public static int NewBreakPoint(int useMinutes, int breakMinutes, int usedMinutes, int? allowance, int? window, int bonus)
    {
        var pace = BreakPacing.Plan(useMinutes, breakMinutes, allowance - bonus, window - bonus);
        return BreakPacing.BreakPoint(useMinutes, Math.Max(0, usedMinutes - bonus), pace) + bonus;
    }
}
