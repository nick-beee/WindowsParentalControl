using ParentalControl.Domain.Notices;

namespace ParentalControl.Domain.Tests.Notices;

public class ChildNoticeOutboxTests
{
    private static readonly DateTime Utc = new(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc);

    private static ChildNotice Post(ChildNoticeOutbox outbox, int session, long ms, string title = "T") =>
        outbox.Post(session, NoticeKind.Warning, title, "text", 30, Utc, ms).Notice;

    [Fact]
    public void Open_gives_at_most_three_notices_of_the_session_the_oldest_first()
    {
        var outbox = new ChildNoticeOutbox();
        var a = Post(outbox, 2, 0);
        Post(outbox, 3, 0);
        var b = Post(outbox, 2, 1);
        var c = Post(outbox, 2, 2);
        Post(outbox, 2, 3);

        Assert.Equal([a.Id, b.Id, c.Id], outbox.Open(2).Select(n => n.Id));
        Assert.All(outbox.Open(2), n => Assert.Equal(2, n.SessionId));
    }

    [Fact]
    public void Numbers_increase_and_the_creation_time_is_utc()
    {
        var outbox = new ChildNoticeOutbox();
        var a = Post(outbox, 2, 0);
        var b = Post(outbox, 3, 0);
        Assert.True(b.Id > a.Id);
        Assert.True(a.Id > 0);
        Assert.Equal(DateTimeKind.Utc, a.CreatedUtc.Kind);
    }

    [Fact]
    public void Confirm_removes_only_the_notices_of_that_session_up_to_the_number()
    {
        var outbox = new ChildNoticeOutbox();
        var a = Post(outbox, 2, 0);
        var other = Post(outbox, 3, 0);
        var b = Post(outbox, 2, 0);
        var c = Post(outbox, 2, 0);

        Assert.Equal(2, outbox.Confirm(2, b.Id));
        Assert.Equal([c.Id], outbox.Open(2).Select(n => n.Id));
        Assert.Equal([other.Id], outbox.Open(3).Select(n => n.Id));

        // The agent of session 2 cannot confirm a notice of session 3, also with a huge number.
        outbox.Confirm(2, long.MaxValue);
        Assert.Single(outbox.Open(3));
        Assert.True(a.Id < b.Id);
    }

    [Fact]
    public void A_notice_of_20_seconds_is_overdue_and_leaves_the_outbox()
    {
        var outbox = new ChildNoticeOutbox();
        var old = Post(outbox, 2, 1_000);
        var young = Post(outbox, 2, 5_000);

        Assert.Empty(outbox.TakeOverdue(20_999));
        Assert.Equal([old.Id], outbox.TakeOverdue(21_000).Select(n => n.Id));
        Assert.Equal([young.Id], outbox.Open(2).Select(n => n.Id));
        Assert.Empty(outbox.TakeOverdue(21_000));
    }

    [Fact]
    public void An_eleventh_open_notice_sends_the_oldest_to_the_fallback()
    {
        var outbox = new ChildNoticeOutbox();
        var first = Post(outbox, 2, 0);
        Post(outbox, 3, 0);
        for (var i = 1; i < ChildNoticeOutbox.MaxOpenPerSession; i++)
            Assert.Null(outbox.Post(2, NoticeKind.Info, "T", "x", 10, Utc, i).Overflow);

        var (_, overflow) = outbox.Post(2, NoticeKind.Info, "T", "x", 10, Utc, 99);
        Assert.Equal(first.Id, overflow?.Id);
        Assert.Equal(ChildNoticeOutbox.MaxOpenPerSession + 1, outbox.Count);
    }

    [Fact]
    public void Drop_session_removes_the_notices_and_the_presence()
    {
        var outbox = new ChildNoticeOutbox();
        outbox.Polled(2, 0);
        Post(outbox, 2, 0);
        Post(outbox, 3, 0);

        outbox.DropSession(2);

        Assert.Empty(outbox.Open(2));
        Assert.Single(outbox.Open(3));
        Assert.False(outbox.IsLive(2, 1));
        Assert.DoesNotContain(outbox.TakeOverdue(60_000), n => n.SessionId == 2);
    }

    [Fact]
    public void An_agent_is_live_up_to_12_seconds_after_its_poll()
    {
        var outbox = new ChildNoticeOutbox();
        Assert.False(outbox.IsLive(2, 0));
        outbox.Polled(2, 10_000);
        Assert.True(outbox.IsLive(2, 22_000));
        Assert.False(outbox.IsLive(2, 22_001));
        Assert.False(outbox.IsLive(3, 10_000));
    }
}
