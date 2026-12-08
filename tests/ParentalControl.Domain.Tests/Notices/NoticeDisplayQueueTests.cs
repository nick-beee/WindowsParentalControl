using ParentalControl.Domain.Notices;

namespace ParentalControl.Domain.Tests.Notices;

public class NoticeDisplayQueueTests
{
    private static readonly DateTime T0 = new(2026, 12, 8, 15, 0, 0, DateTimeKind.Utc);

    private static ChildNotice Notice(long id, NoticeKind kind = NoticeKind.Info, string? title = null, int hold = 20,
        DateTime? created = null) =>
        new(id, 2, kind, title ?? $"T{id}", $"text {id}", hold, created ?? T0);

    [Fact]
    public void One_notice_shows_for_its_display_time()
    {
        var queue = new NoticeDisplayQueue();
        Assert.True(queue.Add(Notice(1), T0));
        Assert.Equal(1, queue.Tick(T0)?.Id);
        Assert.Equal(1, queue.Tick(T0.AddSeconds(9.9))?.Id);
        Assert.Null(queue.Tick(T0.AddSeconds(10)));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void A_warning_shows_for_15_seconds_and_a_final_warning_for_its_hold_time()
    {
        var queue = new NoticeDisplayQueue();
        queue.Add(Notice(1, NoticeKind.Warning), T0);
        queue.Tick(T0);
        Assert.NotNull(queue.Tick(T0.AddSeconds(14)));
        Assert.Null(queue.Tick(T0.AddSeconds(15)));

        queue.Add(Notice(2, NoticeKind.Final, hold: 60, created: T0.AddSeconds(20)), T0.AddSeconds(20));
        queue.Tick(T0.AddSeconds(20));
        Assert.NotNull(queue.Tick(T0.AddSeconds(79)));
        Assert.Null(queue.Tick(T0.AddSeconds(80)));
    }

    [Fact]
    public void A_waiting_notice_ends_the_shown_notice_after_5_seconds()
    {
        var queue = new NoticeDisplayQueue();
        queue.Add(Notice(1), T0);
        queue.Add(Notice(2, NoticeKind.Warning), T0);

        Assert.Equal(1, queue.Tick(T0)?.Id);
        Assert.Equal(1, queue.Tick(T0.AddSeconds(4.9))?.Id);
        Assert.Equal(2, queue.Tick(T0.AddSeconds(5))?.Id);
        // The last notice keeps its full display time.
        Assert.Equal(2, queue.Tick(T0.AddSeconds(19.9))?.Id);
        Assert.Null(queue.Tick(T0.AddSeconds(20)));
    }

    [Fact]
    public void A_final_warning_also_ends_after_5_seconds_when_another_notice_waits()
    {
        var queue = new NoticeDisplayQueue();
        queue.Add(Notice(1, NoticeKind.Final, hold: 60), T0);
        queue.Tick(T0);
        queue.Add(Notice(2), T0.AddSeconds(30));
        Assert.Equal(2, queue.Tick(T0.AddSeconds(30))?.Id);
    }

    [Fact]
    public void The_same_title_replaces_a_waiting_notice()
    {
        var queue = new NoticeDisplayQueue();
        queue.Add(Notice(1), T0);
        queue.Tick(T0);
        queue.Add(Notice(2, NoticeKind.Warning, "Pause"), T0);
        queue.Add(Notice(3, NoticeKind.Warning, "Pause"), T0);

        Assert.Equal([3L], queue.Waiting.Select(n => n.Id));
    }

    [Fact]
    public void A_fourth_waiting_notice_drops_the_oldest_info_notice()
    {
        var queue = new NoticeDisplayQueue();
        queue.Add(Notice(1, NoticeKind.Warning), T0);
        queue.Add(Notice(2, NoticeKind.Info), T0);
        queue.Add(Notice(3, NoticeKind.Warning), T0);
        queue.Add(Notice(4, NoticeKind.Final), T0);

        Assert.Equal([1L, 3, 4], queue.Waiting.Select(n => n.Id));
    }

    [Fact]
    public void A_fourth_waiting_notice_without_an_info_notice_drops_the_oldest()
    {
        var queue = new NoticeDisplayQueue();
        for (var id = 1; id <= 4; id++) queue.Add(Notice(id, NoticeKind.Warning), T0);
        Assert.Equal([2L, 3, 4], queue.Waiting.Select(n => n.Id));
    }

    [Fact]
    public void A_known_number_is_ignored()
    {
        var queue = new NoticeDisplayQueue();
        Assert.True(queue.Add(Notice(5), T0));
        Assert.False(queue.Add(Notice(5), T0));
        Assert.False(queue.Add(Notice(4), T0));
        Assert.Single(queue.Waiting);
        Assert.Equal(5, queue.LastTaken);
    }

    [Fact]
    public void A_notice_older_than_60_seconds_is_taken_but_not_shown()
    {
        var queue = new NoticeDisplayQueue();
        Assert.False(queue.Add(Notice(7), T0.AddSeconds(61)));
        Assert.Equal(7, queue.LastTaken);
        Assert.Null(queue.Tick(T0.AddSeconds(61)));
    }

    [Fact]
    public void A_waiting_notice_that_gets_too_old_does_not_show()
    {
        var queue = new NoticeDisplayQueue();
        queue.Add(Notice(1, NoticeKind.Final, hold: 90), T0);
        queue.Tick(T0);
        queue.Add(Notice(2), T0);
        // This tick comes late (for example after a long block of the UI thread): the waiting notice is too old and
        // never shows, and the shown final warning keeps its full hold time.
        Assert.Equal(1, queue.Tick(T0.AddSeconds(61))?.Id);
        Assert.Empty(queue.Waiting);
    }

    [Fact]
    public void Clear_drops_all_and_keeps_the_last_number()
    {
        var queue = new NoticeDisplayQueue();
        queue.Add(Notice(1), T0);
        queue.Add(Notice(2), T0);
        queue.Tick(T0);
        queue.Clear();

        Assert.True(queue.IsEmpty);
        Assert.Null(queue.Tick(T0.AddSeconds(1)));
        Assert.Equal(2, queue.LastTaken);
        Assert.False(queue.Add(Notice(2), T0));
    }
}
