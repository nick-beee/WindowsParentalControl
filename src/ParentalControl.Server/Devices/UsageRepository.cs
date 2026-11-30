using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Devices;

/// <summary>A stored day summary. <see cref="Summary"/> is the <see cref="UsageDay"/> JSON as the server saved it.</summary>
public sealed record UsageDayRow(string DeviceId, string Sid, DateOnly Date, int MinutesUsed, int BonusMinutes, string Summary,
    DateTimeOffset ReceivedUtc)
{
    public UsageDay Parse() => PolicyJson.Deserialize<UsageDay>(System.Text.Encoding.UTF8.GetBytes(Summary));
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
