namespace ParentalControl.Domain.Notices;

/// <summary>
/// The open Child Notices of the service and the presence of the Session Agents (change <c>child-overlay-notices</c>,
/// design D2). A notice stays open until the agent of its session confirms it or it is overdue, so a lost status
/// answer gives it again in the next answer. Not thread-safe: <see cref="ChildNoticeRouter"/> holds the lock. The
/// times are the milliseconds of a monotonic clock (<c>Environment.TickCount64</c>).
/// </summary>
public sealed class ChildNoticeOutbox
{
    /// <summary>At most this many open notices per session. An extra notice sends the oldest to the fallback.</summary>
    public const int MaxOpenPerSession = 10;

    /// <summary>At most this many notices in one status answer.</summary>
    public const int MaxPerStatus = 3;

    /// <summary>
    /// The longest title and text of a notice. With 3 notices, the largest status answer stays in one frame of 64 KB
    /// (test <c>Largest_status_answer_fits_in_one_frame</c>). A longer message stays a message box, so that no text is
    /// lost.
    /// </summary>
    public const int MaxTitleChars = 100;
    public const int MaxTextChars = 300;

    /// <summary>True if the title and the text fit in a notice.</summary>
    public static bool Fits(string title, string text) => title.Length <= MaxTitleChars && text.Length <= MaxTextChars;

    private readonly List<(ChildNotice Notice, long PostedMs)> _open = [];
    private readonly Dictionary<int, long> _lastPollMs = [];
    private long _lastId;

    /// <summary>The number of open notices of all sessions.</summary>
    public int Count => _open.Count;

    /// <summary>
    /// Adds a notice. Returns the new notice and, for an 11th open notice of the session, the oldest open notice of the
    /// session, which leaves the outbox and goes to the fallback.
    /// </summary>
    public (ChildNotice Notice, ChildNotice? Overflow) Post(int sessionId, NoticeKind kind, string title, string text,
        int holdSeconds, DateTime nowUtc, long nowMs)
    {
        var notice = new ChildNotice(++_lastId, sessionId, kind, title, text, holdSeconds,
            DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc));
        _open.Add((notice, nowMs));

        ChildNotice? overflow = null;
        if (_open.Count(e => e.Notice.SessionId == sessionId) > MaxOpenPerSession)
        {
            var index = _open.FindIndex(e => e.Notice.SessionId == sessionId);
            overflow = _open[index].Notice;
            _open.RemoveAt(index);
        }
        return (notice, overflow);
    }

    /// <summary>The oldest open notices of the session, at most <paramref name="max"/>.</summary>
    public IReadOnlyList<ChildNotice> Open(int sessionId, int max = MaxPerStatus) =>
        _open.Where(e => e.Notice.SessionId == sessionId).Take(Math.Max(0, max)).Select(e => e.Notice).ToList();

    /// <summary>Removes each open notice of the session with a number up to <paramref name="upTo"/>. Returns the count.</summary>
    public int Confirm(int sessionId, long upTo) =>
        _open.RemoveAll(e => e.Notice.SessionId == sessionId && e.Notice.Id <= upTo);

    /// <summary>Removes and returns each notice that is <see cref="NoticeTiming.FallbackAfter"/> or older.</summary>
    public IReadOnlyList<ChildNotice> TakeOverdue(long nowMs)
    {
        var limit = (long)NoticeTiming.FallbackAfter.TotalMilliseconds;
        var overdue = _open.Where(e => nowMs - e.PostedMs >= limit).Select(e => e.Notice).ToList();
        if (overdue.Count > 0)
            _open.RemoveAll(e => nowMs - e.PostedMs >= limit);
        return overdue;
    }

    /// <summary>The session ended: its notices and its presence go away, without a fallback.</summary>
    public void DropSession(int sessionId)
    {
        _open.RemoveAll(e => e.Notice.SessionId == sessionId);
        _lastPollMs.Remove(sessionId);
    }

    /// <summary>The agent of the session sent a status poll.</summary>
    public void Polled(int sessionId, long nowMs) => _lastPollMs[sessionId] = nowMs;

    /// <summary>True if the agent of the session sent a status poll within <see cref="NoticeTiming.LiveWindow"/>.</summary>
    public bool IsLive(int sessionId, long nowMs) =>
        _lastPollMs.TryGetValue(sessionId, out var last)
        && nowMs - last <= (long)NoticeTiming.LiveWindow.TotalMilliseconds;
}
