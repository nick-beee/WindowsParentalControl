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

    private TimeSpan? _last;

    /// <summary>The wait before the next try after one more failure.</summary>
    public TimeSpan NextDelay()
    {
        var next = _last is { } last ? TimeSpan.FromTicks(Math.Min(last.Ticks * 2, Max.Ticks)) : First;
        _last = next;
        return next;
    }

    /// <summary>A valid answer: the next failure waits <see cref="First"/> again.</summary>
    public void Reset() => _last = null;
}
