using ParentalControl.Domain.Schedule;

namespace ParentalControl.Domain.Tests.Schedule;

/// <summary>The child message of a later end (change <c>bedtime-extension</c>, design D7).</summary>
public class TodayEndNoticeTests
{
    private static readonly DateOnly Day = new(2026, 12, 8);
    private static TimeOnly T(string text) => TimeOnly.ParseExact(text, "HH:mm");

    [Fact]
    public void FirstEndOfADayIsSilent() => Assert.Null(new TodayEndNotice().Observe(1, Day, T("20:00")));

    [Fact]
    public void LaterEndOnce()
    {
        var notice = new TodayEndNotice();
        notice.Observe(1, Day, T("20:00"));
        Assert.Equal(T("20:30"), notice.Observe(1, Day, T("20:30")));
        Assert.Null(notice.Observe(1, Day, T("20:30")));
    }

    [Fact]
    public void EarlierEndIsSilentAndStored()
    {
        var notice = new TodayEndNotice();
        notice.Observe(1, Day, T("21:00"));
        Assert.Null(notice.Observe(1, Day, T("20:00")));
        Assert.Equal(T("20:30"), notice.Observe(1, Day, T("20:30")));
    }

    [Fact]
    public void NewDayIsSilent()
    {
        var notice = new TodayEndNotice();
        notice.Observe(1, Day, T("20:00"));
        Assert.Null(notice.Observe(1, Day.AddDays(1), T("21:00")));
    }

    [Fact]
    public void UsersAreSeparate()
    {
        var notice = new TodayEndNotice();
        notice.Observe(1, Day, T("20:00"));
        Assert.Null(notice.Observe(2, Day, T("21:00")));
    }

    [Fact]
    public void TakeBeforeTheTickShowsTheEndOnce()
    {
        var notice = new TodayEndNotice();
        notice.Observe(1, Day, T("20:00"));
        Assert.Equal(T("20:15"), notice.Take(1, Day, T("20:15")));
        Assert.Null(notice.Observe(1, Day, T("20:15")));
    }

    [Fact]
    public void TakeAfterTheTickGivesNothing()
    {
        var notice = new TodayEndNotice();
        notice.Observe(1, Day, T("20:00"));
        notice.Observe(1, Day, T("20:15"));
        Assert.Null(notice.Take(1, Day, T("20:15")));
    }

    [Fact]
    public void TakeWithoutASeenEndUsesTheEndBefore()
    {
        var notice = new TodayEndNotice();
        Assert.Equal(T("20:15"), notice.Take(1, Day, T("20:15"), T("20:00")));
        Assert.Null(new TodayEndNotice().Take(1, Day, T("20:15")));
        Assert.Null(new TodayEndNotice().Take(1, Day, T("20:00"), T("20:00")));
    }
}
