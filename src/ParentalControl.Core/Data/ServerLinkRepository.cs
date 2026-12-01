using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ParentalControl.Core.Data;

/// <summary>
/// The one row of <c>server_link</c> (central-policy-server, design D1, "New tables and columns"). The row exists only in
/// Server Mode. Local Mode is a database without the row.
/// </summary>
/// <param name="ServerUrl">The base address of the Policy Server, for example <c>https://pcs.example.ts.net</c>.</param>
/// <param name="ServerKey">The DER SubjectPublicKeyInfo of the Server Signing Key that the Pairing saved.</param>
/// <param name="TlsPin">The SHA-256 of the SubjectPublicKeyInfo of the server certificate, or null if the OS trusts it.</param>
/// <param name="AppliedRevision">The number of the applied Policy Revision, 0 before the first apply.</param>
/// <param name="UsageConfirmedThrough">The last day of the usage upload that the server confirmed.</param>
/// <param name="RemovedByServer">True after the server answered 410 (the parent removed the Device).</param>
public sealed record ServerLink(
    string ServerUrl,
    string DeviceId,
    byte[] ServerKey,
    byte[]? TlsPin,
    long AppliedRevision = 0,
    DateTime? AppliedAtUtc = null,
    DateTime? LastContactUtc = null,
    string? LastError = null,
    DateOnly? UsageConfirmedThrough = null,
    bool RemovedByServer = false,
    DateTime? PairedAtUtc = null)
{
    /// <summary>True if the server address, the Device ID or a key of the two rows differ (the sync must start again).</summary>
    public bool HasOtherConnection(ServerLink other) =>
        !string.Equals(ServerUrl, other.ServerUrl, StringComparison.Ordinal)
        || !string.Equals(DeviceId, other.DeviceId, StringComparison.Ordinal)
        || !ServerKey.AsSpan().SequenceEqual(other.ServerKey)
        || !(TlsPin ?? []).AsSpan().SequenceEqual(other.TlsPin ?? []);
}

/// <summary>
/// Reads and writes the row of <c>server_link</c>. The Admin app writes the row at the Pairing (<see cref="Save"/>) and
/// deletes it at the unpair (<see cref="Delete"/>); the sync worker of the service writes the status columns. Each write
/// of this process refreshes <see cref="ServerMode"/>; the service reads the row again every 30 seconds for the writes
/// of the Admin app (design D1).
/// </summary>
public static class ServerLinkRepository
{
    private const string Columns = """
        server_url, device_id, server_key, tls_pin, applied_revision, applied_at_utc, last_contact_utc, last_error,
        usage_confirmed_through, removed_by_server, paired_at_utc
        """;

    /// <summary>The row, or null in Local Mode.</summary>
    public static ServerLink? Get()
    {
        using var connection = DatabaseManager.CreateConnection();
        return Get(connection, null);
    }

    internal static ServerLink? Get(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = $"SELECT {Columns} FROM server_link WHERE id = 1";
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;
        return new ServerLink(
            reader.GetString(0),
            reader.GetString(1),
            (byte[])reader.GetValue(2),
            reader.IsDBNull(3) ? null : (byte[])reader.GetValue(3),
            reader.GetInt64(4),
            ReadTime(reader, 5),
            ReadTime(reader, 6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : DateOnly.ParseExact(reader.GetString(8), "yyyy-MM-dd", CultureInfo.InvariantCulture),
            reader.GetInt32(9) != 0,
            ReadTime(reader, 10));
    }

    /// <summary>
    /// Writes the whole row (the Pairing of the Admin app, design D7 step 4). It replaces an existing row. The first
    /// revision then applies through <see cref="PolicyRevisionStore.Apply"/>, which needs this row.
    /// </summary>
    public static void Save(ServerLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        using (var connection = DatabaseManager.CreateConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = $"""
                INSERT OR REPLACE INTO server_link (id, {Columns})
                VALUES (1, @url, @device, @key, @pin, @applied, @appliedAt, @contact, @error, @usage, @removed, @paired)
                """;
            cmd.Parameters.AddWithValue("@url", link.ServerUrl);
            cmd.Parameters.AddWithValue("@device", link.DeviceId);
            cmd.Parameters.AddWithValue("@key", link.ServerKey);
            cmd.Parameters.AddWithValue("@pin", (object?)link.TlsPin ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@applied", link.AppliedRevision);
            cmd.Parameters.AddWithValue("@appliedAt", (object?)ToDb(link.AppliedAtUtc) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@contact", (object?)ToDb(link.LastContactUtc) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@error", (object?)link.LastError ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@usage", (object?)link.UsageConfirmedThrough?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@removed", link.RemovedByServer ? 1 : 0);
            cmd.Parameters.AddWithValue("@paired", (object?)ToDb(link.PairedAtUtc ?? DateTime.UtcNow) ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        ServerMode.Refresh();
    }

    /// <summary>
    /// Deletes the row: the PC is in Local Mode again (the unpair of the Admin app, design D12). The policy tables keep
    /// the last applied revision. The Bonus Grants and the ids of the Server Commands stay for their retention.
    /// </summary>
    public static void Delete()
    {
        using (var connection = DatabaseManager.CreateConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM server_link WHERE id = 1";
            cmd.ExecuteNonQuery();
        }
        ServerMode.Refresh();
    }

    /// <summary>A valid answer of the server: the time of the contact, and whether the server removed the Device (HTTP 410).</summary>
    public static void RecordContact(DateTime utc, bool removedByServer) =>
        Update("last_contact_utc = @a, removed_by_server = @b", ToDb(utc), removedByServer ? 1 : 0);

    /// <summary>The last error of the connection or of a revision (design D9), or null to clear it.</summary>
    public static void SetLastError(string? error) => Update("last_error = @a", error, null);

    /// <summary>The features of the server from its last answer, with commas (server-telegram, design D14).</summary>
    public static void SetFeatures(string features) => Update("server_features = @a", features, null);

    /// <summary>The features that the server named last, or an empty list (the Admin app shows a missing "telegram").</summary>
    public static IReadOnlyList<string> GetFeatures()
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT server_features FROM server_link WHERE id = 1";
        return Domain.PolicySync.TelegramRoutes.ParseFeatures(cmd.ExecuteScalar() as string);
    }

    /// <summary>The last day of the usage upload that the server confirmed (design D14).</summary>
    public static void SetUsageConfirmedThrough(DateOnly date) =>
        Update("usage_confirmed_through = @a", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null);

    private static void Update(string set, object? a, object? b)
    {
        using (var connection = DatabaseManager.CreateConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = $"UPDATE server_link SET {set} WHERE id = 1";
            cmd.Parameters.AddWithValue("@a", a ?? DBNull.Value);
            if (set.Contains("@b", StringComparison.Ordinal))
                cmd.Parameters.AddWithValue("@b", b ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        ServerMode.Refresh();
    }

    internal static string? ToDb(DateTime? utc) =>
        utc is { } value ? DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture) : null;

    private static DateTime? ReadTime(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal)
            ? null
            : DateTime.Parse(reader.GetString(ordinal), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
}

/// <summary>
/// The mode of the PC (design D1, D12): Server Mode while the row of <c>server_link</c> exists, else Local Mode. A copy in
/// memory, so the admin gate of the web server can read the mode at each request without a database read. The sync
/// worker refreshes it every 30 seconds, and each write of <see cref="ServerLinkRepository"/> in this process refreshes it.
/// </summary>
public static class ServerMode
{
    private static readonly object Gate = new();
    private static ServerLink? _link;
    private static bool _known;

    /// <summary>The row of the last read. The first use reads the database.</summary>
    public static ServerLink? Link
    {
        get
        {
            lock (Gate)
            {
                if (_known)
                    return _link;
            }
            return Refresh();
        }
    }

    public static bool IsServerMode => Link is not null;

    /// <summary>
    /// The mode from a fresh read of the row, for a rare call that must not use a copy of up to 30 seconds ago (the
    /// Admin app writes the row in its own process). A failed read gives the last known mode.
    /// </summary>
    public static bool IsServerModeNow()
    {
        try { return Refresh() is not null; }
        catch (Exception) { return IsServerMode; }
    }

    /// <summary>Reads the row again. A failed read keeps the last value and throws.</summary>
    public static ServerLink? Refresh()
    {
        var link = ServerLinkRepository.Get();
        lock (Gate)
        {
            _link = link;
            _known = true;
        }
        return link;
    }
}
