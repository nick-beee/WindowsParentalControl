using ParentalControl.Domain.Breaks;

namespace ParentalControl.Domain.Tests.Breaks;

/// <summary>The Break Plan of a category with a Category Limit (change <c>even-break-pacing</c>, design D7).</summary>
public class CategoryBreakPlanTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 14, 0, 0, DateTimeKind.Utc);
    private static readonly CategoryBreakRule Games = new(true, 45, 10);

    private static DateTime At(double minutes) => T0.AddMinutes(minutes);

    /// <summary>
    /// Plays the category minute by minute until its limit ends; returns the Category Play Time at each break start and at
    /// the end. <paramref name="bonusAt"/> adds Bonus Minutes to the Category Limit; the basis of the plan has the limit
    /// without them (bonus-into-current-block, design D1).
    /// </summary>
    private static (List<int> Blocks, int Warnings) Play(CategoryBreakRule rule, int? limit, (int Minute, int Bonus)? bonusAt = null)
    {
        var state = CategoryBreakState.Empty;
        var blocks = new List<int>();
        var warnings = 0;
        var played = 0;
        var bonus = 0;
        for (var minute = 1; minute <= 1440; minute++)
        {
            var now = At(minute);
            if (bonusAt is { } b && b.Minute == minute) bonus += b.Bonus;
            if (state.IsBreakRunning(now) || state.IsBreakRunning(At(minute - 1)))
            {
                state = CategoryBreakPlanner.Tick(rule, state, now, TickFor(limit, played, bonus)).State;
                continue;
            }
            if (limit is { } l && played >= l + bonus) break;

            state = CategoryBreakPlanner.AddPlay(rule, state, now, 1).State;
            played++;
            var result = CategoryBreakPlanner.Tick(rule, state, now, TickFor(limit, played, bonus));
            warnings += result.Actions.OfType<SendCategoryBreakWarning>().Count();
            if (result.Actions.OfType<StartCategoryBreak>().Any()) blocks.Add(state.PlayMinutes);
            state = result.State;
            if (minute > 600 && limit is null) break;
        }
        if (state.PlayMinutes > 0) blocks.Add(state.PlayMinutes);
        return (blocks, warnings);
    }

    private static CategoryBreakTick TickFor(int? limit, int played, int bonus = 0) =>
        new(false, null, null, limit is { } t ? Math.Max(0, t + bonus - played) : null, null,
            $"2026-12-08|{limit?.ToString() ?? "-"}", Day: "2026-12-08", BonusMinutes: limit is null ? 0 : bonus);

    [Fact]
    public void GamesLimit100With45Gives34And33And33() => Assert.Equal([34, 33, 33], Play(Games, 100).Blocks);

    [Fact]
    public void GamesLimit90With45Gives2BlocksOf45() => Assert.Equal([45, 45], Play(Games, 90).Blocks);

    [Fact]
    public void LastBlockGetsNoWarning() => Assert.Equal(4, Play(Games, 100).Warnings);

    [Fact]
    public void CategoryWithoutALimitBreaksAfterN()
    {
        var state = CategoryBreakState.Empty with { PlayMinutes = 1, LastPlayUtc = At(0) };
        var result = CategoryBreakPlanner.Tick(new CategoryBreakRule(true, 30, 10), state, At(0),
            new CategoryBreakTick(false, null, null, null, null, "2026-12-08|-"));
        Assert.Equal(30, result.State.PlannedPlayMinutes);
    }

    // --- bonus-into-current-block: Bonus Minutes go into the current Games block ---

    [Fact]
    public void BonusBeforeTheWarningMovesTheBreakPointLater()
    {
        // At 10 of 34 minutes, +30 gives the Break Point 64. The next plan has 66 minutes: 2 blocks of 33.
        var (blocks, _) = Play(Games, 100, bonusAt: (10, 30));
        Assert.Equal([64, 33, 33], blocks);
    }

    [Fact]
    public void BonusAfterTheWarningMovesTheBreakAndGivesNewWarnings()
    {
        // The 5-minute warning went out at 29. The bonus at 31 moves the Category Break to 64 with new warnings.
        var (blocks, warnings) = Play(Games, 100, bonusAt: (31, 30));
        Assert.Equal([64, 33, 33], blocks);
        Assert.Equal(1 + 2 + 2, warnings);
    }

    [Fact]
    public void BonusDuringACategoryBreakGoesIntoTheNextBlock()
    {
        // The first Games break runs from minute 34 to 44. +30 at minute 40: the second block is 33 + 30.
        var (blocks, _) = Play(Games, 100, bonusAt: (40, 30));
        Assert.Equal([34, 63, 33], blocks);
    }

    [Fact]
    public void BonusInTheLastBlockGivesNoCategoryBreak()
    {
        // Blocks 34, 33; the third block starts at minute 88. +30 at minute 95 makes it 63, without a Category Break.
        var (blocks, _) = Play(Games, 100, bonusAt: (95, 30));
        Assert.Equal([34, 33, 63], blocks);
    }

    [Fact]
    public void WithoutACategoryLimitTheBonusMovesNothing()
    {
        var state = CategoryBreakState.Empty with { PlayMinutes = 10, PlannedPlayMinutes = 30, PlanBasis = "2026-12-08|-" };
        var next = CategoryBreakPlanner.WithBreakPoint(new CategoryBreakRule(true, 30, 10), state,
            new CategoryBreakTick(false, null, null, null, null, "2026-12-08|-", Day: "2026-12-08", BonusMinutes: 30));
        Assert.Equal(30, next.PlannedPlayMinutes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void NoCategoryBreakWhenTheLimitEndsAtMostFiveMinutesLater(int limitLeft)
    {
        var state = CategoryBreakState.Empty with { PlayMinutes = 45, LastPlayUtc = At(0), PlannedPlayMinutes = 45, PlanBasis = "b" };
        var result = CategoryBreakPlanner.Tick(Games, state, At(0), new CategoryBreakTick(false, null, null, limitLeft, null, "b"));
        Assert.Empty(result.Actions);
    }

    [Fact]
    public void ALimitThatNoLongerStopsThePlayMovesTheBreakPointToN()
    {
        // The limit plan of 100 minutes set 33; the limit is reached, but an exe with a longer App Limit plays on.
        var limitBasis = CategoryBreakPlanner.PlanBasis("2026-12-08", 100, limitEnded: false);
        var state = CategoryBreakState.Empty with { PlayMinutes = 34, LastPlayUtc = At(0), PlannedPlayMinutes = 33, PlanBasis = limitBasis };
        var result = CategoryBreakPlanner.Tick(Games, state, At(0),
            new CategoryBreakTick(false, null, null, null, null, CategoryBreakPlanner.PlanBasis("2026-12-08", 100, limitEnded: true)));
        Assert.DoesNotContain(result.Actions, a => a is StartCategoryBreak);
        Assert.Equal(45, result.State.PlannedPlayMinutes);
    }

    [Fact]
    public void TheBasisNamesTheEndOfTheLimit()
    {
        Assert.Equal("2026-12-08|100", CategoryBreakPlanner.PlanBasis("2026-12-08", 100, false));
        Assert.Equal("2026-12-08|100|ended", CategoryBreakPlanner.PlanBasis("2026-12-08", 100, true));
        Assert.Equal("2026-12-08|-", CategoryBreakPlanner.PlanBasis("2026-12-08", null, false));
    }

    [Fact]
    public void NewNClearsThePlan()
    {
        var state = CategoryBreakState.Empty with { PlayMinutes = 40, LastPlayUtc = At(0), PlannedPlayMinutes = 44, PlanBasis = "b" };
        var changed = CategoryBreakPlanner.ChangeRule(new CategoryBreakRule(true, 60, 10), new CategoryBreakRule(true, 30, 10), state, At(0)).State;
        Assert.Equal(25, changed.PlayMinutes);
        Assert.Null(changed.PlannedPlayMinutes);
    }

    [Fact]
    public void ResetCycleClearsThePlan() =>
        Assert.Null((CategoryBreakState.Empty with { PlannedPlayMinutes = 30, PlanBasis = "b" }).ResetCycle().PlannedPlayMinutes);
}
