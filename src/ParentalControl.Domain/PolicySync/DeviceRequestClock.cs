namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The request time of the PC (design D5). The child can change the system clock, so the PC keeps the <c>Date</c> of
/// the last valid server answer and the monotonic clock (<c>Environment.TickCount64</c>) at that answer. The server
/// time is that <c>Date</c> plus the elapsed monotonic time. Before the first server answer after a start, only the
/// system clock is available.
/// <para>
/// Contract for the sync worker: call <see cref="RecordServerDate"/> with the <c>Date</c> of each valid server answer
/// before it checks the Server Commands of that answer. A Server Command uses only <see cref="ServerNow"/>, never the
/// system clock (design D18).
/// </para>
/// </summary>
public sealed class DeviceRequestClock
{
    private readonly Func<DateTimeOffset> _systemUtcNow;
    private readonly Func<long> _monotonicMilliseconds;
    private readonly object _gate = new();
    private DateTimeOffset? _serverDate;
    private long _anchorMilliseconds;

    /// <param name="systemUtcNow">The system clock (the fallback before the first server answer).</param>
    /// <param name="monotonicMilliseconds">A monotonic clock in milliseconds, for example <c>Environment.TickCount64</c>.</param>
    public DeviceRequestClock(Func<DateTimeOffset> systemUtcNow, Func<long> monotonicMilliseconds)
    {
        _systemUtcNow = systemUtcNow ?? throw new ArgumentNullException(nameof(systemUtcNow));
        _monotonicMilliseconds = monotonicMilliseconds ?? throw new ArgumentNullException(nameof(monotonicMilliseconds));
    }

    /// <summary>A clock with the real system clock and <c>Environment.TickCount64</c>.</summary>
    public static DeviceRequestClock CreateDefault() => new(() => DateTimeOffset.UtcNow, () => Environment.TickCount64);

    /// <summary>True after the first <see cref="RecordServerDate"/>.</summary>
    public bool HasServerTime
    {
        get { lock (_gate) return _serverDate.HasValue; }
    }

    /// <summary>Saves the <c>Date</c> of a valid server answer and the monotonic time now.</summary>
    public void RecordServerDate(DateTimeOffset serverDate)
    {
        var now = _monotonicMilliseconds();
        lock (_gate)
        {
            _serverDate = serverDate.ToUniversalTime();
            _anchorMilliseconds = now;
        }
    }

    /// <summary>The server time now (the last server <c>Date</c> plus the elapsed monotonic time), or null before the first answer.</summary>
    public DateTimeOffset? ServerNow
    {
        get
        {
            var now = _monotonicMilliseconds();
            lock (_gate)
            {
                if (_serverDate is not { } date)
                    return null;
                return date + TimeSpan.FromMilliseconds(Math.Max(0, now - _anchorMilliseconds));
            }
        }
    }

    /// <summary>
    /// The time for a request signature: <see cref="ServerNow"/>, or the system clock before the first server answer.
    /// A wrong system clock then gives a refused request, which is a connection error (fail closed).
    /// </summary>
    public DateTimeOffset RequestTime => ServerNow ?? _systemUtcNow().ToUniversalTime();
}
