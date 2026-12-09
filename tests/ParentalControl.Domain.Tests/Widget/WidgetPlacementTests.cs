using ParentalControl.Domain.Widget;

namespace ParentalControl.Domain.Tests.Widget;

/// <summary>The placement rules of the widget (change <c>widget-break-countdown</c>, design D8, D10).</summary>
public class WidgetPlacementTests
{
    private static readonly ScreenRect Primary = new(0, 0, 1920, 1040);
    private static readonly ScreenRect Second = new(1920, 0, 1920, 1040);

    [Fact]
    public void WidgetInsideAnAreaKeepsItsPlace() =>
        Assert.Equal((1660d, 20d), WidgetPlacement.KeepInside(new ScreenRect(1660, 20, 250, 80), [Primary]));

    [Fact]
    public void WidgetOnTheSecondMonitorKeepsItsPlace() =>
        Assert.Equal((3000d, 20d), WidgetPlacement.KeepInside(new ScreenRect(3000, 20, 250, 80), [Primary, Second]));

    [Fact]
    public void WidgetOfARemovedMonitorMovesIntoTheRemainingArea() =>
        Assert.Equal((1670d, 20d), WidgetPlacement.KeepInside(new ScreenRect(3000, 20, 250, 80), [Primary]));

    [Fact]
    public void WidgetAcrossTheRightEdgeMovesLeft() =>
        // A position of a 1920 screen after a change to 1280 × 720 (work area 1280 × 680).
        Assert.Equal((1030d, 600d), WidgetPlacement.KeepInside(new ScreenRect(1660, 900, 250, 80), [new ScreenRect(0, 0, 1280, 680)]));

    [Fact]
    public void WidgetAcrossTwoMonitorsGoesToTheLargerOverlap() =>
        Assert.Equal((1670d, 20d), WidgetPlacement.KeepInside(new ScreenRect(1750, 20, 250, 80), [Primary, Second]));

    [Fact]
    public void WidgetAboveTheTopEdgeMovesDown() =>
        Assert.Equal((100d, 0d), WidgetPlacement.KeepInside(new ScreenRect(100, -50, 250, 80), [Primary]));

    [Fact]
    public void NoWorkAreaKeepsThePlace() =>
        Assert.Equal((5000d, 5000d), WidgetPlacement.KeepInside(new ScreenRect(5000, 5000, 250, 80), []));

    // --- The Notice Overlay ---

    private static readonly ScreenRect Monitor = new(0, 0, 1920, 1080);
    private static readonly ScreenRect Notice = new(670, 32, 580, 100);

    [Fact]
    public void WidgetAtTheTopRightKeepsTheNoticeAtTheTop() =>
        Assert.Equal(32, WidgetPlacement.NoticeTop(Notice, new ScreenRect(1660, 16, 240, 70), Monitor));

    [Fact]
    public void HiddenWidgetKeepsTheNoticeAtTheTop() =>
        Assert.Equal(32, WidgetPlacement.NoticeTop(Notice, null, Monitor));

    [Fact]
    public void WidgetAtTheTopCenterPutsTheNoticeBelowIt() =>
        Assert.Equal(16 + 70 + WidgetPlacement.NoticeGap, WidgetPlacement.NoticeTop(Notice, new ScreenRect(840, 16, 240, 70), Monitor));

    [Fact]
    public void NoSpaceBelowPutsTheNoticeAboveTheWidget()
    {
        // A small monitor and a big form of the widget at the top center.
        var monitor = new ScreenRect(0, 0, 1280, 400);
        var widget = new ScreenRect(500, 20, 250, 340);
        var notice = new ScreenRect(350, 32, 580, 100);
        // No space below (360 + 8 + 100 > 400) and none above (20 − 8 − 100 < 0): below, as the last choice.
        Assert.Equal(368, WidgetPlacement.NoticeTop(notice, widget, monitor));

        var low = new ScreenRect(500, 200, 250, 150);
        Assert.Equal(200 - WidgetPlacement.NoticeGap - 100, WidgetPlacement.NoticeTop(notice with { Top = 120 }, low, monitor));
    }
}
