namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The wait of the sync worker after a failed request to the Policy Server (design D4): 5 seconds, then two times the
/// last wait, at most 5 minutes. So the PC tries again at least every 5 minutes (spec "Fail closed when the server is
/// not available"). A valid answer of the server resets it.
/// </summary>
public sealed class ServerSyncBackoff
{
    public static readonly TimeSpan First = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Max = TimeSpan.FromMinutes(5);

    private readonly TimeSpan _max;
    private TimeSpan? _last;

    /// <param name="max">The longest wait; null gives <see cref="Max"/>.</param>
    public ServerSyncBackoff(TimeSpan? max = null) => _max = max is { } value && value >= First ? value : Max;

    /// <summary>The wait before the next try after one more failure.</summary>
    public TimeSpan NextDelay()
    {
        var next = _last is { } last ? TimeSpan.FromTicks(Math.Min(last.Ticks * 2, _max.Ticks)) : First;
        _last = next;
        return next;
    }

    /// <summary>A valid answer: the next failure waits <see cref="First"/> again.</summary>
    public void Reset() => _last = null;
}

/// <summary>The result of one poll of the sync worker.</summary>
public enum ServerPollOutcome
{
    /// <summary>A valid answer without a refusal: the worker polls again at once.</summary>
    Ok,

    /// <summary>
    /// The server answered, but the PC refused its revision or the apply failed. The commands of the answer ran. The
    /// server sends the same revision again at the next poll.
    /// </summary>
    RevisionRefused,

    /// <summary>No valid answer: a network, TLS or HTTP error, a removed Device (410) or a bad body.</summary>
    Failed,
}

/// <summary>
/// The wait of the sync worker after a poll (design D4, D9, D18). A connection failure waits 5 seconds to 5 minutes.
/// While the server sends a revision that the PC refuses, the wait stays at most <see cref="RefusedRevisionMax"/>, so a
/// Server Command (2 minutes until its expiry) still arrives in time. A valid answer resets both.
/// </summary>
public sealed class ServerSyncRetry
{
    public static readonly TimeSpan RefusedRevisionMax = TimeSpan.FromSeconds(30);

    private readonly ServerSyncBackoff _connection = new();
    private readonly ServerSyncBackoff _refused = new(RefusedRevisionMax);

    /// <summary>The wait after <paramref name="outcome"/>, or null for no wait.</summary>
    public TimeSpan? DelayAfter(ServerPollOutcome outcome)
    {
        switch (outcome)
        {
            case ServerPollOutcome.Ok:
                _connection.Reset();
                _refused.Reset();
                return null;
            case ServerPollOutcome.RevisionRefused:
                // The server answered: the connection works.
                _connection.Reset();
                return _refused.NextDelay();
            default:
                return _connection.NextDelay();
        }
    }
}
