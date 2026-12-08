namespace ParentalControl.Domain.Notices;

/// <summary>
/// The Child Notices of the Session Agent for the Notice Overlay (change <c>child-overlay-notices</c>, design D5, D10):
/// one shown notice and at most <see cref="MaxWaiting"/> waiting notices. Each call gets the time. Not thread-safe: the
/// agent uses it on the UI thread.
/// <para>
/// During a lock of the session the queue is paused: it shows nothing, drops each warning and keeps each information
/// notice (a request answer, a parent message) for the time after the unlock. The age of a kept notice starts again at
/// the unlock.
/// </para>
/// </summary>
public sealed class NoticeDisplayQueue
{
    public const int MaxWaiting = 3;

    // Each waiting notice with the start of its age: its creation, or the last unlock.
    private readonly List<(ChildNotice Notice, DateTime AgeFromUtc)> _waiting = [];

    /// <summary>The notice that the overlay shows, or null.</summary>
    public ChildNotice? Shown { get; private set; }

    /// <summary>The start of the display of <see cref="Shown"/>.</summary>
    public DateTime ShownSinceUtc { get; private set; }

    /// <summary>The highest number that the queue took. The agent sends it as <c>noticeAck</c>.</summary>
    public long LastTaken { get; private set; }

    /// <summary>True during a lock of the session.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>The waiting notices, the oldest first.</summary>
    public IReadOnlyList<ChildNotice> Waiting => _waiting.Select(w => w.Notice).ToList();

    /// <summary>True if no notice is shown and none waits.</summary>
    public bool IsEmpty => Shown is null && _waiting.Count == 0;

    /// <summary>
    /// Takes a notice. A number up to <see cref="LastTaken"/> is ignored (the service repeats a notice until the
    /// confirmation). A notice older than <see cref="NoticeTiming.MaxAge"/>, and a warning during a pause, is taken but
    /// not shown. Returns true if the notice waits for the display.
    /// </summary>
    public bool Add(ChildNotice notice, DateTime nowUtc)
    {
        if (notice.Id <= LastTaken) return false;
        LastTaken = notice.Id;
        if (nowUtc - notice.CreatedUtc > NoticeTiming.MaxAge) return false;
        if (IsPaused && notice.Kind != NoticeKind.Info) return false;

        // Only an exact copy replaces a waiting notice: the titles are often the same for different messages.
        var same = _waiting.FindIndex(w => w.Notice.Title == notice.Title && w.Notice.Text == notice.Text);
        if (same >= 0)
        {
            _waiting[same] = (notice, notice.CreatedUtc);
            return true;
        }

        _waiting.Add((notice, notice.CreatedUtc));
        if (_waiting.Count > MaxWaiting)
        {
            var info = _waiting.FindIndex(w => w.Notice.Kind == NoticeKind.Info);
            _waiting.RemoveAt(info >= 0 ? info : 0);
        }
        return _waiting.Exists(w => ReferenceEquals(w.Notice, notice));
    }

    /// <summary>
    /// Moves the queue to <paramref name="nowUtc"/> and returns the notice to show now, or null. The shown notice ends at
    /// the end of its display time, or after <see cref="NoticeTiming.ShortenedDisplay"/> if a notice waits. During a
    /// pause it returns null.
    /// </summary>
    public ChildNotice? Tick(DateTime nowUtc)
    {
        if (IsPaused) return null;
        _waiting.RemoveAll(w => nowUtc - w.AgeFromUtc > NoticeTiming.MaxAge);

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
            Shown = _waiting[0].Notice;
            _waiting.RemoveAt(0);
            ShownSinceUtc = nowUtc;
        }
        return Shown;
    }

    /// <summary>
    /// A lock of the session: drops each warning, keeps each information notice (also the shown one, at the front) and
    /// shows nothing until <see cref="Resume"/>.
    /// </summary>
    public void Pause()
    {
        if (IsPaused) return;
        IsPaused = true;
        if (Shown is { Kind: NoticeKind.Info } shown)
            _waiting.Insert(0, (shown, shown.CreatedUtc));
        Shown = null;
        _waiting.RemoveAll(w => w.Notice.Kind != NoticeKind.Info);
        while (_waiting.Count > MaxWaiting) _waiting.RemoveAt(0);
    }

    /// <summary>The unlock: the kept notices show again, and their age starts at <paramref name="nowUtc"/>.</summary>
    public void Resume(DateTime nowUtc)
    {
        if (!IsPaused) return;
        IsPaused = false;
        for (var i = 0; i < _waiting.Count; i++)
            _waiting[i] = (_waiting[i].Notice, nowUtc);
    }

    /// <summary>Drops the shown and the waiting notices. <see cref="LastTaken"/> stays.</summary>
    public void Clear()
    {
        Shown = null;
        _waiting.Clear();
    }
}
