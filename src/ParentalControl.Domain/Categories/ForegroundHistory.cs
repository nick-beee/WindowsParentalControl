namespace ParentalControl.Domain.Categories;

/// <summary>The result of <see cref="ForegroundHistory.Record"/>.</summary>
public enum ForegroundRecord
{
    /// <summary>The path was in the set already.</summary>
    Recorded,
    /// <summary>The path is new in the set of the user and day. The caller stores it, so that the set survives a
    /// service restart.</summary>
    Added,
    /// <summary>The path is not an absolute Windows path. The set does not change. This is not a full set: the
    /// service applies no full-set lock for it. Such an exe is never suspended (<see cref="ProtectedPrograms.IsProtected"/>),
    /// so the rule of a program that is never suspended limits it.</summary>
    InvalidPath,
    /// <summary>The set of the user and day is full and the path is not in it (N14): the service applies the full-set
    /// lock.</summary>
    Full,
}

/// <summary>
/// The exe paths that were a Foreground Window of each Restricted User on the current day: the distinct exes of the
/// Read entries of the Session Probe samples (session-probe-and-agent-channel, design D5). Only these exes are suspend
/// candidates. The service stores each <see cref="ForegroundRecord.Added"/> path and gives the stored paths of the day
/// to <see cref="Restore"/> after a service start (#133). The set is thread-safe.
/// <para>
/// It holds at most <see cref="MaxPathsPerUser"/> paths per user and day as a bound on memory. A child needs 60,000
/// different exe files, each seen in a sample about every 5 seconds, to fill it. A full set fails closed (N14):
/// <see cref="Record"/> returns <see cref="ForegroundRecord.Full"/> for a new path, and the service applies the Enforced
/// Workstation Lock, because that exe is not a suspend candidate.
/// </para>
/// </summary>
public sealed class ForegroundHistory
{
    public const int MaxPathsPerUser = 60_000;

    private readonly object _gate = new();
    private readonly Dictionary<int, (DateOnly Date, HashSet<string> Paths)> _byUser = new();

    /// <summary>Records a path. A path that is not absolute is not recorded.</summary>
    public ForegroundRecord Record(int userId, DateOnly date, string? exePath)
    {
        var canonical = WindowsPath.Canonicalize(exePath);
        if (canonical is null)
            return ForegroundRecord.InvalidPath;

        lock (_gate)
        {
            if (!_byUser.TryGetValue(userId, out var entry) || entry.Date != date)
            {
                entry = (date, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                _byUser[userId] = entry;
            }

            if (entry.Paths.Contains(canonical))
                return ForegroundRecord.Recorded;
            if (entry.Paths.Count >= MaxPathsPerUser)
                return ForegroundRecord.Full;
            entry.Paths.Add(canonical);
            return ForegroundRecord.Added;
        }
    }

    /// <summary>
    /// Adds the stored paths of a user and day to the set, for example after a service start. A path that is not
    /// absolute is skipped. The cap of <see cref="MaxPathsPerUser"/> applies. A set of an earlier day is replaced; stored
    /// paths of another day than the set of the user are skipped if the set is of a later day.
    /// </summary>
    /// <returns>The count of paths that were new in the set.</returns>
    public int Restore(int userId, DateOnly date, IEnumerable<string> exePaths)
    {
        var added = 0;
        lock (_gate)
        {
            if (_byUser.TryGetValue(userId, out var entry) && entry.Date > date)
                return 0;
            if (entry.Paths is null || entry.Date != date)
            {
                entry = (date, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                _byUser[userId] = entry;
            }

            foreach (var path in exePaths)
            {
                var canonical = WindowsPath.Canonicalize(path);
                if (canonical is null || entry.Paths.Count >= MaxPathsPerUser)
                    continue;
                if (entry.Paths.Add(canonical))
                    added++;
            }
        }
        return added;
    }

    public bool WasForeground(int userId, DateOnly date, string? exePath)
    {
        var canonical = WindowsPath.Canonicalize(exePath);
        if (canonical is null)
            return false;

        lock (_gate)
            return _byUser.TryGetValue(userId, out var entry) && entry.Date == date && entry.Paths.Contains(canonical);
    }
}
