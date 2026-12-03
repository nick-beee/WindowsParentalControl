using ParentalControl.Domain.Widget;

namespace ParentalControl.Domain.Tests.Widget;

public class FullscreenLayoutTrackerTests
{
    private const long Game = 0x1001;
    private const int GamePid = 4200;
    private static readonly ForegroundView GameFront = new(Game, "UnityWndClass", GamePid, CoversMonitor: true);
    private static readonly ForegroundView Toast = new(0x2002, "Windows.UI.Core.CoreWindow", 900, CoversMonitor: false);
    private static readonly ForegroundView Popup = new(0x3003, "#32770", 1300, CoversMonitor: false);
    private static readonly ForegroundView NoWindow = new(0, "", 0, CoversMonitor: false);
    private static readonly TrackedWindowView GameOk = new(Exists: true, GamePid, Visible: true, Minimized: false, Cloaked: false, CoversMonitor: true);

    private static FullscreenLayoutTracker Entered()
    {
        var tracker = new FullscreenLayoutTracker();
        Assert.Equal(FullscreenStep.Enter, tracker.Update(GameFront, null, 0).Step);
        return tracker;
    }

    [Fact]
    public void A_fullscreen_foreground_window_starts_the_layout()
    {
        var tracker = new FullscreenLayoutTracker();
        var decision = tracker.Update(GameFront, null, 0);
        Assert.Equal(FullscreenStep.Enter, decision.Step);
        Assert.True(tracker.IsActive);
        Assert.Equal(Game, tracker.TrackedHandle);
        Assert.Equal(GamePid, tracker.TrackedProcessId);
    }

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Windows.UI.Core.CoreWindow")]
    public void A_shell_window_never_starts_the_layout(string className)
    {
        var tracker = new FullscreenLayoutTracker();
        var decision = tracker.Update(new ForegroundView(0x5005, className, 10, CoversMonitor: true), null, 0);
        Assert.Equal(FullscreenStep.None, decision.Step);
        Assert.False(tracker.IsActive);
    }

    [Fact]
    public void A_window_that_does_not_cover_its_monitor_does_not_start_the_layout()
    {
        var tracker = new FullscreenLayoutTracker();
        Assert.Equal(FullscreenStep.None, tracker.Update(GameFront with { CoversMonitor = false }, null, 0).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(NoWindow, null, 0).Step);
        Assert.False(tracker.IsActive);
    }

    [Fact]
    public void A_short_foreground_change_keeps_the_layout()
    {
        var tracker = Entered();
        Assert.Equal(FullscreenStep.HoldStart, tracker.Update(Toast, GameOk, 2_000).Step);
        Assert.True(tracker.IsHolding);
        Assert.Equal(FullscreenStep.None, tracker.Update(Toast, GameOk, 4_000).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(Toast, GameOk, 6_000).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(GameFront, GameOk, 8_000).Step);
        Assert.False(tracker.IsHolding);
        Assert.True(tracker.IsActive);
    }

    [Fact]
    public void The_hold_ends_after_twenty_seconds()
    {
        var tracker = Entered();
        Assert.Equal(FullscreenStep.HoldStart, tracker.Update(Popup, GameOk, 10_000).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(Popup, GameOk, 29_999).Step);
        var decision = tracker.Update(Popup, GameOk, 30_000);
        Assert.Equal(new FullscreenDecision(FullscreenStep.Leave, FullscreenLeaveReason.HoldTimeout), decision);
        Assert.False(tracker.IsActive);
        Assert.False(tracker.IsHolding);
    }

    [Fact]
    public void Each_return_of_the_game_ends_the_hold()
    {
        var tracker = Entered();
        Assert.Equal(FullscreenStep.HoldStart, tracker.Update(Popup, GameOk, 0).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(Popup, GameOk, 15_000).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(GameFront, GameOk, 16_000).Step);
        Assert.Equal(FullscreenStep.HoldStart, tracker.Update(Toast, GameOk, 18_000).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(Toast, GameOk, 33_000).Step);
        Assert.True(tracker.IsActive);
    }

    [Fact]
    public void The_game_in_front_without_full_cover_but_valid_ends_the_hold()
    {
        // The tracked window is the foreground window, but the foreground probe did not see a full cover (for
        // example a rounding of the rectangle). The tracked probe says it is valid, so the hold ends.
        var tracker = Entered();
        tracker.Update(Popup, GameOk, 0);
        Assert.Equal(FullscreenStep.None, tracker.Update(GameFront with { CoversMonitor = false }, GameOk, 2_000).Step);
        Assert.False(tracker.IsHolding);
    }

    [Fact]
    public void No_foreground_window_changes_nothing()
    {
        var tracker = Entered();
        Assert.Equal(FullscreenStep.None, tracker.Update(NoWindow, GameOk, 2_000).Step);
        Assert.False(tracker.IsHolding);
        Assert.Equal(FullscreenStep.HoldStart, tracker.Update(Popup, GameOk, 4_000).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(NoWindow, GameOk, 30_000).Step);
        Assert.True(tracker.IsHolding);
        Assert.Equal(FullscreenLeaveReason.HoldTimeout, tracker.Update(Popup, GameOk, 30_002).Reason);
    }

    public static TheoryData<TrackedWindowView?, FullscreenLeaveReason> InvalidWindows => new()
    {
        { null, FullscreenLeaveReason.Closed },
        { GameOk with { Exists = false }, FullscreenLeaveReason.Closed },
        { GameOk with { ProcessId = 777 }, FullscreenLeaveReason.Closed },
        { GameOk with { Visible = false }, FullscreenLeaveReason.Hidden },
        { GameOk with { Minimized = true }, FullscreenLeaveReason.Minimized },
        { GameOk with { Cloaked = true }, FullscreenLeaveReason.Cloaked },
        { GameOk with { CoversMonitor = false }, FullscreenLeaveReason.NotCovering },
    };

    [Theory]
    [MemberData(nameof(InvalidWindows))]
    public void An_invalid_fullscreen_window_ends_the_layout_at_once(TrackedWindowView? tracked, FullscreenLeaveReason reason)
    {
        var tracker = Entered();
        Assert.Equal(new FullscreenDecision(FullscreenStep.Leave, reason), tracker.Update(Popup, tracked, 2_000));
        Assert.False(tracker.IsActive);
    }

    [Fact]
    public void An_invalid_fullscreen_window_ends_the_layout_during_a_hold()
    {
        var tracker = Entered();
        tracker.Update(Toast, GameOk, 2_000);
        var decision = tracker.Update(Toast, GameOk with { Minimized = true }, 4_000);
        Assert.Equal(new FullscreenDecision(FullscreenStep.Leave, FullscreenLeaveReason.Minimized), decision);
    }

    [Fact]
    public void A_new_fullscreen_window_becomes_the_fullscreen_window()
    {
        var tracker = Entered();
        tracker.Update(Popup, GameOk, 2_000);
        var main = new ForegroundView(0x6006, "UnityWndClass", GamePid, CoversMonitor: true);
        Assert.Equal(FullscreenStep.Retarget, tracker.Update(main, GameOk with { Exists = false }, 4_000).Step);
        Assert.Equal(0x6006, tracker.TrackedHandle);
        Assert.False(tracker.IsHolding);

        var mainOk = GameOk;
        Assert.Equal(FullscreenStep.None, tracker.Update(main, mainOk, 6_000).Step);
        Assert.Equal(FullscreenLeaveReason.Closed, tracker.Update(NoWindow, mainOk with { Exists = false }, 8_000).Reason);
    }

    [Fact]
    public void The_same_handle_in_another_process_is_a_new_fullscreen_window()
    {
        var tracker = Entered();
        Assert.Equal(FullscreenStep.Retarget, tracker.Update(GameFront with { ProcessId = 5555 }, GameOk, 2_000).Step);
        Assert.Equal(5555, tracker.TrackedProcessId);
    }

    [Fact]
    public void After_a_leave_the_game_starts_the_layout_again()
    {
        var tracker = Entered();
        tracker.Update(Popup, GameOk, 0);
        Assert.Equal(FullscreenStep.Leave, tracker.Update(Popup, GameOk, 20_000).Step);
        Assert.Equal(FullscreenStep.None, tracker.Update(Popup, null, 22_000).Step);
        Assert.Equal(FullscreenStep.Enter, tracker.Update(GameFront, null, 24_000).Step);
    }

    [Theory]
    [InlineData(null, "?")]
    [InlineData("", "?")]
    [InlineData("\u0001\u0002", "?")]
    [InlineData("Game_x64", "Game_x64")]
    [InlineData("bad\r\nname\tx", "badnamex")]
    public void CleanForLog_removes_control_characters(string? input, string expected) =>
        Assert.Equal(expected, FullscreenLayoutTracker.CleanForLog(input));

    [Fact]
    public void CleanForLog_cuts_a_long_name()
    {
        var clean = FullscreenLayoutTracker.CleanForLog(new string('a', 300));
        Assert.Equal(FullscreenLayoutTracker.MaxLogNameLength, clean.Length);
    }

    [Fact]
    public void Each_reason_has_a_text()
    {
        foreach (var reason in Enum.GetValues<FullscreenLeaveReason>())
            Assert.False(string.IsNullOrWhiteSpace(FullscreenLayoutTracker.ReasonText(reason)));
        Assert.Equal("minimized", FullscreenLayoutTracker.ReasonText(FullscreenLeaveReason.Minimized));
        Assert.Equal("hold timeout", FullscreenLayoutTracker.ReasonText(FullscreenLeaveReason.HoldTimeout));
    }
}
