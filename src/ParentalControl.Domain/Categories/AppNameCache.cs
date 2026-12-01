namespace ParentalControl.Domain.Categories;

/// <summary>The last-write time and the size of a file: the cache reads an exe again only when one of them changed.</summary>
public readonly record struct FileStamp(DateTime LastWriteUtc, long Length);

/// <summary>The result of one App Name lookup: the App Name (or <c>""</c>) and the first read error, if any.</summary>
public readonly record struct AppNameLookupResult(string Name, Exception? Error);

/// <summary>
/// The cache of the App Names (app-identity, design D4), as pure logic: the I/O comes in as callbacks, the time from a
/// <see cref="TimeProvider"/>. The key is the canonical exe path, ignoring case. The cache checks the last-write time and
/// the size of a cached exe at most every <see cref="RecheckInterval"/>, and reads the exe again only if they changed.
/// A lookup with an error keeps its result for <see cref="RecheckInterval"/> and then reads again. It reports the
/// error of a path only one time. It holds at most <see cref="Capacity"/> entries; the oldest entry goes first.
/// <see cref="Get"/> never throws.
/// </summary>
public sealed class AppNameCache
{
    public static readonly TimeSpan RecheckInterval = TimeSpan.FromMinutes(10);
    public const int Capacity = 512;

    private sealed class Entry
    {
        public required string Name;
        public FileStamp? Stamp;
        public bool Failed;
        public bool Reported;
        public DateTimeOffset CheckedAt;
        public long Order;
    }

    private readonly Func<string, FileStamp?> _stat;
    private readonly Func<string, AppNameLookupResult> _lookup;
    private readonly Action<string, Exception> _reportError;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private long _nextOrder;

    /// <param name="stat">The stamp of a file, or null if the file does not exist. It can throw.</param>
    /// <param name="lookup">The App Name of an exe (<see cref="AppNameResolver.Resolve"/> with the I/O). It can throw.</param>
    /// <param name="reportError">Called one time for each path with an error (the service writes a warning to the log).</param>
    public AppNameCache(Func<string, FileStamp?> stat, Func<string, AppNameLookupResult> lookup, Action<string, Exception> reportError,
        TimeProvider? time = null)
    {
        _stat = stat ?? throw new ArgumentNullException(nameof(stat));
        _lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        _reportError = reportError ?? throw new ArgumentNullException(nameof(reportError));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The number of cached paths.</summary>
    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    /// <summary>The App Name of the exe, or <c>""</c>. Never throws.</summary>
    public string Get(string? exePath)
    {
        var path = WindowsPath.Canonicalize(exePath);
        if (path is null)
            return "";
        var now = _time.GetUtcNow();

        Entry? cached;
        lock (_gate)
        {
            if (_entries.TryGetValue(path, out cached) && now - cached.CheckedAt < RecheckInterval)
                return cached.Name;
        }

        // The file I/O runs outside the lock.
        FileStamp? stamp = null;
        Exception? error = null;
        try { stamp = _stat(path); }
        catch (Exception ex) { error = ex; }

        if (cached is not null && !cached.Failed && error is null && stamp is not null && stamp == cached.Stamp)
        {
            lock (_gate)
                cached.CheckedAt = now;
            return cached.Name;
        }

        var name = "";
        try
        {
            var result = _lookup(path);
            name = result.Name ?? "";
            error ??= result.Error;
        }
        catch (Exception ex)
        {
            name = "";
            error ??= ex;
        }

        var report = false;
        lock (_gate)
        {
            var reported = _entries.TryGetValue(path, out var old) && old.Reported;
            if (old is null && _entries.Count >= Capacity)
                Evict();
            report = error is not null && !reported;
            _entries[path] = new Entry
            {
                Name = name,
                Stamp = stamp,
                Failed = error is not null,
                Reported = reported || report,
                CheckedAt = now,
                Order = old?.Order ?? _nextOrder++,
            };
        }

        if (report)
        {
            try { _reportError(path, error!); }
            catch (Exception) { /* A failed log write must not stop the count. */ }
        }
        return name;
    }

    private void Evict()
    {
        string? oldest = null;
        var order = long.MaxValue;
        foreach (var (key, entry) in _entries)
        {
            if (entry.Order < order)
            {
                order = entry.Order;
                oldest = key;
            }
        }
        if (oldest is not null)
            _entries.Remove(oldest);
    }
}
