using ParentalControl.Domain.Breaks;

namespace ParentalControl.Domain.Tests.Breaks;

/// <summary>The pure rule of the Break Plan (change <c>even-break-pacing</c>, design D1, D3, D5, D8).</summary>
public class BreakPacingTests
{
    [Theory]
    [InlineData(120, 45, 3, 40)]
    [InlineData(180, 45, 4, 45)]
    [InlineData(90, 45, 2, 45)]
    [InlineData(100, 30, 4, 25)]
    [InlineData(130, 45, 3, 44)]
    [InlineData(45, 45, 1, 45)]
    [InlineData(30, 45, 1, 30)]
    [InlineData(46, 45, 2, 23)]
    [InlineData(30, 20, 2, 15)]
    public void PlanOfTheAllowance(int allowance, int n, int blocks, int blockMinutes)
    {
        var pace = BreakPacing.Plan(n, 10, allowance, null);
        Assert.NotNull(pace);
        Assert.Equal(blocks, pace.Blocks);
        Assert.Equal(blockMinutes, pace.BlockMinutes);
        Assert.Equal(blocks - 1, pace.Breaks);
        Assert.Equal(allowance, pace.PlayMinutes);
    }

    [Fact]
    public void NoAllowanceGivesNoPlan() => Assert.Null(BreakPacing.Plan(45, 10, null, 120));

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void NoTimeGivesNoPlan(int allowance) => Assert.Null(BreakPacing.Plan(45, 10, allowance, null));

    [Fact]
    public void WindowThatCutsThePlanOfTheAllowance()
    {
        // Window 18:00–20:00, 120 minutes, 45/10: 3 × 40 + 2 × 10 = 140 does not fit; 3 blocks of 100 minutes do.
        var pace = BreakPacing.Plan(45, 10, 120, 120)!;
        Assert.Equal(3, pace.Blocks);
        Assert.Equal(34, pace.BlockMinutes);
        Assert.Equal(100, pace.PlayMinutes);
        Assert.Equal(33, pace.ShortestBlockMinutes);
    }

    [Fact]
    public void WindowWithEnoughTimeIsNoCap()
    {
        var pace = BreakPacing.Plan(45, 10, 120, 360)!;
        Assert.Equal(3, pace.Blocks);
        Assert.Equal(40, pace.BlockMinutes);
    }

    [Fact]
    public void WindowThatFitsExactlyIsNoCap()
    {
        // 120 minutes of use and 2 Breaks of 10 need 140 minutes.
        var pace = BreakPacing.Plan(45, 10, 120, 140)!;
        Assert.Equal(40, pace.BlockMinutes);
        Assert.Equal(120, pace.PlayMinutes);
    }

    [Fact]
    public void ShortWindowGivesOneBlockToItsEnd()
    {
        var pace = BreakPacing.Plan(45, 10, 120, 30)!;
        Assert.Equal(1, pace.Blocks);
        Assert.Equal(30, pace.BlockMinutes);
    }

    [Fact]
    public void EachBlockHasAtLeastHalfOfN()
    {
        // design D5: with k = ceil(T / N), each block has at least N / 2 minutes (at least 5), so the 5-minute warning fits.
        for (var n = BreakRule.MinUseMinutes; n <= BreakRule.MaxUseMinutes; n++)
        {
            for (var t = n + 1; t <= 1440; t++)
            {
                var pace = BreakPacing.Plan(n, 10, t, null)!;
                Assert.True(pace.ShortestBlockMinutes * 2 >= n, $"N {n}, T {t}: {pace}");
                Assert.True(pace.ShortestBlockMinutes >= BreakRule.FirstWarningMinutes, $"N {n}, T {t}: {pace}");
                Assert.True(pace.BlockMinutes <= n, $"N {n}, T {t}: {pace}");
                Assert.True(pace.BlockMinutes - pace.ShortestBlockMinutes <= 1, $"N {n}, T {t}: {pace}");
            }
        }
    }

    [Fact]
    public void PlanningAgainAtEachCycleGivesBlocksOfTwoLengthsOnly()
    {
        foreach (var (t, n) in new[] { (130, 45), (100, 45), (239, 60), (1439, 240), (77, 10) })
        {
            var first = BreakPacing.Plan(n, 10, t, null)!;
            var blocks = new List<int>();
            var left = t;
            while (BreakPacing.Plan(n, 10, left, null) is { } pace)
            {
                blocks.Add(pace.BlockMinutes);
                left -= pace.BlockMinutes;
            }
            Assert.Equal(first.Blocks, blocks.Count);
            Assert.Equal(t, blocks.Sum());
            Assert.All(blocks, b => Assert.InRange(b, first.ShortestBlockMinutes, first.BlockMinutes));
        }
    }

    [Theory]
    [InlineData(120, 0, "08:00", "20:00", 3, 40)]
    [InlineData(120, 15, "08:00", "20:00", 3, 40)]
    [InlineData(120, 0, "18:00", "20:00", 3, 34)]
    [InlineData(120, 0, "18:00", "23:59", 3, 40)]
    [InlineData(180, 0, null, null, 4, 45)]
    public void DayPlan(int daily, int bonus, string? start, string? end, int blocks, int blockMinutes)
    {
        var pace = BreakPacing.DayPlan(true, 45, 10, daily, bonus,
            start is null ? null : TimeOnly.Parse(start), end is null ? null : TimeOnly.Parse(end))!;
        Assert.Equal(blocks, pace.Blocks);
        Assert.Equal(blockMinutes, pace.BlockMinutes);
    }

    [Fact]
    public void DayPlanPutsTheBonusOnTopOfTheBlocks()
    {
        // bonus-into-current-block, design D5: 120 + 15 with 60/15 is 2 blocks of 60, 1 Break and 15 Bonus Minutes.
        var pace = BreakPacing.DayPlan(true, 60, 15, 120, 15, new TimeOnly(8, 0), new TimeOnly(20, 0))!;
        Assert.Equal(new BreakPace(2, 60, 120, 15), pace);
        Assert.Equal(1, pace.Breaks);
        Assert.Equal(135, pace.DayMinutes);
    }

    [Fact]
    public void DayPlanWithAWindowCapLeavesRoomForTheBonus()
    {
        // 18:00 to 20:00 with 120 + 15 and 45/10: the blocks get the window without the 15 minutes (105): 3 × 29.
        var pace = BreakPacing.DayPlan(true, 45, 10, 120, 15, new TimeOnly(18, 0), new TimeOnly(20, 0))!;
        Assert.Equal(new BreakPace(3, 29, 85, 15), pace);
        Assert.Equal(100, pace.DayMinutes);
    }

    [Fact]
    public void DayPlanOfARuleThatIsOff() =>
        Assert.Null(BreakPacing.DayPlan(false, 45, 10, 120, 0, null, null));

    [Theory]
    [InlineData(1440)]
    [InlineData(null)]
    public void DayPlanWithoutAnAllowanceCap(int? daily) =>
        Assert.Null(BreakPacing.DayPlan(true, 45, 10, daily, 30, new TimeOnly(8, 0), new TimeOnly(20, 0)));

    [Fact]
    public void DayPlanOfAWindowThatEndsBeforeItStarts() =>
        Assert.Null(BreakPacing.DayPlan(true, 45, 10, 120, 0, new TimeOnly(20, 0), new TimeOnly(8, 0)));

    [Fact]
    public void CategoryDayPlan()
    {
        Assert.Equal(new BreakPace(3, 34, 100), BreakPacing.CategoryDayPlan(true, 45, 10, 100));
        Assert.Equal(new BreakPace(3, 34, 100, 30), BreakPacing.CategoryDayPlan(true, 45, 10, 100, 30));
        Assert.Null(BreakPacing.CategoryDayPlan(true, 45, 10, null));
        Assert.Null(BreakPacing.CategoryDayPlan(false, 45, 10, 100));
    }

    [Theory]
    [InlineData(45, 0, 40, 40)]
    [InlineData(45, 34, 38, 39)]
    [InlineData(45, 42, 38, 45)]
    [InlineData(45, 20, null, 45)]
    [InlineData(45, 0, 3, 5)]
    public void BreakPointIsAtLeastFiveMinutesAheadAndAtMostN(int n, int used, int? planned, int expected)
    {
        var pace = planned is { } p ? new BreakPace(2, p, 2 * p) : null;
        Assert.Equal(expected, BreakPacing.BreakPoint(n, used, pace));
    }

    [Theory]
    [InlineData(120, 30, 150)]
    [InlineData(1439, 0, 1439)]
    [InlineData(1440, 30, null)]
    [InlineData(null, 30, null)]
    public void AllowanceCap(int? daily, int bonus, int? expected) =>
        Assert.Equal(expected, BreakPacing.AllowanceCap(daily, bonus));
}
