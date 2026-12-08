using ParentalControl.Domain.Notices;

namespace ParentalControl.Domain.Tests.Notices;

public class ChildNoticeRouterTests
{
    private long _ms = 100_000;
    private readonly List<ChildNotice> _boxes = [];

    private ChildNoticeRouter Router() =>
        new(_boxes.Add, () => _ms, () => new DateTime(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void Without_a_live_agent_the_caller_sends_the_box()
    {
        var router = Router();
        Assert.False(router.TryPost(2, NoticeKind.Warning, "Pause", "In 5 Minuten", 30));
        Assert.False(router.HasOpen);

        router.Poll(2, null);
        _ms += 13_000;
        Assert.False(router.TryPost(2, NoticeKind.Warning, "Pause", "In 5 Minuten", 30));
        Assert.Empty(_boxes);
    }

    [Fact]
    public void With_a_live_agent_the_notice_waits_for_the_poll()
    {
        var router = Router();
        router.Poll(2, null);
        Assert.True(router.TryPost(2, NoticeKind.Warning, "Pause", "In 5 Minuten", 30));

        var open = router.Poll(2, null);
        Assert.Single(open);
        Assert.Equal("Pause", open[0].Title);
        Assert.Empty(_boxes);
    }

    [Fact]
    public void A_confirmed_notice_never_shows_as_a_box()
    {
        var router = Router();
        router.Poll(2, null);
        router.TryPost(2, NoticeKind.Info, "Bonus", "15 Minuten", 20);
        var id = router.Poll(2, null)[0].Id;

        _ms += 5_000;
        Assert.Empty(router.Poll(2, id));
        _ms += 60_000;
        Assert.Equal(0, router.SendOverdue());
        Assert.Empty(_boxes);
    }

    [Fact]
    public void A_notice_without_a_confirmation_shows_as_a_box_once_after_20_seconds()
    {
        var router = Router();
        router.Poll(2, null);
        router.TryPost(2, NoticeKind.Warning, "Pause", "In 1 Minute", 60);

        _ms += 19_999;
        Assert.Equal(0, router.SendOverdue());
        _ms += 1;
        Assert.Equal(1, router.SendOverdue());
        Assert.Equal(0, router.SendOverdue());
        Assert.Single(_boxes);
        Assert.Equal("Pause", _boxes[0].Title);

        // A late confirmation changes nothing and gives no second display.
        Assert.Empty(router.Poll(2, _boxes[0].Id));
    }

    [Fact]
    public void A_long_message_stays_a_message_box()
    {
        var router = Router();
        router.Poll(2, null);
        Assert.False(router.TryPost(2, NoticeKind.Info, "Nachricht", new string('x', ChildNoticeOutbox.MaxTextChars + 1), 20));
        Assert.False(router.TryPost(2, NoticeKind.Info, new string('x', ChildNoticeOutbox.MaxTitleChars + 1), "x", 20));
        Assert.True(router.TryPost(2, NoticeKind.Info, new string('x', ChildNoticeOutbox.MaxTitleChars),
            new string('x', ChildNoticeOutbox.MaxTextChars), 20));
        Assert.Single(router.Poll(2, null));
    }

    [Fact]
    public void Zero_or_a_missing_ack_confirms_nothing()
    {
        var router = Router();
        router.Poll(2, null);
        router.TryPost(2, NoticeKind.Info, "A", "a", 20);
        Assert.Single(router.Poll(2, 0));
        Assert.Single(router.Poll(2, null));
    }

    [Fact]
    public void Overflow_goes_to_the_box_at_once()
    {
        var router = Router();
        router.Poll(2, null);
        for (var i = 0; i < ChildNoticeOutbox.MaxOpenPerSession + 1; i++)
            Assert.True(router.TryPost(2, NoticeKind.Info, $"N{i}", "x", 20));
        Assert.Single(_boxes);
        Assert.Equal("N0", _boxes[0].Title);
    }

    [Fact]
    public void A_session_end_drops_the_notices_without_a_box()
    {
        var router = Router();
        router.Poll(2, null);
        router.TryPost(2, NoticeKind.Info, "A", "a", 20);
        router.SessionEnded(2);
        _ms += 60_000;
        Assert.Equal(0, router.SendOverdue());
        Assert.Empty(_boxes);
        Assert.False(router.TryPost(2, NoticeKind.Info, "B", "b", 20));
    }
}
