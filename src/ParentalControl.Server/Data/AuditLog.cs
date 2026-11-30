namespace ParentalControl.Server.Data;

/// <summary>One row of <c>audit_log</c>.</summary>
public sealed record AuditEntry(long Id, DateTimeOffset AtUtc, string Actor, string Action, string? DeviceId, string Details);

/// <summary>
/// The audit log: who changed what (design Risks: two parents edit at the same time). Write the entry in the same
/// transaction as the change. Each policy route writes one entry (task 4.1).
/// </summary>
public static class AuditLog
{
    /// <summary>The actor of the command line tool <c>pcserver</c>.</summary>
    public const string CliActor = "cli";

    /// <summary>The actor of a request with an Admin Session: "admin" and the source address.</summary>
    public static string AdminActor(string source) => "admin@" + source;

    public static void Write(DbSession db, DateTimeOffset nowUtc, string actor, string action, string? deviceId = null, string details = "") =>
        db.Execute(
            "INSERT INTO audit_log (at_utc, actor, action, device_id, details) VALUES ($at, $actor, $action, $device, $details)",
            ("$at", DbSession.Time(nowUtc)), ("$actor", actor), ("$action", action), ("$device", deviceId), ("$details", details));

    public static List<AuditEntry> Recent(DbSession db, int limit = 100) => db.Query(
        "SELECT id, at_utc, actor, action, device_id, details FROM audit_log ORDER BY id DESC LIMIT $limit",
        r => new AuditEntry(r.GetInt64(0), DbSession.ParseTime(r.GetString(1)), r.GetString(2), r.GetString(3),
            r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5)),
        ("$limit", limit));
}
