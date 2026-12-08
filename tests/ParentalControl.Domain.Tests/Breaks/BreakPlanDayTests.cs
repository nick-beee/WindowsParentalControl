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
    /// Window ends. <paramref name="bonusAt"/> adds Bonus Minutes at a minute of the day (the allowance grows and the basis
    /// of the plan changes).
    /// </summary>
    private static Day Simulate(BreakRule rule, int? allowance, int? windowEndMinute = null,
        (int Minute, int Bonus)? bonusAt = null, BreakState? start = null, int usedBefore = 0)
    {
        var state = start ?? BreakState.Empty;
        var blocks = new List<int>();
        var warnings = new List<(int, int)>();
        var used = usedBefore;
        var total = allowance;
        for (var minute = 1; minute <= 1440; minute++)
        {
            var now = At(minute);
            if (bonusAt is { } bonus && bonus.Minute == minute && total is { } t)
                total = t + bonus.Bonus;
            if (windowEndMinute is { } windowEnd && minute > windowEnd) break;

            // The minute that ends a Break is still a minute of the Break: the use starts after it.
            if (state.IsBreakRunning(now) || state.IsBreakRunning(At(minute - 1)))
            {
                state = BreakPlanner.Tick(rule, state, now, Tick(false, total, used, windowEndMinute, minute)).State;
                continue;
            }
            if (total is { } limit && used >= limit) break;

            state = BreakPlanner.CountMinutes(rule, state, now, 1).State;
            used++;
            var result = BreakPlanner.Tick(rule, state, now, Tick(true, total, used, windowEndMinute, minute));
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

    private static BreakTick Tick(bool unlocked, int? total, int used, int? windowEndMinute, int minute)
    {
        int? allowanceLeft = total is { } t ? Math.Max(0, t - used) : null;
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
            PlanBasis: $"2026-12-08|{total?.ToString() ?? "-"}|{windowEndMinute?.ToString() ?? "-"}");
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

    [Fact]
    public void BonusEarlyInABlockGivesANewPlan()
    {
        // Spec scenario "Bonus early in a block": 30 Bonus Minutes at 20 of 40 minutes give T = 150, k = 4, 38 minutes.
        var day = Simulate(Rule45, 120, bonusAt: (20, 30));
        Assert.Equal(38, day.Blocks[0]);
        Assert.Equal((33, 5), day.Warnings[0]);
        Assert.Equal(150, day.Blocks.Sum());
        Assert.Equal(4, day.Blocks.Count);
    }

    [Fact]
    public void BonusLateInABlockKeepsFiveMinutesOfWarning()
    {
        // At 34 of 40 minutes, no warning went out. +10 gives T = 130 → 44; +30 gives T = 150 → 38, clamped to 39.
        var day = Simulate(Rule45, 120, bonusAt: (34, 30));
        Assert.Equal(39, day.Blocks[0]);
        Assert.Equal((34, 5), day.Warnings[0]);
    }

    [Fact]
    public void BonusAfterTheWarningKeepsTheBreakPoint()
    {
        // The 5-minute warning went out at 35; the bonus at 37 does not move the Break at 40.
        var day = Simulate(Rule45, 120, bonusAt: (37, 30));
        Assert.Equal(40, day.Blocks[0]);
        Assert.Equal(150, day.Blocks.Sum());
    }

    [Fact]
    public void BonusInTheLastBlockGivesAnotherBlock()
    {
        // Blocks 40, 40; the third block starts at minute 101. +30 at minute 110 (9 minutes into it): T = 9 + 31 + 30 = 70.
        var day = Simulate(Rule45, 120, bonusAt: (110, 30));
        Assert.Equal(150, day.Blocks.Sum());
        Assert.Equal([40, 40, 35, 35], day.Blocks);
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
