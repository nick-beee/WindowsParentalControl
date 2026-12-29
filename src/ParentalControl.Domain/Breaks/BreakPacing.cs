namespace ParentalControl.Domain.Breaks;

/// <summary>
/// A Break Plan: <see cref="Blocks"/> blocks for <see cref="PlayMinutes"/> minutes, with a Break between two blocks.
/// The first blocks have <see cref="BlockMinutes"/> minutes; the others are at most 1 minute shorter.
/// <see cref="BonusMinutes"/> are today's Bonus Minutes on top of the blocks (change <c>bonus-into-current-block</c>,
/// design D5): they go into the current block and add no block and no Break.
/// </summary>
public sealed record BreakPace(int Blocks, int BlockMinutes, int PlayMinutes, int BonusMinutes = 0)
{
    /// <summary>The number of Breaks of the plan: one between two blocks.</summary>
    public int Breaks => Blocks - 1;

    /// <summary>The minutes of the day: the blocks and the Bonus Minutes.</summary>
    public int DayMinutes => PlayMinutes + BonusMinutes;

    /// <summary>The length of the shortest block (the remainder goes to the first blocks).</summary>
    public int ShortestBlockMinutes => PlayMinutes / Blocks;
}

/// <summary>
/// The pure rule of the Break Plan (change <c>even-break-pacing</c>, design D1, D3, D5, D8). N of a Break Rule is the
/// longest block. The plan divides the time T into k = ceil(T / N) blocks of ceil(T / k) minutes. The Schedule Window
/// caps the plan only if the blocks and the Breaks between them do not fit before its end.
/// </summary>
public static class BreakPacing
{
    /// <summary>
    /// No Break and no break warning if the Allowance Time, the Schedule Window or the Category Limit ends this many
    /// minutes or less after the Break Point (design D5).
    /// </summary>
    public const int EndMarginMinutes = 5;

    /// <summary>A daily allowance of this many minutes or more is no cap: the Break Point is N.</summary>
    public const int NoAllowanceCapMinutes = 1440;

    /// <summary>A Schedule Window that ends at this time of day or later is no cap of the plan.</summary>
    public static TimeOnly NoWindowCapEnd { get; } = new(23, 59);

    /// <summary>
    /// The Break Plan of the time from the start of a cycle.
    /// </summary>
    /// <param name="useMinutes">N of the rule: the longest block.</param>
    /// <param name="breakMinutes">M of the rule: the length of a Break, which uses time of the Schedule Window.</param>
    /// <param name="allowance">The use of the cycle plus the remaining Allowance Time (or Category Limit); null without
    /// a cap. Null gives null: the Break Point is N.</param>
    /// <param name="window">The use of the cycle plus the minutes to the Schedule Window end; null without a cap.</param>
    /// <returns>The plan, or null if there is no cap or no time.</returns>
    public static BreakPace? Plan(int useMinutes, int breakMinutes, int? allowance, int? window)
    {
        if (allowance is not { } a || useMinutes <= 0) return null;
        var n = useMinutes;
        var m = Math.Max(0, breakMinutes);

        int total, blocks;
        var allowanceBlocks = CeilDiv(Math.Max(a, 0), n);
        if (window is not { } w || a + (allowanceBlocks - 1) * m <= w)
        {
            total = a;
            blocks = allowanceBlocks;
        }
        else
        {
            // The window cuts the plan of the allowance: the smallest k for which the k blocks and k − 1 Breaks fit.
            blocks = 1;
            total = Math.Min(a, w);
            while (total > blocks * n)
            {
                blocks++;
                total = Math.Min(a, w - (blocks - 1) * m);
            }
        }

        if (total <= 0 || blocks <= 0) return null;
        return new BreakPace(blocks, CeilDiv(total, blocks), total);
    }

    /// <summary>
    /// The plan of a whole day for the web admin (design D8): the blocks and Breaks of the daily allowance without the
    /// Bonus Minutes, and the Schedule Window from its start to its end, shorter by the Bonus Minutes. Today's Bonus
    /// Minutes go into a block and add no block and no Break (bonus-into-current-block, design D5). Null for a rule that is
    /// off, a daily allowance of <see cref="NoAllowanceCapMinutes"/> or more, or no time.
    /// </summary>
    public static BreakPace? DayPlan(bool enabled, int useMinutes, int breakMinutes, int? dailyMinutes, int bonusMinutes,
        TimeOnly? scheduleStart, TimeOnly? scheduleEnd)
    {
        if (!enabled || AllowanceCap(dailyMinutes, 0) is not { } allowance) return null;
        var bonus = Math.Max(0, bonusMinutes);
        int? window = null;
        if (scheduleStart is { } start && scheduleEnd is { } end && end < NoWindowCapEnd)
            window = end > start ? (int)(end - start).TotalMinutes : 0;
        return Plan(useMinutes, breakMinutes, allowance, window - bonus) is { } pace ? pace with { BonusMinutes = bonus } : null;
    }

    /// <summary>
    /// The plan of a whole day of a category with a Category Limit: the blocks of the limit without the Bonus Minutes,
    /// with the Bonus Minutes on top (bonus-into-current-block, design D5). Null without a Category Limit.
    /// </summary>
    /// <param name="limitMinutes">Today's Category Limit without the Bonus Minutes, or null.</param>
    /// <param name="bonusMinutes">Today's Bonus Minutes.</param>
    public static BreakPace? CategoryDayPlan(bool enabled, int useMinutes, int breakMinutes, int? limitMinutes, int bonusMinutes = 0) =>
        enabled && limitMinutes is { } limit && Plan(useMinutes, breakMinutes, limit, null) is { } pace
            ? pace with { BonusMinutes = Math.Max(0, bonusMinutes) }
            : null;

    /// <summary>
    /// The daily allowance with today's Bonus Minutes, or null if there is no allowance or it is
    /// <see cref="NoAllowanceCapMinutes"/> or more (design D2).
    /// </summary>
    public static int? AllowanceCap(int? dailyMinutes, int bonusMinutes) =>
        dailyMinutes is { } daily && daily < NoAllowanceCapMinutes ? daily + Math.Max(0, bonusMinutes) : null;

    /// <summary>
    /// The Break Point of a new plan inside a cycle (design D4): the plan (or N without one), at least
    /// <paramref name="usedMinutes"/> + <see cref="BreakRule.FirstWarningMinutes"/> so that the 5-minute warning comes
    /// first, and at most N.
    /// </summary>
    public static int BreakPoint(int useMinutes, int usedMinutes, BreakPace? pace)
    {
        var planned = pace?.BlockMinutes ?? useMinutes;
        var earliest = Math.Min(useMinutes, usedMinutes + BreakRule.FirstWarningMinutes);
        return Math.Min(useMinutes, Math.Max(planned, earliest));
    }

    private static int CeilDiv(int value, int divisor) => value <= 0 ? 0 : (value + divisor - 1) / divisor;
}
