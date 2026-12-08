using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace ParentalControl.Domain.ParentMenu;

/// <summary>
/// The callback data of the Parent Menu of the PC bot (change <c>telegram-menu</c>, design D6):
/// <c>mn:&lt;stamp&gt;:&lt;code&gt;</c> or <c>mn:&lt;stamp&gt;:&lt;code&gt;:&lt;userId&gt;</c>. The stamp is the Unix second of
/// the render in base 36; it makes a menu expire and makes the buttons of an earlier render invalid. The data never
/// contains a name and has at most 64 bytes.
/// </summary>
public static class MenuCallback
{
    public const string Prefix = "mn";

    /// <summary>The limit of Telegram for <c>callback_data</c>, in bytes.</summary>
    public const int MaxBytes = 64;

    /// <summary>A menu is valid this long after its last render.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private const string Digits = "0123456789abcdefghijklmnopqrstuvwxyz";

    public static string Format(long stamp, string code, int? userId = null)
    {
        if (stamp < 0) throw new ArgumentOutOfRangeException(nameof(stamp));
        if (!MenuCodes.IsKnown(code)) throw new ArgumentException("Unknown menu code.", nameof(code));
        if (userId is < 0) throw new ArgumentOutOfRangeException(nameof(userId));
        var data = Prefix + ":" + StampText(stamp) + ":" + code
                   + (userId is { } id ? ":" + id.ToString(CultureInfo.InvariantCulture) : "");
        return Encoding.UTF8.GetByteCount(data) <= MaxBytes ? data : throw new InvalidOperationException("Callback data too long.");
    }

    /// <summary>Parses the data of a menu button. Each other form gives false.</summary>
    public static bool TryParse(string? data, out long stamp, out string code, out int? userId)
    {
        stamp = 0;
        code = "";
        userId = null;
        if (data is null || data.Length > MaxBytes)
            return false;
        var parts = data.Split(':');
        if (parts.Length is not (3 or 4) || parts[0] != Prefix || ParseStamp(parts[1]) is not { } s || !MenuCodes.IsKnown(parts[2]))
            return false;
        if (parts.Length == 4)
        {
            if (parts[3].Length is 0 or > 10 || !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                return false;
            userId = id;
        }
        stamp = s;
        code = parts[2];
        return true;
    }

    /// <summary>True if the menu of <paramref name="stamp"/> is older than <see cref="Lifetime"/> or from the future.</summary>
    public static bool IsExpired(long stamp, DateTimeOffset now)
    {
        var age = now.ToUnixTimeSeconds() - stamp;
        return age > (long)Lifetime.TotalSeconds || age < -60;
    }

    public static string StampText(long stamp)
    {
        if (stamp == 0) return "0";
        var chars = new StringBuilder();
        for (var v = stamp; v > 0; v /= 36)
            chars.Insert(0, Digits[(int)(v % 36)]);
        return chars.ToString();
    }

    /// <summary>The stamp of its base-36 text (1 to 8 characters of 0-9 and a-z), or null.</summary>
    public static long? ParseStamp(string text)
    {
        if (text.Length is 0 or > 8)
            return null;
        long value = 0;
        foreach (var c in text)
        {
            var digit = Digits.IndexOf(c);
            if (digit < 0) return null;
            value = value * 36 + digit;
        }
        return value;
    }
}

/// <summary>
/// The stamps of the menu messages of the PC bot in memory (design D6, D8). <see cref="Next"/> gives a stamp that is
/// larger than each earlier one, so two renders in one second differ. A tap is valid only with the stamp of the last
/// render of its message. A restart empties the map; then a stamp younger than <see cref="MenuCallback.Lifetime"/> is
/// accepted one time.
/// </summary>
public sealed class MenuStamps
{
    private readonly ConcurrentDictionary<long, long> _current = new();
    private readonly object _gate = new();
    private long _last;

    public long Next(DateTimeOffset now)
    {
        lock (_gate)
        {
            _last = Math.Max(now.ToUnixTimeSeconds(), _last + 1);
            return _last;
        }
    }

    /// <summary>True if a tap with <paramref name="stamp"/> on <paramref name="messageId"/> may act.</summary>
    public bool IsCurrent(long messageId, long stamp, DateTimeOffset now) =>
        !MenuCallback.IsExpired(stamp, now) && (!_current.TryGetValue(messageId, out var current) || current == stamp);

    /// <summary>Stores the stamp of the new render of a message and forgets expired entries.</summary>
    public void Set(long messageId, long stamp, DateTimeOffset now)
    {
        _current[messageId] = stamp;
        foreach (var entry in _current)
        {
            if (MenuCallback.IsExpired(entry.Value, now))
                _current.TryRemove(entry.Key, out _);
        }
    }
}
