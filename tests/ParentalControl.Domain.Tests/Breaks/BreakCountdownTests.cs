using ParentalControl.Domain.Breaks;

namespace ParentalControl.Domain.Tests.Breaks;

/// <summary>The Break Countdown of the status answer (change <c>widget-break-countdown</c>, design D2).</summary>
public class BreakCountdownTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 14, 0, 0, DateTimeKind.Utc);
    private static readonly BreakRule Rule40 = new(true, 40, 10);
    private static readonly BreakRule Rule45 = new(true, 45, 10);

    private static BreakState Used(int minutes) =>
        BreakState.Empty with { ContinuousUseMinutes = minutes, LastUseUtc = Now.AddSeconds(-20) };

    private static BreakTick Tick(int? untilOtherLock = null, int? allowanceLeft = null, string? basis = "b") =>
        new(SessionUnlocked: true, OtherLockInThisTick: false, MinutesUntilOtherLock: untilOtherLock, ScheduleEndUtc: null,
            MinutesUntilAllowanceEnd: allowanceLeft, MinutesUntilWindowCap: null, PlanBasis: basis);

    [Fact]
    public void NoPlanGivesTheMinutesToN() =>
        Assert.Equal(12 * 60, BreakCountdown.SecondsUntilBreak(Rule40, Used(28), Now, Tick(), 0));

    [Fact]
    public void EvenPacingGivesTheBlockOfThePlan()
    {
        // 45/10 with 120 minutes of the day: 3 blocks of 40 minutes. 28 used, 92 left, last count 20 s ago.
        Assert.Equal(700, BreakCountdown.SecondsUntilBreak(Rule45, Used(28), Now, Tick(untilOtherLock: 92, allowanceLeft: 92), 20));
    }

    [Fact]
    public void RuleOffGivesNull() =>
        Assert.Null(BreakCountdown.SecondsUntilBreak(Rule40 with { Enabled = false }, Used(10), Now, Tick(), 0));

    [Fact]
    public void RunningBreakGivesNull()
    {
        var state = Used(0) with { BreakStartedUtc = Now.AddMinutes(-2), BreakEndsUtc = Now.AddMinutes(8) };
        Assert.Null(BreakCountdown.SecondsUntilBreak(Rule40, state, Now, Tick(), 0));
    }

    [Fact]
    public void PastBreakCountsFromZero()
    {
        var state = Used(40) with { BreakStartedUtc = Now.AddMinutes(-11), BreakEndsUtc = Now.AddMinutes(-1), PlannedUseMinutes = 40, PlanBasis = "b" };
        Assert.Equal(40 * 60, BreakCountdown.SecondsUntilBreak(Rule40, state, Now, Tick(), 0));
    }

    [Fact]
    public void EndedDayGivesNull() =>
        Assert.Null(BreakCountdown.SecondsUntilBreak(Rule40, Used(10), Now, Tick(untilOtherLock: 0), 0));

    [Theory]
    [InlineData(12, null)] // the day ends at the Break Point
    [InlineData(5, null)] // before it
    [InlineData(17, null)] // 5 minutes after it
    [InlineData(18, 12 * 60)] // 6 minutes after it: the Break comes
    public void DayEndNearTheBreakPoint(int untilOtherLock, int? expected) =>
        Assert.Equal(expected, BreakCountdown.SecondsUntilBreak(Rule40, Used(28), Now, Tick(untilOtherLock: untilOtherLock), 0));

    [Fact]
    public void NewBasisGivesTheNewPlan()
    {
        // The stored point 45 is of another basis and no warning went out: 10 used + 70 left = 80 → 2 blocks of 40.
        var state = Used(10) with { PlannedUseMinutes = 45, PlanBasis = "a" };
        Assert.Equal(30 * 60, BreakCountdown.SecondsUntilBreak(Rule45, state, Now, Tick(untilOtherLock: 200, allowanceLeft: 70), 0));
    }

    [Fact]
    public void SameBasisKeepsTheStoredPoint()
    {
        var state = Used(10) with { PlannedUseMinutes = 30, PlanBasis = "b" };
        Assert.Equal(20 * 60, BreakCountdown.SecondsUntilBreak(Rule45, state, Now, Tick(untilOtherLock: 200, allowanceLeft: 190), 0));
    }

    [Fact]
    public void WarningKeepsThePromisedPoint()
    {
        var state = Used(41) with { PlannedUseMinutes = 45, PlanBasis = "a", Warned5 = true };
        Assert.Equal(4 * 60, BreakCountdown.SecondsUntilBreak(Rule45, state, Now, Tick(untilOtherLock: 200, allowanceLeft: 10), 0));
    }

    [Theory]
    [InlineData(-5, 720)]
    [InlineData(0, 720)]
    [InlineData(30, 690)]
    [InlineData(59, 661)]
    [InlineData(600, 661)]
    public void SecondsSinceTheCountTakeOffAtMost59(int secondsSinceCount, int expected) =>
        Assert.Equal(expected, BreakCountdown.SecondsUntilBreak(Rule40, Used(28), Now, Tick(), secondsSinceCount));

    [Fact]
    public void ReachedBreakPointGivesZero() =>
        Assert.Equal(0, BreakCountdown.SecondsUntilBreak(Rule40, Used(41), Now, Tick(), 30));

    [Fact]
    public void ReadDoesNotChangeTheState()
    {
        var state = Used(10);
        BreakCountdown.SecondsUntilBreak(Rule45, state, Now, Tick(untilOtherLock: 200, allowanceLeft: 70), 0);
        Assert.Null(state.PlannedUseMinutes);
    }
}
