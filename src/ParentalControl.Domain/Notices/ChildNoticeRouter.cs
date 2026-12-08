namespace ParentalControl.Domain.Notices;

/// <summary>
/// The route of the session messages without a wait (change <c>child-overlay-notices</c>, design D1): a Child Notice
/// for a live Session Agent, else the message box at once; and the message box for each notice that the agent did not
/// confirm in time. Thread-safe. The message box sender runs outside the lock.
/// <para>
/// Only the confirmation of the agent changes the outbox. It stops the fallback of a notice of its own session and
/// changes no limit (design D11).
/// </para>
/// </summary>
public sealed class ChildNoticeRouter
{
    private readonly ChildNoticeOutbox _outbox = new();
    private readonly object _gate = new();
    private readonly Action<ChildNotice> _sendBox;
    private readonly Func<long> _nowMs;
    private readonly Func<DateTime> _utcNow;

    /// <param name="sendBox">Sends a notice as a message box of Windows (the fallback).</param>
    /// <param name="nowMs">A monotonic clock in milliseconds.</param>
    /// <param name="utcNow">The wall clock for the creation time that the agent reads.</param>
    public ChildNoticeRouter(Action<ChildNotice> sendBox, Func<long> nowMs, Func<DateTime> utcNow)
    {
        _sendBox = sendBox;
        _nowMs = nowMs;
        _utcNow = utcNow;
    }

    /// <summary>
    /// Makes a Child Notice if the agent of the session is live and the message fits in a notice
    /// (<see cref="ChildNoticeOutbox.Fits"/>). Returns false without a change if not: the caller then sends the message box.
    /// </summary>
    public bool TryPost(int sessionId, NoticeKind kind, string title, string text, int holdSeconds)
    {
        if (!ChildNoticeOutbox.Fits(title, text)) return false;
        ChildNotice? overflow;
        lock (_gate)
        {
            var now = _nowMs();
            if (!_outbox.IsLive(sessionId, now)) return false;
            overflow = _outbox.Post(sessionId, kind, title, text, holdSeconds, _utcNow(), now).Overflow;
        }
        if (overflow is not null) _sendBox(overflow);
        return true;
    }

    /// <summary>
    /// A status poll of the agent of the session: marks the agent live, confirms the notices up to
    /// <paramref name="noticeAck"/>, and returns the open notices for the status answer.
    /// </summary>
    public IReadOnlyList<ChildNotice> Poll(int sessionId, long? noticeAck)
    {
        lock (_gate)
        {
            _outbox.Polled(sessionId, _nowMs());
            if (noticeAck is > 0) _outbox.Confirm(sessionId, noticeAck.Value);
            return _outbox.Open(sessionId);
        }
    }

    /// <summary>Sends each overdue notice as a message box. Returns the count.</summary>
    public int SendOverdue()
    {
        IReadOnlyList<ChildNotice> overdue;
        lock (_gate)
        {
            overdue = _outbox.TakeOverdue(_nowMs());
        }
        foreach (var notice in overdue) _sendBox(notice);
        return overdue.Count;
    }

    /// <summary>True if a notice is open, so the fallback timer has work.</summary>
    public bool HasOpen
    {
        get
        {
            lock (_gate) return _outbox.Count > 0;
        }
    }

    /// <summary>The session ended: drops its notices without a fallback.</summary>
    public void SessionEnded(int sessionId)
    {
        lock (_gate) _outbox.DropSession(sessionId);
    }
}
