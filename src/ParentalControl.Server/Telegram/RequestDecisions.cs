using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Security;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// The Request Decisions (server-telegram, design D8): signed with the Server Signing Key, delivered on the poll of
/// their device until it confirms them, at most 7 days. As with the Server Commands, only a decision that was never
/// delivered ends a held poll early; a delivered decision without an ack goes again with the next answer.
/// </summary>
public static class RequestDecisions
{
    /// <summary>Signs and stores a decision in the transaction of the answer. Returns its id.</summary>
    public static string Create(DbSession db, ServerSigningKey key, string deviceId, long graceRequestId, long localRequestId, string kind,
        int? minutes, DateOnly? date, int? dayOfWeek, string? start, string? end, int? presetReason, string? customReason, long minRevision,
        DateTimeOffset nowUtc)
    {
        var document = new RequestDecisionDocument(RequestDecisionCheck.NewDecisionId(), deviceId, localRequestId, kind, minutes, date,
            dayOfWeek, start, end, presetReason, customReason, minRevision, nowUtc + RequestDecisionCheck.Lifetime);
        if (RequestDecisionCheck.ShapeError(document) is { } error)
            throw new InvalidOperationException("The server made a decision that the PC refuses: " + error);
        var bytes = PolicyJson.Serialize(document);
        db.Execute(
            """
            INSERT INTO request_decisions (decision_id, device_id, grace_request_id, document, signature, created_at_utc, not_after_utc)
            VALUES ($id, $device, $request, $document, $signature, $now, $notAfter)
            """,
            ("$id", document.DecisionId), ("$device", deviceId), ("$request", graceRequestId), ("$document", bytes),
            ("$signature", key.Sign(bytes)), ("$now", DbSession.Time(nowUtc)), ("$notAfter", DbSession.Time(document.NotAfter)));
        return document.DecisionId;
    }

    /// <summary>True if the device has a decision that no poll answer carried yet and that is not expired.</summary>
    public static bool HasUndelivered(DbSession db, string deviceId, DateTimeOffset nowUtc) => (db.ScalarLong(
        """
        SELECT COUNT(*) FROM request_decisions
        WHERE device_id = $device AND acked_at_utc IS NULL AND delivered_at_utc IS NULL AND not_after_utc >= $now
        """,
        ("$device", deviceId), ("$now", DbSession.Time(nowUtc))) ?? 0) > 0;

    /// <summary>True if the device has a decision without an ack that is not expired.</summary>
    public static bool HasOpen(DbSession db, string deviceId, DateTimeOffset nowUtc) => (db.ScalarLong(
        "SELECT COUNT(*) FROM request_decisions WHERE device_id = $device AND acked_at_utc IS NULL AND not_after_utc >= $now",
        ("$device", deviceId), ("$now", DbSession.Time(nowUtc))) ?? 0) > 0;

    /// <summary>Each decision of the device without an ack that is not expired, the oldest first; marks them as delivered.</summary>
    public static List<SignedDocument> TakeOpen(DbSession db, string deviceId, DateTimeOffset nowUtc)
    {
        var rows = db.Query(
            """
            SELECT document, signature FROM request_decisions
            WHERE device_id = $device AND acked_at_utc IS NULL AND not_after_utc >= $now ORDER BY created_at_utc, decision_id
            """,
            r => new SignedDocument((byte[])r[0], (byte[])r[1]), ("$device", deviceId), ("$now", DbSession.Time(nowUtc)));
        db.Execute(
            """
            UPDATE request_decisions SET delivered_at_utc = $now
            WHERE device_id = $device AND acked_at_utc IS NULL AND delivered_at_utc IS NULL AND not_after_utc >= $now
            """,
            ("$device", deviceId), ("$now", DbSession.Time(nowUtc)));
        return rows;
    }

    /// <summary>Sets the ack of the decision. False if the decision does not exist or belongs to another device.</summary>
    public static bool Ack(DbSession db, string deviceId, string decisionId, DateTimeOffset nowUtc)
    {
        var owner = db.Scalar("SELECT device_id FROM request_decisions WHERE decision_id = $id", ("$id", decisionId)) as string;
        if (!string.Equals(owner, deviceId, StringComparison.Ordinal))
            return false;
        db.Execute("UPDATE request_decisions SET acked_at_utc = IFNULL(acked_at_utc, $now) WHERE decision_id = $id",
            ("$now", DbSession.Time(nowUtc)), ("$id", decisionId));
        return true;
    }
}
