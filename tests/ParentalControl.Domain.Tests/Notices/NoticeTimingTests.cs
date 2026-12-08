using ParentalControl.Domain.Notices;

namespace ParentalControl.Domain.Tests.Notices;

public class NoticeTimingTests
{
    [Theory]
    [InlineData(NoticeKind.Info, 30, 10)]
    [InlineData(NoticeKind.Warning, 30, 15)]
    [InlineData(NoticeKind.Final, 60, 60)]
    [InlineData(NoticeKind.Final, 5, 10)]
    [InlineData(NoticeKind.Final, 600, 90)]
    public void Display_time_depends_on_the_kind(NoticeKind kind, int hold, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), NoticeTiming.Display(kind, hold));

    [Theory]
    [InlineData(NoticeKind.Info, "info")]
    [InlineData(NoticeKind.Warning, "warning")]
    [InlineData(NoticeKind.Final, "final")]
    public void Wire_names_go_both_ways(NoticeKind kind, string wire)
    {
        Assert.Equal(wire, NoticeTiming.ToWire(kind));
        Assert.Equal(kind, NoticeTiming.FromWire(wire));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("FINAL")]
    [InlineData("urgent")]
    public void Unknown_wire_name_gives_info(string? wire) => Assert.Equal(NoticeKind.Info, NoticeTiming.FromWire(wire));

    [Theory]
    [InlineData(false, false, NoticeKind.Info)]
    [InlineData(true, false, NoticeKind.Warning)]
    [InlineData(true, true, NoticeKind.Final)]
    [InlineData(false, true, NoticeKind.Final)]
    public void Kind_of_a_session_message(bool isWarning, bool final, NoticeKind kind) =>
        Assert.Equal(kind, NoticeTiming.KindOf(isWarning, final));

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, true)]
    [InlineData(2, false)]
    [InlineData(5, false)]
    public void Last_minute(int minutes, bool last) => Assert.Equal(last, NoticeTiming.IsLastMinute(minutes));
}
