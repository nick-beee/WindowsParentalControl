namespace ParentalControl.Domain.Notices;

/// <summary>
/// The Child Notices of the Session Agent for the Notice Overlay (change <c>child-overlay-notices</c>, design D5): one
/// shown notice and at most <see cref="MaxWaiting"/> waiting notices. Each call gets the time. Not thread-safe: the
/// agent uses it on the UI thread.
/// </summary>
public sealed class NoticeDisplayQueue
{
    public const int MaxWaiting = 3;

    private readonly List<ChildNotice> _waiting = [];

    /// <summary>The notice that the overlay shows, or null.</summary>
    public ChildNotice? Shown { get; private set; }

    /// <summary>The start of the display of <see cref="Shown"/>.</summary>
    public DateTime ShownSinceUtc { get; private set; }

    /// <summary>The highest number that the queue took. The agent sends it as <c>noticeAck</c>.</summary>
    public long LastTaken { get; private set; }

    /// <summary>The waiting notices, the oldest first.</summary>
    public IReadOnlyList<ChildNotice> Waiting => _waiting;

    /// <summary>True if no notice is shown and none waits.</summary>
    public bool IsEmpty => Shown is null && _waiting.Count == 0;

    /// <summary>
    /// Takes a notice. A number up to <see cref="LastTaken"/> is ignored (the service repeats a notice until the
    /// confirmation). A notice older than <see cref="NoticeTiming.MaxAge"/> is taken but not shown. Returns true if the
    /// notice waits for the display.
    /// </summary>
    public bool Add(ChildNotice notice, DateTime nowUtc)
    {
        if (notice.Id <= LastTaken) return false;
        LastTaken = notice.Id;
        if (IsTooOld(notice, nowUtc)) return false;

        var same = _waiting.FindIndex(w => w.Title == notice.Title);
        if (same >= 0)
        {
            _waiting[same] = notice;
            return true;
        }

        _waiting.Add(notice);
        if (_waiting.Count > MaxWaiting)
        {
            var info = _waiting.FindIndex(w => w.Kind == NoticeKind.Info);
            _waiting.RemoveAt(info >= 0 ? info : 0);
        }
        return _waiting.Contains(notice);
    }

    /// <summary>
    /// Moves the queue to <paramref name="nowUtc"/> and returns the notice to show now, or null. The shown notice ends at
    /// the end of its display time, or after <see cref="NoticeTiming.ShortenedDisplay"/> if a notice waits.
    /// </summary>
    public ChildNotice? Tick(DateTime nowUtc)
    {
        _waiting.RemoveAll(w => IsTooOld(w, nowUtc));

        if (Shown is { } shown)
        {
            var display = NoticeTiming.Display(shown.Kind, shown.HoldSeconds);
            if (_waiting.Count > 0 && display > NoticeTiming.ShortenedDisplay)
                display = NoticeTiming.ShortenedDisplay;
            if (nowUtc - ShownSinceUtc >= display)
                Shown = null;
        }

        if (Shown is null && _waiting.Count > 0)
        {
            Shown = _waiting[0];
            _waiting.RemoveAt(0);
            ShownSinceUtc = nowUtc;
        }
        return Shown;
    }

    /// <summary>Drops the shown and the waiting notices (a lock of the session). <see cref="LastTaken"/> stays.</summary>
    public void Clear()
    {
        Shown = null;
        _waiting.Clear();
    }

    private static bool IsTooOld(ChildNotice notice, DateTime nowUtc) => nowUtc - notice.CreatedUtc > NoticeTiming.MaxAge;
}
