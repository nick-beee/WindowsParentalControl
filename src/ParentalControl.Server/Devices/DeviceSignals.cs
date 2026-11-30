using System.Collections.Concurrent;

namespace ParentalControl.Server.Devices;

/// <summary>
/// The in-process notice for the open polls (design D4, D18). A poll takes <see cref="Next"/> before it reads the
/// database, and waits for that task. A change calls <see cref="Wake"/> after its transaction commits. So a change
/// that commits between the read and the wait still ends the wait, and the poll reads the database again.
/// </summary>
public sealed class DeviceSignals
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _signals = new(StringComparer.Ordinal);
    private int _waiting;

    /// <summary>The number of polls that wait now. Tests use it to know when to move the fake clock.</summary>
    public int Waiting => Volatile.Read(ref _waiting);

    /// <summary>A task that completes at the next <see cref="Wake"/> of the device.</summary>
    public Task Next(string deviceId) =>
        _signals.GetOrAdd(deviceId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    /// <summary>Ends each wait of the device. Call it after the commit of the change.</summary>
    public void Wake(string deviceId)
    {
        if (_signals.TryRemove(deviceId, out var signal))
            signal.TrySetResult();
    }

    public void Wake(IEnumerable<string> deviceIds)
    {
        foreach (var id in deviceIds)
            Wake(id);
    }

    /// <summary>Waits for the signal, the end of the hold or the cancellation. Returns true for a signal.</summary>
    public async Task<bool> WaitAsync(Task signal, TimeSpan hold, TimeProvider time, CancellationToken cancellationToken)
    {
        if (hold <= TimeSpan.Zero)
            return signal.IsCompleted;
        Interlocked.Increment(ref _waiting);
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var delay = Task.Delay(hold, time, stop.Token);
            var first = await Task.WhenAny(signal, delay);
            stop.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return first == signal;
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }
    }
}
