using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Devices;

/// <summary>A stored day summary. <see cref="Summary"/> is the <see cref="UsageDay"/> JSON as the server saved it.</summary>
public sealed record UsageDayRow(string DeviceId, string Sid, DateOnly Date, int MinutesUsed, int BonusMinutes, string Summary,
    DateTimeOffset ReceivedUtc)
{
    /// <summary>The stored summary, without null items (a row of an older server can have them).</summary>
    public UsageDay Parse()
    {
        var day = PolicyJson.Deserialize<UsageDay>(System.Text.Encoding.UTF8.GetBytes(Summary));
        return day with
        {
            CategoryUsage = day.CategoryUsage ?? new Dictionary<string, int>(),
            AppActivity = (day.AppActivity ?? []).Where(a => a is not null && a.ProcessName is not null).ToList(),
            BlockedStarts = (day.BlockedStarts ?? []).Where(b => b is not null && b.FileName is not null && b.ExePath is not null).ToList(),
            GraceRequests = (day.GraceRequests ?? []).Where(g => g is not null).ToList(),
        };
    }
}

/// <summary>
/// The check of a usage upload (design D14). The PC is authenticated, but its texts are untrusted and its lists must
/// stay small: no null item, bounded string lengths, bounded list sizes. One bad value refuses the whole upload (400).
/// </summary>
public static class UsageUploadCheck
{
    public const int MaxDays = 400;
    public const int MaxCategories = 32;
    public const int MaxAppActivity = 5000;
    public const int MaxBlockedStarts = 1000;
    public const int MaxGraceRequests = 1000;
    /// <summary>A process or file name: the longest file name of Windows.</summary>
    public const int MaxNameLength = BlockedStartSummary.MaxFileNameLength;
    /// <summary>An exe path: the same limit as the PC (<see cref="AppActivityHour.MaxExePathLength"/>).</summary>
    public const int MaxPathLength = AppActivityHour.MaxExePathLength;
    /// <summary>An App Name (app-identity, design D5): the PC cuts it to 128 characters.</summary>
    public const int MaxAppNameLength = AppActivityHour.MaxAppNameLength;
    public const int MaxShortText = 64;

    /// <summary>The reason why the upload is refused, or null if it is valid.</summary>
    public static string? Error(UsageUpload upload)
    {
        if (upload.ControlTimeZone is { Length: > DeviceClock.MaxZoneIdLength })
            return "The Control Time Zone ID is too long.";
        if (upload.Days is null || upload.Days.Count > MaxDays)
            return $"An upload has at most {MaxDays} day summaries.";
        foreach (var day in upload.Days)
        {
            if (day is null || string.IsNullOrWhiteSpace(day.Sid) || day.Sid.Length > PairingService.MaxSidLength)
                return "A day summary or its SID is not valid.";
            if (day.MinutesUsed is < 0 or > 1440 || day.BonusMinutes is < 0 or > 100_000)
                return "The minutes of a day summary are out of range.";
            if (day.CategoryUsage is null || day.CategoryUsage.Count > MaxCategories
                || day.CategoryUsage.Any(kv => kv.Key.Length > MaxShortText || kv.Value is < 0 or > 1440))
                return "The Category Usage of a day summary is not valid.";
            if (day.AppActivity is null || day.AppActivity.Count > MaxAppActivity
                || day.AppActivity.Any(a => a is null || a.ProcessName is null || a.ProcessName.Length > MaxNameLength
                                            || a.AppName is { Length: > MaxAppNameLength } || a.ExePath is { Length: > MaxPathLength }
                                            || a.Hour is < 0 or > 23 || a.Minutes is < 0 or > 60))
                return "The App Activity of a day summary is not valid.";
            if (day.BlockedStarts is null || day.BlockedStarts.Count > MaxBlockedStarts
                || day.BlockedStarts.Any(b => b is null || b.FileName is null || b.FileName.Length > MaxNameLength
                                              || b.ExePath is null || b.ExePath.Length > MaxPathLength
                                              || b.ClosedCount < 0 || b.SuspendedCount < 0))
                return "The Blocked Starts of a day summary are not valid.";
            if (day.GraceRequests is null || day.GraceRequests.Count > MaxGraceRequests
                || day.GraceRequests.Any(g => g is null || g.Kind is null || g.Kind.Length > MaxShortText || g.Status is null
                                              || g.Status.Length > MaxShortText || g.RequestedStart is { Length: > MaxShortText }
                                              || g.RequestedEnd is { Length: > MaxShortText }))
                return "The Grace Requests of a day summary are not valid.";
        }
        return null;
    }
}

/// <summary>
/// The day summaries of the devices (table <c>usage_days</c>, design D14). A new summary of the same device, SID and
/// date replaces the stored one. The process names, file names and paths in a summary are untrusted text: the server
/// returns them as JSON strings, and the web admin shows them as text only.
/// </summary>
public static class UsageRepository
{
    public static void Replace(DbSession db, string deviceId, UsageDay day, DateTimeOffset nowUtc) => db.Execute(
        """
        INSERT INTO usage_days (device_id, sid, date, minutes_used, bonus_minutes, summary, received_at_utc)
        VALUES ($device, $sid, $date, $used, $bonus, $summary, $now)
        ON CONFLICT (device_id, sid, date) DO UPDATE SET minutes_used = excluded.minutes_used,
            bonus_minutes = excluded.bonus_minutes, summary = excluded.summary, received_at_utc = excluded.received_at_utc
        """,
        ("$device", deviceId), ("$sid", day.Sid), ("$date", PolicyRepository.Date(day.Date)), ("$used", day.MinutesUsed),
        ("$bonus", day.BonusMinutes), ("$summary", System.Text.Encoding.UTF8.GetString(PolicyJson.Serialize(day))),
        ("$now", DbSession.Time(nowUtc)));

    /// <summary>The summaries of the device from <paramref name="fromDate"/> to <paramref name="toDate"/>, by date and SID.</summary>
    public static List<UsageDayRow> Range(DbSession db, string deviceId, DateOnly fromDate, DateOnly toDate) => db.Query(
        """
        SELECT device_id, sid, date, minutes_used, bonus_minutes, summary, received_at_utc FROM usage_days
        WHERE device_id = $device AND date >= $from AND date <= $to ORDER BY date, sid
        """,
        r => new UsageDayRow(r.GetString(0), r.GetString(1), PolicyRepository.ParseDate(r.GetString(2)), r.GetInt32(3), r.GetInt32(4),
            r.GetString(5), DbSession.ParseTime(r.GetString(6))),
        ("$device", deviceId), ("$from", PolicyRepository.Date(fromDate)), ("$to", PolicyRepository.Date(toDate)));
}
