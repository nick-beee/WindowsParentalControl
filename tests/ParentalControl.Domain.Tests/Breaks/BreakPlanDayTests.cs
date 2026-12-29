using ParentalControl.Domain.Breaks;

namespace ParentalControl.Domain.Tests.Breaks;

/// <summary>
/// Days of use through <see cref="BreakPlanner"/>, minute by minute, as the service counts and ticks (change
/// <c>even-break-pacing</c>, spec deltas of <c>usage-breaks</c>).
/// </summary>
public class BreakPlanDayTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 14, 0, 0, DateTimeKind.Utc);

    private static DateTime At(double minutes) => T0.AddMinutes(minutes);

    /// <summary>The result of a simulated day: the blocks of use, the warnings and the state at the end.</summary>
    private sealed record Day(List<int> Blocks, List<(int Use, int MinutesLeft)> Warnings, BreakState State);

    /// <summary>
    /// Simulates a day: the child uses the PC from minute 0 without a Rest until the Allowance Time or the Schedule
    /// Window ends. <paramref name="bonusAt"/> adds Bonus Minutes at a minute of the day: the allowance grows, but the
    /// basis of the plan does not change (bonus-into-current-block, design D1).
    /// </summary>
    private static Day Simulate(BreakRule rule, int? allowance, int? windowEndMinute = null,
        (int Minute, int Bonus)? bonusAt = null, BreakState? start = null, int usedBefore = 0)
    {
        var state = start ?? BreakState.Empty;
        var blocks = new List<int>();
        var warnings = new List<(int, int)>();
        var used = usedBefore;
        var bonus = 0;
        for (var minute = 1; minute <= 1440; minute++)
        {
            var now = At(minute);
            if (bonusAt is { } b && b.Minute == minute)
                bonus += b.Bonus;
            if (windowEndMinute is { } windowEnd && minute > windowEnd) break;

            // The minute that ends a Break is still a minute of the Break: the use starts after it.
            if (state.IsBreakRunning(now) || state.IsBreakRunning(At(minute - 1)))
            {
                state = BreakPlanner.Tick(rule, state, now, Tick(false, allowance, used, windowEndMinute, minute, bonus)).State;
                continue;
            }
            if (allowance is { } limit && used >= limit + bonus) break;

            state = BreakPlanner.CountMinutes(rule, state, now, 1).State;
            used++;
            var result = BreakPlanner.Tick(rule, state, now, Tick(true, allowance, used, windowEndMinute, minute, bonus));
            foreach (var action in result.Actions)
            {
                if (action is SendBreakWarning w) warnings.Add((state.ContinuousUseMinutes, w.MinutesLeft));
                if (action is StartBreak) blocks.Add(state.ContinuousUseMinutes);
            }
            state = result.State;
        }
        if (state.ContinuousUseMinutes > 0 && !state.IsBreakRunning(At(1440))) blocks.Add(state.ContinuousUseMinutes);
        return new Day(blocks, warnings, state);
    }

    /// <summary>The tick inputs of the service: the basis has the daily allowance without the Bonus Minutes.</summary>
    private static BreakTick Tick(bool unlocked, int? daily, int used, int? windowEndMinute, int minute, int bonus = 0)
    {
        int? allowanceLeft = daily is { } t ? Math.Max(0, t + bonus - used) : null;
        int? windowLeft = windowEndMinute is { } end ? Math.Max(0, end - minute) : null;
        int? other = (allowanceLeft, windowLeft) switch
        {
            ({ } a, { } w) => Math.Min(a, w),
            ({ } a, null) => a,
            (null, { } w) => w,
            _ => null,
        };
        return new BreakTick(unlocked, false, other, windowEndMinute is { } e ? At(e) : null,
            MinutesUntilAllowanceEnd: allowanceLeft, MinutesUntilWindowCap: windowLeft,
            PlanBasis: $"2026-12-08|{daily?.ToString() ?? "-"}|{windowEndMinute?.ToString() ?? "-"}",
            Day: "2026-12-08", BonusMinutes: bonus);
    }

    private static readonly BreakRule Rule45 = new(true, 45, 10);

    [Fact]
    public void Allowance120With45Gives3BlocksOf40()
    {
        var day = Simulate(Rule45, 120);
        Assert.Equal([40, 40, 40], day.Blocks);
    }

    [Fact]
    public void Allowance120With45WarnsAt35And39()
    {
        var day = Simulate(Rule45, 120);
        Assert.Equal([(35, 5), (39, 1), (35, 5), (39, 1)], day.Warnings);
    }

    [Fact]
    public void Allowance180With45Gives4BlocksOf45() => Assert.Equal([45, 45, 45, 45], Simulate(Rule45, 180).Blocks);

    [Fact]
    public void Allowance90With45Gives2BlocksOf45() => Assert.Equal([45, 45], Simulate(Rule45, 90).Blocks);

    [Fact]
    public void Allowance100With30Gives4BlocksOf25() => Assert.Equal([25, 25, 25, 25], Simulate(new BreakRule(true, 30, 10), 100).Blocks);

    [Fact]
    public void Allowance130With45Gives44And43And43() => Assert.Equal([44, 43, 43], Simulate(Rule45, 130).Blocks);

    [Fact]
    public void VmCheckValues30With20Give2BlocksOf15() => Assert.Equal([15, 15], Simulate(new BreakRule(true, 20, 5), 30).Blocks);

    [Fact]
    public void NoAllowanceCapGivesBlocksOfN()
    {
        var day = Simulate(Rule45, null, windowEndMinute: 200);
        // 45 + 10 + 45 + 10 + 45 + 10 = 165; the fourth block runs to the window end at 200 (35 minutes, no Break).
        Assert.Equal([45, 45, 45, 35], day.Blocks);
    }

    [Fact]
    public void PartOfTheDayUsedGives2BlocksOf45() =>
        Assert.Equal([45, 45], Simulate(Rule45, 120, usedBefore: 30).Blocks);

    [Fact]
    public void EveningWindowGives34And33And33()
    {
        // Window 18:00–20:00 (120 minutes), allowance 120, 45/10.
        var day = Simulate(Rule45, 120, windowEndMinute: 120);
        Assert.Equal([34, 33, 33], day.Blocks);
    }

    [Fact]
    public void WindowWithEnoughTimeGivesBlocksOf40() =>
        Assert.Equal([40, 40, 40], Simulate(Rule45, 120, windowEndMinute: 360).Blocks);

    // --- bonus-into-current-block: Bonus Minutes go into the current block ---

    private static readonly BreakRule Rule60 = new(true, 60, 15);

    [Fact]
    public void UserCaseBonusAtMinute2GivesBlocksOf75And60()
    {
        // Spec scenario "Bonus early in the first block" (the report of the user, 2026-12-29): 120 minutes, 60/15, +15 at
        // minute 2. Before the change: T = 135 gave 3 blocks of 45 and the countdown 43.
        var day = Simulate(Rule60, 120, bonusAt: (2, 15));
        Assert.Equal([75, 60], day.Blocks);
        Assert.Equal((70, 5), day.Warnings[0]);
    }

    [Fact]
    public void UserCaseCountdownIs73AfterTheBonus()
    {
        var state = BreakState.Empty with { LastUseUtc = At(0) };
        state = BreakPlanner.Tick(Rule60, state, At(0), Tick(true, 120, 0, null, 0)).State;
        Assert.Equal(60, state.PlannedUseMinutes);
        state = BreakPlanner.CountMinutes(Rule60, state, At(2), 2).State;
        state = BreakPlanner.Tick(Rule60, state, At(2), Tick(true, 120, 2, null, 2, bonus: 15)).State;
        Assert.Equal(75, state.PlannedUseMinutes);
        Assert.Equal(73 * 60, BreakCountdown.SecondsUntilBreak(Rule60, state, At(2), Tick(true, 120, 2, null, 2, bonus: 15), 0));
    }

    [Fact]
    public void BonusOneMinuteBeforeABreakMovesItLater()
    {
        // Spec scenario "Bonus before a Break": 90 minutes, 45/10, +30 at 44 of 45 minutes.
        var day = Simulate(Rule45, 90, bonusAt: (44, 30));
        Assert.Equal([75, 45], day.Blocks);
    }

    [Fact]
    public void SixtyBonusMinutesInOneBlockGiveABlockOf120()
    {
        // Accepted by the user: a block with Bonus Minutes can be longer than N.
        var day = Simulate(Rule60, 120, bonusAt: (2, 60));
        Assert.Equal([120, 60], day.Blocks);
    }

    [Fact]
    public void BonusEarlyInABlockMovesTheBreakPointLater()
    {
        // 30 Bonus Minutes at 20 of 40 minutes: the Break Point is 70. The next plan has 80 minutes: 2 blocks of 40.
        var day = Simulate(Rule45, 120, bonusAt: (20, 30));
        Assert.Equal([70, 40, 40], day.Blocks);
        Assert.Equal((65, 5), day.Warnings[0]);
    }

    [Fact]
    public void BonusLateInABlockMovesTheBreakPointLater()
    {
        var day = Simulate(Rule45, 120, bonusAt: (34, 30));
        Assert.Equal([70, 40, 40], day.Blocks);
        Assert.Equal((65, 5), day.Warnings[0]);
    }

    [Fact]
    public void BonusAfterTheWarningMovesTheBreakAndGivesNewWarnings()
    {
        // The 5-minute warning went out at 35. The bonus at 37 moves the Break to 70, and the warnings come again.
        var day = Simulate(Rule45, 120, bonusAt: (37, 30));
        Assert.Equal([70, 40, 40], day.Blocks);
        Assert.Equal([(35, 5), (65, 5), (69, 1)], day.Warnings.Take(3).ToList());
    }

    [Fact]
    public void BonusDuringABreakGoesIntoTheNextBlock()
    {
        // The first Break runs from minute 40 to 50. +30 at minute 45: the second block is 40 + 30.
        var day = Simulate(Rule45, 120, bonusAt: (45, 30));
        Assert.Equal([40, 70, 40], day.Blocks);
    }

    [Fact]
    public void BonusInTheLastBlockGivesNoBreak()
    {
        // Blocks 40, 40; the third block starts at minute 101. +30 at minute 110: the block is 70, without a Break.
        var day = Simulate(Rule45, 120, bonusAt: (110, 30));
        Assert.Equal([40, 40, 70], day.Blocks);
        Assert.Equal(4, day.Warnings.Count);
    }

    [Fact]
    public void BonusInTheLastBlockOfTheUserCaseGivesNoBreak()
    {
        // 120 minutes, 60/15: the second block starts at minute 76. +15 at minute 100 makes it 75 minutes, without a Break.
        var day = Simulate(Rule60, 120, bonusAt: (100, 15));
        Assert.Equal([60, 75], day.Blocks);
    }

    [Fact]
    public void ANewBasisKeepsTheBonusOfTheCycle()
    {
        // Point 75 with 15 Bonus Minutes of the cycle. The Schedule Window end moves (a new basis, no warning): the new plan
        // puts the 15 minutes into the new Break Point again, so no Break comes earlier.
        var state = BreakState.Empty with
        {
            ContinuousUseMinutes = 10, LastUseUtc = At(10), PlannedUseMinutes = 75, PlanBasis = "2026-12-08|120|-",
            BonusDay = "2026-12-08", BonusSeenMinutes = 15, CycleBonusMinutes = 15,
        };
        var tick = new BreakTick(true, false, 125, null, MinutesUntilAllowanceEnd: 125, MinutesUntilWindowCap: 600,
            PlanBasis: "2026-12-08|120|22:00", Day: "2026-12-08", BonusMinutes: 15);
        var next = BreakPlanner.WithBreakPoint(Rule60, state, tick);
        Assert.Equal(75, next.PlannedUseMinutes);
        Assert.Equal(15, next.CycleBonusMinutes);
    }

    [Fact]
    public void ALowerBonusKeepsTheBreakPoint()
    {
        var state = BreakState.Empty with
        {
            ContinuousUseMinutes = 10, PlannedUseMinutes = 75, PlanBasis = "b", BonusDay = "d", BonusSeenMinutes = 15, CycleBonusMinutes = 15,
        };
        var next = BreakPlanner.WithBreakPoint(Rule60, state, new BreakTick(true, false, 100, null, 100, PlanBasis: "b", Day: "d", BonusMinutes: 5));
        Assert.Equal(75, next.PlannedUseMinutes);
        Assert.Equal(5, next.BonusSeenMinutes);
    }

    [Fact]
    public void ANewDayCountsTheBonusAsNew()
    {
        var state = BreakState.Empty with { BonusDay = "2026-12-07", BonusSeenMinutes = 30, LastUseUtc = At(0) };
        var next = BreakPlanner.WithBreakPoint(Rule60, state,
            new BreakTick(true, false, 135, null, 135, PlanBasis: "2026-12-08|120|-", Day: "2026-12-08", BonusMinutes: 15));
        Assert.Equal(75, next.PlannedUseMinutes);
        Assert.Equal(("2026-12-08", 15, 15), (next.BonusDay, next.BonusSeenMinutes, next.CycleBonusMinutes));
    }

    [Fact]
    public void AStateFromBeforeTheChangeCountsTheBonusAsSeen()
    {
        // A stored point without a bonus day: its plan already had today's Bonus Minutes, so they are not new. The basis
        // of the old format differs, so the cycle gets a new plan of all the remaining time (T = 135: 3 × 45), as before.
        var state = BreakState.Empty with { ContinuousUseMinutes = 10, PlannedUseMinutes = 45, PlanBasis = "2026-12-08|135|-" };
        var next = BreakPlanner.WithBreakPoint(Rule60, state,
            new BreakTick(true, false, 125, null, 125, PlanBasis: "2026-12-08|120|-", Day: "2026-12-08", BonusMinutes: 15));
        Assert.Equal(45, next.PlannedUseMinutes);
        Assert.Equal(15, next.BonusSeenMinutes);
        Assert.Equal(0, next.CycleBonusMinutes);
    }

    [Fact]
    public void WithoutAnAllowanceCapTheBonusMovesNothing()
    {
        var state = BreakState.Empty with { ContinuousUseMinutes = 10, PlannedUseMinutes = 60, PlanBasis = "2026-12-08|-|-" };
        var next = BreakPlanner.WithBreakPoint(Rule60, state,
            new BreakTick(true, false, null, null, null, PlanBasis: "2026-12-08|-|-", Day: "2026-12-08", BonusMinutes: 15));
        Assert.Equal(60, next.PlannedUseMinutes);
    }

    [Fact]
    public void ResetCycleKeepsTheSeenBonus()
    {
        var state = BreakState.Empty with
        {
            ContinuousUseMinutes = 20, PlannedUseMinutes = 75, BonusDay = "d", BonusSeenMinutes = 15, CycleBonusMinutes = 15,
        };
        var reset = state.ResetCycle();
        Assert.Equal(("d", 15, 0), (reset.BonusDay, reset.BonusSeenMinutes, reset.CycleBonusMinutes));
        Assert.Equal(15, state.ClearPlan().CycleBonusMinutes);
        // A cycle without use keeps its Bonus Minutes: none of them were used.
        Assert.Equal(15, (state with { ContinuousUseMinutes = 0 }).ResetCycle().CycleBonusMinutes);
    }

    [Fact]
    public void ShortRestKeepsTheBreakPoint()
    {
        var tick = Tick(true, 120, 0, 120, 0);
        var state = BreakPlanner.Tick(Rule45, BreakState.Empty with { LastUseUtc = At(0) }, At(0), tick).State;
        Assert.Equal(34, state.PlannedUseMinutes);

        // 10 minutes of use, then a lock of 3 minutes: the window has 3 minutes less, but the basis is the same.
        state = state with { ContinuousUseMinutes = 10, LastUseUtc = At(10) };
        state = BreakPlanner.RestStart(Rule45, state, At(10)).State;
        state = BreakPlanner.RestEnd(Rule45, state, At(13)).State;
        state = BreakPlanner.Tick(Rule45, state, At(13), Tick(true, 120, 10, 120, 13)).State;
        Assert.Equal(34, state.PlannedUseMinutes);
    }

    [Fact]
    public void NewDayGivesANewPlan()
    {
        var state = BreakState.Empty with { ContinuousUseMinutes = 10, PlannedUseMinutes = 40, PlanBasis = "2026-12-08|120|-" };
        var tick = new BreakTick(true, false, 120, null, MinutesUntilAllowanceEnd: 120, PlanBasis: "2026-12-09|120|-");
        // T = 10 + 120 = 130 → 44.
        Assert.Equal(44, BreakPlanner.Tick(Rule45, state, At(0), tick).State.PlannedUseMinutes);
    }

    [Fact]
    public void StateFromBeforeTheChangeWithAWarningKeepsN()
    {
        var state = BreakState.Empty with { ContinuousUseMinutes = 41, Warned5 = true };
        var tick = new BreakTick(true, false, 79, null, MinutesUntilAllowanceEnd: 79, PlanBasis: "b");
        Assert.Equal(45, BreakPlanner.Tick(Rule45, state, At(0), tick).State.PlannedUseMinutes);
    }

    [Fact]
    public void NewNClearsThePlan()
    {
        var state = BreakState.Empty with { ContinuousUseMinutes = 40, PlannedUseMinutes = 44, PlanBasis = "b", Warned5 = true };
        var changed = BreakPlanner.ChangeRule(new BreakRule(true, 60, 10), new BreakRule(true, 30, 10), state, At(0)).State;
        Assert.Equal(25, changed.ContinuousUseMinutes);
        Assert.Null(changed.PlannedUseMinutes);
        Assert.False(changed.Warned5);

        // Spec scenario "Shorter N": the next tick gives the Break 5 minutes later, with the warning.
        var tick = new BreakTick(true, false, 200, null, MinutesUntilAllowanceEnd: 200, PlanBasis: "b");
        var result = BreakPlanner.Tick(new BreakRule(true, 30, 10), changed, At(0), tick);
        Assert.Equal(30, result.State.PlannedUseMinutes);
        Assert.Equal(5, Assert.IsType<SendBreakWarning>(Assert.Single(result.Actions)).MinutesLeft);
    }

    [Fact]
    public void NewMClearsThePlanOnlyBeforeAWarning()
    {
        var state = BreakState.Empty with { ContinuousUseMinutes = 20, PlannedUseMinutes = 34, PlanBasis = "b" };
        Assert.Null(BreakPlanner.ChangeRule(Rule45, Rule45 with { BreakMinutes = 5 }, state, At(0)).State.PlannedUseMinutes);
        var warned = state with { ContinuousUseMinutes = 30, Warned5 = true };
        Assert.Equal(34, BreakPlanner.ChangeRule(Rule45, Rule45 with { BreakMinutes = 5 }, warned, At(0)).State.PlannedUseMinutes);
    }

    [Fact]
    public void ResetCycleClearsThePlan()
    {
        var state = BreakState.Empty with { ContinuousUseMinutes = 20, PlannedUseMinutes = 34, PlanBasis = "b" };
        var reset = state.ResetCycle();
        Assert.Null(reset.PlannedUseMinutes);
        Assert.Null(reset.PlanBasis);
    }

    [Fact]
    public void LastBlockGetsNoWarning()
    {
        var day = Simulate(Rule45, 120);
        // Two Breaks, each with two warnings; none in the third block.
        Assert.Equal(4, day.Warnings.Count);
    }
}
