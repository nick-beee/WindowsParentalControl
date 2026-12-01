using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;

namespace ParentalControl.Server.Devices;

/// <summary>One row of <c>devices</c>.</summary>
/// <param name="AppliedRevision">The revision that the device named in its last poll (<c>after</c>), or null before the first poll.</param>
public sealed record DeviceRow(
    string DeviceId,
    string Name,
    byte[] PublicKey,
    string? ControlTimeZone,
    DateTimeOffset PairedAtUtc,
    bool Confirmed,
    DateTimeOffset? LastContactUtc,
    long? AppliedRevision,
    DateTimeOffset? RemovedAtUtc)
{
    public bool IsRemoved => RemovedAtUtc.HasValue;
}

/// <summary>One row of <c>device_users</c>: a local Windows user that the PC reported.</summary>
public sealed record DeviceUserRow(string DeviceId, string Sid, string Username, bool IsRestricted);

/// <summary>The devices (table <c>devices</c>) and their reported users (<c>device_users</c>).</summary>
public static class DeviceRepository
{
    private const string Columns =
        "device_id, name, public_key, control_time_zone, paired_at_utc, confirmed, last_contact_utc, applied_revision, removed_at_utc";

    public static DeviceRow? Get(DbSession db, string deviceId) =>
        db.QuerySingle($"SELECT {Columns} FROM devices WHERE device_id = $id", Map, ("$id", deviceId));

    public static List<DeviceRow> All(DbSession db) =>
        db.Query($"SELECT {Columns} FROM devices ORDER BY paired_at_utc, device_id", Map);

    /// <summary>The Device IDs of each device that is not removed: they get a revision for a global change.</summary>
    public static List<string> ActiveIds(DbSession db) =>
        db.Query("SELECT device_id FROM devices WHERE removed_at_utc IS NULL ORDER BY device_id", r => r.GetString(0));

    public static void Insert(DbSession db, string deviceId, string name, byte[] publicKey, string? controlTimeZone, DateTimeOffset nowUtc) =>
        db.Execute(
            """
            INSERT INTO devices (device_id, name, public_key, control_time_zone, paired_at_utc, confirmed)
            VALUES ($id, $name, $key, $zone, $now, 0)
            """,
            ("$id", deviceId), ("$name", name), ("$key", publicKey), ("$zone", controlTimeZone), ("$now", DbSession.Time(nowUtc)));

    /// <summary>
    /// Records a valid signed request: the time of the contact, and the confirmation of the Pairing. The PC writes its
    /// <c>server_link</c> row only after the parent confirmed the fingerprint, so its first signed request (other than
    /// the "Cancel" of the Pairing) is the confirmation (design D7, task 5.4).
    /// </summary>
    public static void RecordContact(DbSession db, string deviceId, DateTimeOffset nowUtc, bool confirms) => db.Execute(
        "UPDATE devices SET last_contact_utc = $now, confirmed = CASE WHEN $confirms THEN 1 ELSE confirmed END WHERE device_id = $id",
        ("$now", DbSession.Time(nowUtc)), ("$confirms", confirms ? 1 : 0), ("$id", deviceId));

    /// <summary>Saves the revision that the device named in its poll (<c>after</c>): its applied revision.</summary>
    public static void SetAppliedRevision(DbSession db, string deviceId, long revision) => db.Execute(
        "UPDATE devices SET applied_revision = $rev WHERE device_id = $id", ("$rev", revision), ("$id", deviceId));

    /// <summary>
    /// Saves the policy features of the last valid signed poll of the device (category-breaks, ADR 0017). An empty list
    /// stores NULL: the device has no feature.
    /// </summary>
    public static void SetPolicyFeatures(DbSession db, string deviceId, IReadOnlyList<string> features) => db.Execute(
        "UPDATE devices SET policy_features = $features WHERE device_id = $id",
        ("$features", features.Count == 0 ? null : string.Join(',', features)), ("$id", deviceId));

    /// <summary>The policy features that the device named in its last valid signed poll; empty if none.</summary>
    public static IReadOnlyList<string> PolicyFeaturesOf(DbSession db, string deviceId) =>
        PolicyFeatures.ParseReported(db.QuerySingle("SELECT policy_features FROM devices WHERE device_id = $id",
            r => r.IsDBNull(0) ? null : r.GetString(0), ("$id", deviceId)));

    /// <summary>True if the device named the policy feature in its last valid signed poll.</summary>
    public static bool HasPolicyFeature(DbSession db, string deviceId, string feature) =>
        PolicyFeaturesOf(db, deviceId).Contains(feature, StringComparer.Ordinal);

    /// <summary>Saves the Control Time Zone that the device sent (design D8). A null value keeps the stored one.</summary>
    public static void SetControlTimeZone(DbSession db, string deviceId, string? zone)
    {
        if (string.IsNullOrWhiteSpace(zone))
            return;
        db.Execute("UPDATE devices SET control_time_zone = $zone WHERE device_id = $id", ("$zone", zone.Trim()), ("$id", deviceId));
    }

    /// <summary>
    /// Marks the device as removed: it gets 410 for each signed request and no further revision. Its waiting Server
    /// Commands expire. Returns false if the device does not exist or is removed already.
    /// </summary>
    public static bool Remove(DbSession db, string deviceId, DateTimeOffset nowUtc)
    {
        var changed = db.Execute("UPDATE devices SET removed_at_utc = $now WHERE device_id = $id AND removed_at_utc IS NULL",
            ("$now", DbSession.Time(nowUtc)), ("$id", deviceId));
        if (changed == 0)
            return false;
        db.Execute("UPDATE commands SET state = 'expired' WHERE device_id = $id AND state = 'waiting'", ("$id", deviceId));
        return true;
    }

    /// <summary>The newest revision number of the device, or 0 if it has none.</summary>
    public static long NewestRevision(DbSession db, string deviceId) =>
        db.ScalarLong("SELECT MAX(revision) FROM revisions WHERE device_id = $id", ("$id", deviceId)) ?? 0;

    /// <summary>The time of the oldest stored revision above <paramref name="applied"/>, or null if the device has none.</summary>
    public static DateTimeOffset? FirstRevisionAfter(DbSession db, string deviceId, long applied) =>
        db.Scalar("SELECT MIN(created_at_utc) FROM revisions WHERE device_id = $id AND revision > $applied",
            ("$id", deviceId), ("$applied", applied)) is string text ? DbSession.ParseTime(text) : null;

    public static List<DeviceUserRow> Users(DbSession db, string deviceId) => db.Query(
        "SELECT device_id, sid, username, is_restricted FROM device_users WHERE device_id = $id ORDER BY username, sid",
        r => new DeviceUserRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3) != 0),
        ("$id", deviceId));

    public static void UpsertUser(DbSession db, string deviceId, DeviceUser user, DateTimeOffset nowUtc) => db.Execute(
        """
        INSERT INTO device_users (device_id, sid, username, is_restricted, reported_at_utc)
        VALUES ($id, $sid, $name, $restricted, $now)
        ON CONFLICT (device_id, sid) DO UPDATE SET username = excluded.username, is_restricted = excluded.is_restricted,
            reported_at_utc = excluded.reported_at_utc
        """,
        ("$id", deviceId), ("$sid", user.Sid), ("$name", user.DisplayName), ("$restricted", user.IsRestricted ? 1 : 0),
        ("$now", DbSession.Time(nowUtc)));

    private static DeviceRow Map(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetString(0),
        r.GetString(1),
        (byte[])r[2],
        r.IsDBNull(3) ? null : r.GetString(3),
        DbSession.ParseTime(r.GetString(4)),
        r.GetInt64(5) != 0,
        r.IsDBNull(6) ? null : DbSession.ParseTime(r.GetString(6)),
        r.IsDBNull(7) ? null : r.GetInt64(7),
        r.IsDBNull(8) ? null : DbSession.ParseTime(r.GetString(8)));
}
