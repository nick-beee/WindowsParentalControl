namespace ParentalControl.Domain.Sessions;

/// <summary>The decision of <see cref="LockMessageSlots.TryStart"/> for one lock of a session.</summary>
public enum LockMessageStart
{
    /// <summary>Send the message, then lock.</summary>
    Message,

    /// <summary>A message showed in the interval: lock without a message.</summary>
    NoMessage,

    /// <summary>Another lock of this session sends its message now. Do nothing: that lock locks after its message.</summary>
    Busy,
}

/// <summary>
/// The message before a lock, at most one time in an interval per session (issue #115). Two checks can overlap, and
/// a message waits up to some seconds. So a second lock of a session during the message of the first lock does
/// nothing (<see cref="LockMessageStart.Busy"/>): a lock without a message would close the message box that the child
/// reads. Only a message that showed takes the slot of the interval; after a message that did not show, the next
/// lock sends it again. Thread-safe.
/// </summary>
public sealed class LockMessageSlots(TimeSpan interval)
{
    private readonly object _gate = new();
    private readonly Dictionary<int, DateTime> _lastShown = new();
    private readonly HashSet<int> _running = new();

    /// <summary>Starts a lock of the session. Each result other than <see cref="LockMessageStart.Busy"/> needs a <see cref="Finish"/>.</summary>
    public LockMessageStart TryStart(int sessionId, DateTime nowUtc)
    {
        lock (_gate)
        {
            if (!_running.Add(sessionId))
                return LockMessageStart.Busy;
            return _lastShown.TryGetValue(sessionId, out var last) && nowUtc - last <= interval
                ? LockMessageStart.NoMessage
                : LockMessageStart.Message;
        }
    }

    /// <summary>
    /// Ends the lock of the session that <see cref="TryStart"/> started. <paramref name="shownAtUtc"/> is the start of the
    /// message that showed, or null if no message showed.
    /// </summary>
    public void Finish(int sessionId, DateTime? shownAtUtc)
    {
        lock (_gate)
        {
            _running.Remove(sessionId);
            if (shownAtUtc is { } shown)
                _lastShown[sessionId] = shown;
        }
    }
}
