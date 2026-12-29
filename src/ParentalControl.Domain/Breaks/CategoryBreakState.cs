namespace ParentalControl.Domain.Breaks;

/// <summary>
/// The stored state of one Restricted User and App Category (table <c>category_break_state</c>). All times are UTC.
/// </summary>
/// <param name="PlayMinutes">The Category Play Time: whole minutes of Category Usage since the last Category Rest or Category Break.</param>
/// <param name="LastPlayUtc">The time of the last sample that added Category Play Time, or the service start (design D3).</param>
/// <param name="BreakStartedUtc">The start of the stored Category Break, or null.</param>
/// <param name="BreakEndsUtc">The end of the stored Category Break, or null. It runs while the time is before this value.</param>
/// <param name="SuspendedAny">The running Category Break suspended at least one process (the end message goes out only then).</param>
/// <param name="Warned5">The 5-minute warning of this cycle went out.</param>
/// <param name="Warned1">The 1-minute warning of this cycle went out.</param>
/// <param name="PlannedPlayMinutes">The Break Point of this cycle (even-break-pacing, design D7), or null until the next
/// tick computes it.</param>
/// <param name="PlanBasis">The basis of <paramref name="PlannedPlayMinutes"/>: the day and the Category Limit without its
/// Bonus Minutes. A new basis gives a new plan.</param>
/// <param name="BonusDay">The day (yyyy-MM-dd of the Control Time Zone) of <paramref name="BonusSeenMinutes"/>, or null
/// for a state from before the change <c>bonus-into-current-block</c>.</param>
/// <param name="BonusSeenMinutes">The Bonus Minutes of <paramref name="BonusDay"/> that the planner already put into a
/// Break Point. On another day the planner counts 0.</param>
/// <param name="CycleBonusMinutes">The Bonus Minutes in the Break Point of this cycle. A new plan in the same cycle puts
/// them into the new Break Point again.</param>
public sealed record CategoryBreakState(
    int PlayMinutes,
    DateTime? LastPlayUtc,
    DateTime? BreakStartedUtc,
    DateTime? BreakEndsUtc,
    bool SuspendedAny,
    bool Warned5,
    bool Warned1,
    int? PlannedPlayMinutes = null,
    string? PlanBasis = null,
    string? BonusDay = null,
    int BonusSeenMinutes = 0,
    int CycleBonusMinutes = 0)
{
    public static CategoryBreakState Empty { get; } = new(0, null, null, null, false, false, false);

    /// <summary>True if a Category Break is stored, also if its end time is already past.</summary>
    public bool HasBreak => BreakEndsUtc is not null;

    /// <summary>True if a Category Break is stored and its end time is after <paramref name="nowUtc"/>.</summary>
    public bool IsBreakRunning(DateTime nowUtc) => BreakEndsUtc is { } end && nowUtc < end;

    /// <summary>
    /// The state after a Category Rest or a Category Break: no play, no break, no warning, no plan and no Bonus Minutes in
    /// the cycle (a cycle without use keeps them). The time of the last play and the seen Bonus Minutes stay.
    /// </summary>
    public CategoryBreakState ResetCycle() => this with
    {
        PlayMinutes = 0,
        BreakStartedUtc = null,
        BreakEndsUtc = null,
        SuspendedAny = false,
        Warned5 = false,
        Warned1 = false,
        PlannedPlayMinutes = null,
        PlanBasis = null,
        // A cycle without use (for example the gap check of the first minute after a Break) used none of its Bonus Minutes.
        CycleBonusMinutes = PlayMinutes == 0 ? CycleBonusMinutes : 0,
    };

    /// <summary>The state without the plan of the cycle: the next tick computes it again. The Bonus Minutes of the cycle stay.</summary>
    public CategoryBreakState ClearPlan() => this with { PlannedPlayMinutes = null, PlanBasis = null };
}
