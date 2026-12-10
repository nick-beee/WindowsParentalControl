using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Schedule;

namespace ParentalControl.Domain.Tests.Schedule;

/// <summary>The Bedtime Extension and the Fitting End (change <c>bedtime-extension</c>, design D1, D3).</summary>
public class TodayEndTests
{
    private static TimeOnly T(string text) => TimeOnly.ParseExact(text, "HH:mm");

    [Theory]
    [InlineData("20:00", 30, "20:30")]
    [InlineData("20:00", 60, "21:00")]
    [InlineData("23:45", 30, "23:59")]
    [InlineData("23:30", 60, "23:59")]
    [InlineData("23:58", 30, "23:59")]
    public void ExtendAddsMinutesUpTo2359(string end, int add, string expected) =>
        Assert.Equal(T(expected), TodayEnd.Extend(T(end), add));

    [Fact]
    public void NoEndIs2359() => Assert.Equal(T("23:59"), TodayEnd.Extend(T("20:00"), null));

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(null)]
    public void NothingToExtendAt2359(int? add) => Assert.Null(TodayEnd.Extend(T("23:59"), add));

    [Theory]
    [InlineData(30, true)]
    [InlineData(60, true)]
    [InlineData(45, false)]
    [InlineData(0, false)]
    public void OnlyThirtyOrSixty(int minutes, bool valid) => Assert.Equal(valid, TodayEnd.IsValidAddMinutes(minutes));

    [Fact]
    public void RealCaseFitsAt2015()
    {
        // 19:25, end 20:00, 20 minutes left + 30 approved, no Breaks: 19:25 + 50 = 20:15.
        Assert.Equal(T("20:15"), TodayEnd.FittingEnd(T("19:25"), T("08:00"), T("20:00"), 50, null));
    }

    [Fact]
    public void RoundsUpToFiveMinutes() =>
        Assert.Equal(T("20:20"), TodayEnd.FittingEnd(T("19:26"), T("08:00"), T("20:00"), 50, null));

    [Fact]
    public void BreaksOfThePlanAreAdded()
    {
        // 60 minutes with 45/10: two blocks, one Break of 10 minutes, and one more Break for the running cycle:
        // 18:00 + 80 = 19:20.
        Assert.Equal(T("19:20"), TodayEnd.FittingEnd(T("18:00"), T("08:00"), T("19:00"), 60, new BreakRule(true, 45, 10)));
    }

    [Fact]
    public void ABreakNearTheGrantFits()
    {
        // VM 102: 10:14, 16 minutes left with 45/10 and a Break due in a few minutes. The plan of 16 minutes has no
        // Break; the extra Break keeps the time usable: 10:14 + 16 + 10 = 10:40.
        Assert.Equal(T("10:40"), TodayEnd.FittingEnd(T("10:14"), T("00:00"), T("10:20"), 16, new BreakRule(true, 45, 10)));
    }

    [Fact]
    public void RuleOffAddsNoBreak() =>
        Assert.Equal(T("19:00"), TodayEnd.FittingEnd(T("18:00"), T("08:00"), T("18:30"), 60, new BreakRule(false, 45, 10)));

    // One block has no Break in its plan, but the running cycle can bring one (VM 102, 2026-12-10): 18:00 + 30 + 10.
    [Fact]
    public void OneBlockHasNoBreak() =>
        Assert.Equal(T("18:40"), TodayEnd.FittingEnd(T("18:00"), T("08:00"), T("18:15"), 30, new BreakRule(true, 45, 10)));

    [Fact]
    public void CountsFromTheStartBeforeTheWindow() =>
        Assert.Equal(T("15:00"), TodayEnd.FittingEnd(T("07:00"), T("14:00"), T("14:30"), 60, null));

    [Fact]
    public void TimeThatFitsGivesNull() =>
        Assert.Null(TodayEnd.FittingEnd(T("19:00"), T("08:00"), T("20:00"), 30, null));

    [Fact]
    public void ExactFitGivesNull() =>
        Assert.Null(TodayEnd.FittingEnd(T("19:30"), T("08:00"), T("20:00"), 30, null));

    [Fact]
    public void CapAt2359AndOverMidnight()
    {
        Assert.Equal(T("23:59"), TodayEnd.FittingEnd(T("23:00"), T("08:00"), T("23:30"), 90, null));
        Assert.Equal(T("23:59"), TodayEnd.FittingEnd(T("23:50"), T("08:00"), T("23:55"), 600, null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-5)]
    public void NoAllowanceGivesNull(int? remaining) =>
        Assert.Null(TodayEnd.FittingEnd(T("19:25"), T("08:00"), T("20:00"), remaining, null));

    [Fact]
    public void EndAt2359GivesNull() =>
        Assert.Null(TodayEnd.FittingEnd(T("23:00"), T("08:00"), T("23:59"), 120, null));

    [Fact]
    public void AfterTheEndCountsFromNow() =>
        Assert.Equal(T("20:40"), TodayEnd.FittingEnd(T("20:10"), T("08:00"), T("20:00"), 30, null));

    [Fact]
    public void LateTapCountsFromTheTimeOfTheTap()
    {
        // bonus-moves-today-end, design D2: no time left at 19:45, +30. The card shows 20:15; a tap at 20:05 needs 20:35.
        Assert.Equal(T("20:15"), TodayEnd.FittingEnd(T("19:45"), T("08:00"), T("20:00"), 30, null));
        Assert.Equal(T("20:35"), TodayEnd.FittingEnd(T("20:05"), T("08:00"), T("20:00"), 30, null));
    }

    [Fact]
    public void ExistingExceptionKeepsMinutesAndStart()
    {
        var limit = new TodaySchedule(120, T("08:00"), T("20:00"));
        var exception = new TodaySchedule(150, T("10:00"), T("20:00"));
        Assert.Equal(new TodaySchedule(150, T("10:00"), T("21:00")), TodayEnd.ExceptionFor(limit, exception, T("21:00")));
    }

    [Fact]
    public void NewExceptionCopiesTheLimitOfToday()
    {
        var limit = new TodaySchedule(90, T("14:00"), T("19:30"));
        Assert.Equal(new TodaySchedule(90, T("14:00"), T("20:00")), TodayEnd.ExceptionFor(limit, null, T("20:00")));
    }

    [Fact]
    public void EndNotAfterTheStartIsRefused() =>
        Assert.Null(TodayEnd.ExceptionFor(new TodaySchedule(90, T("14:00"), T("19:30")), null, T("14:00")));

    [Theory]
    [InlineData("2015", "20:15")]
    [InlineData("20:15", "20:15")]
    [InlineData("2359", "23:59")]
    public void ParseBothForms(string text, string expected) => Assert.Equal(T(expected), TodayEnd.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2460")]
    [InlineData("20:15:00")]
    [InlineData("abc")]
    public void ParseRefusesBadValues(string? text) => Assert.Null(TodayEnd.Parse(text));

    [Fact]
    public void CompactAndText()
    {
        Assert.Equal("2015", TodayEnd.Compact(T("20:15")));
        Assert.Equal("20:15", TodayEnd.Text(T("20:15")));
    }
}
