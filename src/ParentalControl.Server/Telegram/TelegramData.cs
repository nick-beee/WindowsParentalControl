using System.Globalization;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Telegram;

/// <summary>A row of <c>grace_requests</c> on the server. <see cref="Reason"/> is the untrusted text of the child.</summary>
public sealed record GraceRow(long Id, string DeviceId, long LocalId, string Sid, string Username, string Kind, int Minutes, DateOnly Date,
    DateOnly? TargetDate, string? RequestedStart, string? RequestedEnd, string Reason, DateTimeOffset CreatedAt, string State)
{
    public bool IsPending => State == GraceRequests.StatePending;
}

/// <summary>The Grace Requests of the devices (design D7).</summary>
public static class GraceRequests
{
    public const string StatePending = "pending";
    public const string StateApproved = "approved";
    public const string StateDeclined = "declined";

    /// <summary>Stores the request; a second send of the same local id changes nothing. Returns true for a new row.</summary>
    public static bool Insert(DbSession db, string deviceId, DeviceGraceRequest r, DateTimeOffset nowUtc) => db.Execute(
        """
        INSERT INTO grace_requests (device_id, local_id, sid, username, kind, minutes, date, target_date, requested_start, requested_end,
            reason, created_at, received_at_utc, state)
        VALUES ($device, $local, $sid, $user, $kind, $minutes, $date, $target, $start, $end, $reason, $created, $now, 'pending')
        ON CONFLICT (device_id, local_id) DO NOTHING
        """,
        ("$device", deviceId), ("$local", r.LocalId), ("$sid", r.Sid), ("$user", r.Username), ("$kind", r.Kind), ("$minutes", r.Minutes),
        ("$date", PolicyRepository.Date(r.Date)), ("$target", r.TargetDate is { } t ? PolicyRepository.Date(t) : null),
        ("$start", r.RequestedStart), ("$end", r.RequestedEnd), ("$reason", r.Reason ?? ""),
        ("$created", r.CreatedAt.ToString("O", CultureInfo.InvariantCulture)), ("$now", DbSession.Time(nowUtc))) > 0;

    private const string Columns =
        "id, device_id, local_id, sid, username, kind, minutes, date, target_date, requested_start, requested_end, reason, created_at, state";

    public static GraceRow? Get(DbSession db, long id) =>
        db.QuerySingle($"SELECT {Columns} FROM grace_requests WHERE id = $id", Map, ("$id", id));

    /// <summary>The requests without a sent card, the oldest first.</summary>
    public static List<GraceRow> WithoutCard(DbSession db, int limit) => db.Query(
        $"SELECT {Columns} FROM grace_requests WHERE card_sent_at_utc IS NULL AND state = 'pending' ORDER BY id LIMIT $limit",
        Map, ("$limit", limit));

    public static List<GraceRow> Pending(DbSession db, string deviceId) => db.Query(
        $"SELECT {Columns} FROM grace_requests WHERE device_id = $device AND state = 'pending' ORDER BY id", Map, ("$device", deviceId));

    public static void MarkCardSent(DbSession db, long id, DateTimeOffset nowUtc) => db.Execute(
        "UPDATE grace_requests SET card_sent_at_utc = $now WHERE id = $id", ("$now", DbSession.Time(nowUtc)), ("$id", id));

    public static void CountCardAttempt(DbSession db, long id) =>
        db.Execute("UPDATE grace_requests SET card_attempts = card_attempts + 1 WHERE id = $id", ("$id", id));

    public static void Decide(DbSession db, long id, string state, DateTimeOffset nowUtc) => db.Execute(
        "UPDATE grace_requests SET state = $state, decided_at_utc = $now WHERE id = $id AND state = 'pending'",
        ("$state", state), ("$now", DbSession.Time(nowUtc)), ("$id", id));

    private static GraceRow Map(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt32(6),
        PolicyRepository.ParseDate(r.GetString(7)), r.IsDBNull(8) ? null : PolicyRepository.ParseDate(r.GetString(8)),
        r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10), r.GetString(11),
        DateTimeOffset.Parse(r.GetString(12), CultureInfo.InvariantCulture), r.GetString(13));
}

/// <summary>A row of <c>parent_alerts</c>.</summary>
public sealed record AlertRow(string DeviceId, string AlertId, string Kind, ParentAlertPayload Payload, DateTimeOffset EventTime, int Attempts);

/// <summary>The Parent Alerts of the devices (design D6).</summary>
public static class ParentAlerts
{
    /// <summary>The kind of the notice of the server when a device sends more than 60 alerts in one hour.</summary>
    public const string KindCapNotice = "cap_notice";

    public static bool Exists(DbSession db, string deviceId, string alertId) => (db.ScalarLong(
        "SELECT COUNT(*) FROM parent_alerts WHERE device_id = $device AND alert_id = $id", ("$device", deviceId), ("$id", alertId)) ?? 0) > 0;

    public static void Insert(DbSession db, string deviceId, string alertId, string kind, ParentAlertPayload payload, DateTimeOffset eventTime,
        DateTimeOffset nowUtc, bool dropped) => db.Execute(
        """
        INSERT OR IGNORE INTO parent_alerts (device_id, alert_id, kind, payload, event_time, received_at_utc, dropped)
        VALUES ($device, $id, $kind, $payload, $event, $now, $dropped)
        """,
        ("$device", deviceId), ("$id", alertId), ("$kind", kind), ("$payload", System.Text.Encoding.UTF8.GetString(PolicyJson.Serialize(payload))),
        ("$event", DbSession.Time(eventTime)), ("$now", DbSession.Time(nowUtc)), ("$dropped", dropped ? 1 : 0));

    /// <summary>The unsent alerts, in the order of their event time (stored in UTC, so the text order is the time order).</summary>
    public static List<AlertRow> Unsent(DbSession db, int limit) => db.Query(
        """
        SELECT device_id, alert_id, kind, payload, event_time, attempts FROM parent_alerts
        WHERE sent_at_utc IS NULL AND dropped = 0 ORDER BY event_time, rowid LIMIT $limit
        """,
        r => new AlertRow(r.GetString(0), r.GetString(1), r.GetString(2),
            PolicyJson.Deserialize<ParentAlertPayload>(System.Text.Encoding.UTF8.GetBytes(r.GetString(3))),
            DbSession.ParseTime(r.GetString(4)), r.GetInt32(5)),
        ("$limit", limit));

    public static void MarkSent(DbSession db, string deviceId, string alertId, DateTimeOffset nowUtc) => db.Execute(
        "UPDATE parent_alerts SET sent_at_utc = $now WHERE device_id = $device AND alert_id = $id",
        ("$now", DbSession.Time(nowUtc)), ("$device", deviceId), ("$id", alertId));

    public static void CountAttempt(DbSession db, string deviceId, string alertId) => db.Execute(
        "UPDATE parent_alerts SET attempts = attempts + 1 WHERE device_id = $device AND alert_id = $id", ("$device", deviceId), ("$id", alertId));

    /// <summary>The hour key of the cap: the UTC hour of <paramref name="nowUtc"/>.</summary>
    public static string Hour(DateTimeOffset nowUtc) => nowUtc.UtcDateTime.ToString("yyyy-MM-ddTHH", CultureInfo.InvariantCulture);
}
