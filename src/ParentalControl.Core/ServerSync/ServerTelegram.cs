using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.ServerSync;

/// <summary>
/// The last contact with the Policy Server in this process and the features that the server named (server-telegram,
/// design D7, D14). The time is monotonic (<see cref="Environment.TickCount64"/>), so a clock that the child changes does
/// not make an old contact look new. Each answer of the server below 500 gives its features; each answer 2xx is a contact.
/// </summary>
public static class ServerContact
{
    private static long _lastContactTicks = long.MinValue;
    private static volatile string[] _features = [];
    private static volatile bool _featuresKnown;

    /// <summary>The tests set their own monotonic clock.</summary>
    public static Func<long> Ticks { get; set; } = () => Environment.TickCount64;

    /// <summary>The time in which a request of the child needs a server contact (design D7).</summary>
    public static readonly TimeSpan RequestWindow = TimeSpan.FromMinutes(2);

    public static void RecordContact() => Interlocked.Exchange(ref _lastContactTicks, Ticks());

    /// <summary>Saves the features of an answer, also in <c>server_link.server_features</c> for the Admin app.</summary>
    public static void RecordFeatures(string? header)
    {
        var features = TelegramRoutes.ParseFeatures(header).ToArray();
        var old = _features;
        _features = features;
        _featuresKnown = true;
        try
        {
            // Also when the memory copy did not change: a new Pairing (in the Admin app) writes the row again without the
            // features, so the stored copy can be stale while the service still runs.
            if (!old.SequenceEqual(features) || !ServerLinkRepository.GetFeatures().SequenceEqual(features))
                ServerLinkRepository.SetFeatures(string.Join(",", features));
        }
        catch (Exception) { /* the memory copy is enough for the service */ }
    }

    /// <summary>True if the server named the feature in its last answer.</summary>
    public static bool HasFeature(string feature) => _features.Contains(feature, StringComparer.Ordinal);

    /// <summary>
    /// True after the first server answer since the start of the connection. Before it, <see cref="HasFeature"/> gives false for
    /// each feature, also for a server that has it. The usage upload waits for this flag (category-allow-deny, design D14).
    /// </summary>
    public static bool FeaturesKnown => _featuresKnown;

    /// <summary>
    /// A new connection starts, maybe to another server after a new Pairing: <see cref="FeaturesKnown"/> is false until its
    /// first answer.
    /// </summary>
    public static void WaitForFeatures() => _featuresKnown = false;

    /// <summary>True if the server named the feature <c>telegram</c> in its last answer.</summary>
    public static bool HasTelegram => _features.Contains(TelegramRoutes.FeatureTelegram, StringComparer.Ordinal);

    /// <summary>True if the last contact is within <paramref name="window"/>.</summary>
    public static bool Within(TimeSpan window)
    {
        var last = Interlocked.Read(ref _lastContactTicks);
        return last != long.MinValue && Ticks() - last <= (long)window.TotalMilliseconds;
    }

    /// <summary>True if the PC can take a Grace Request in Server Mode: a contact in the last 2 minutes with a server that has the bot.</summary>
    public static bool CanSendRequests => Within(RequestWindow) && HasTelegram;

    /// <summary>For the tests: no contact and no features.</summary>
    public static void Reset()
    {
        Interlocked.Exchange(ref _lastContactTicks, long.MinValue);
        _features = [];
        _featuresKnown = false;
    }
}

/// <summary>
/// The last guard of server-telegram design D1: each request of the bot of the PC goes through this handler, and in
/// Server Mode it sends nothing to Telegram. The callers check the mode first; this handler also stops a path that a
/// caller missed.
/// </summary>
public sealed class TelegramServerModeGate(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    /// <summary>The tests set their own mode check.</summary>
    public static Func<bool> IsServerMode { get; set; } = ServerMode.IsServerModeNow;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (IsServerMode())
            throw new HttpRequestException("Server Mode: the PC sends nothing to Telegram (server-telegram, design D1).");
        return base.SendAsync(request, cancellationToken);
    }
}

/// <summary>
/// The Parent Alerts of Server Mode (server-telegram, design D6). A typed alert waits in <c>pending_telegram_queue</c>
/// with an alert id; a text alert of the service waits only in memory, because some of them (the Storage Lockdown) must
/// not need a database write. The sync worker sends both to the server until the server confirms them.
/// </summary>
public static class ServerAlertQueue
{
    /// <summary>The prefix of the type of a queue row of Server Mode, for example <c>server:user_sign_in</c>.</summary>
    public const string TypePrefix = "server:";

    private static readonly ConcurrentQueue<ParentAlert> Texts = new();

    /// <summary>The text alerts that wait in memory.</summary>
    public static int TextCount => Texts.Count;

    /// <summary>Writes a typed alert into the database queue. The event time is the local time of the PC.</summary>
    public static void Enqueue(string kind, ParentAlertPayload payload, DateTime eventTimeLocal)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO pending_telegram_queue (notification_type, payload_json, event_time, retry_count, created_at, alert_id)
            VALUES (@type, @payload, @eventTime, 0, @createdAt, @alertId)
            """;
        cmd.Parameters.AddWithValue("@type", TypePrefix + kind);
        cmd.Parameters.AddWithValue("@payload", System.Text.Encoding.UTF8.GetString(PolicyJson.Serialize(payload)));
        cmd.Parameters.AddWithValue("@eventTime", new DateTimeOffset(eventTimeLocal).ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@createdAt", DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@alertId", ParentAlertCheck.NewAlertId());
        cmd.ExecuteNonQuery();
    }

    /// <summary>The memory queue keeps at most this many alerts; a longer queue drops the oldest.</summary>
    public const int MaxTextsInMemory = 200;

    /// <summary>Adds a text alert in memory. No database write.</summary>
    public static void PostText(string text)
    {
        var clean = text.Length > ParentAlertCheck.MaxTextLength ? text[..ParentAlertCheck.MaxTextLength] : text;
        PostAlert(new ParentAlert(ParentAlertCheck.NewAlertId(), ParentAlertKinds.Text, DateTimeOffset.Now, new ParentAlertPayload(Text: clean)));
    }

    /// <summary>Adds an alert of any kind in memory, for a path that cannot write the database.</summary>
    public static void PostAlert(ParentAlert alert)
    {
        Texts.Enqueue(alert);
        while (Texts.Count > MaxTextsInMemory && Texts.TryDequeue(out _)) { }
    }

    /// <summary>
    /// Writes a typed alert into the database queue; if the write fails (for example a full disk), the alert waits in
    /// memory instead, so it is not lost while the service runs.
    /// </summary>
    public static void EnqueueOrHold(string kind, ParentAlertPayload payload, DateTime eventTimeLocal)
    {
        try
        {
            Enqueue(kind, payload, eventTimeLocal);
        }
        catch (Exception)
        {
            PostAlert(new ParentAlert(ParentAlertCheck.NewAlertId(), kind, new DateTimeOffset(eventTimeLocal), payload));
        }
    }

    /// <summary>The text alerts that wait, the oldest first (at most <paramref name="limit"/>).</summary>
    public static List<ParentAlert> PeekTexts(int limit) => Texts.Take(limit).ToList();

    /// <summary>Removes the text alerts with these ids from the head of the memory queue.</summary>
    public static void RemoveTexts(IReadOnlySet<string> ids)
    {
        while (Texts.TryPeek(out var head) && ids.Contains(head.AlertId))
            Texts.TryDequeue(out _);
    }

    /// <summary>A row of the database queue as an alert, or null for a row that is no alert (it is deleted).</summary>
    public sealed record QueuedAlert(int RowId, ParentAlert? Alert, DateTimeOffset CreatedAt);

    /// <summary>
    /// The rows of the database queue as alerts, the oldest first. A row without an alert id gets one now (design "New
    /// tables and columns"), so a second send has the same id. A row of Local Mode (an older type) maps to its kind.
    /// </summary>
    public static List<QueuedAlert> ReadQueue(int limit)
    {
        var rows = new List<(int Id, string Type, string Payload, string EventTime, string CreatedAt, string? AlertId)>();
        using (var connection = DatabaseManager.CreateConnection())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id, notification_type, payload_json, event_time, created_at, alert_id FROM pending_telegram_queue ORDER BY id LIMIT @limit";
            cmd.Parameters.AddWithValue("@limit", limit);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                rows.Add((reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        var list = new List<QueuedAlert>();
        foreach (var row in rows)
        {
            var alertId = row.AlertId;
            if (!ParentAlertCheck.IsAlertId(alertId))
            {
                alertId = ParentAlertCheck.NewAlertId();
                SetAlertId(row.Id, alertId);
            }
            var eventTime = ParseTime(row.EventTime);
            var created = ParseTime(row.CreatedAt);
            list.Add(new QueuedAlert(row.Id, ToAlert(row.Type, row.Payload, eventTime, alertId!), created));
        }
        return list;
    }

    /// <summary>The alert of a queue row; null if the type is not known or the payload is not valid.</summary>
    public static ParentAlert? ToAlert(string type, string payloadJson, DateTimeOffset eventTime, string alertId)
    {
        try
        {
            if (type.StartsWith(TypePrefix, StringComparison.Ordinal))
            {
                var payload = PolicyJson.Deserialize<ParentAlertPayload>(System.Text.Encoding.UTF8.GetBytes(payloadJson));
                return new ParentAlert(alertId, type[TypePrefix.Length..], eventTime, payload);
            }
            // A row of Local Mode from before the Pairing.
            var p = type switch
            {
                "USER_SIGN_IN" => JsonSerializer.Deserialize<SignInNotificationPayload>(payloadJson) is { } s
                    ? (ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: s.Username, RemainingMinutes: s.RemainingMinutes,
                        ScheduleStart: s.Start?.ToString("HH:mm", CultureInfo.InvariantCulture), ScheduleEnd: s.End?.ToString("HH:mm", CultureInfo.InvariantCulture)))
                    : default,
                "USER_SIGN_OUT" => JsonSerializer.Deserialize<SignOutNotificationPayload>(payloadJson) is { } o
                    ? (ParentAlertKinds.UserSignOut, new ParentAlertPayload(Username: o.Username, MinutesUsedToday: o.MinutesUsedToday))
                    : default,
                "ADMIN_LOGIN_BLOCKED" => JsonSerializer.Deserialize<AdminLoginBlockedPayload>(payloadJson) is { } b
                    ? (ParentAlertKinds.AdminLoginBlocked, new ParentAlertPayload(Source: b.Source, AllSources: b.AllSources,
                        Until: new DateTimeOffset(b.BlockedUntilLocal)))
                    : default,
                "ADMIN_SETUP_NEEDED" => (ParentAlertKinds.AdminSetupNeeded, new ParentAlertPayload()),
                "DATA_FOLDER_QUARANTINED" => JsonSerializer.Deserialize<DataFolderQuarantinedPayload>(payloadJson) is { } q
                    ? (ParentAlertKinds.DataFolderQuarantined, new ParentAlertPayload(To: q.MovedTo))
                    : default,
                "DATA_FOLDER_RELOCATED" => JsonSerializer.Deserialize<DataFolderRelocatedPayload>(payloadJson) is { } r
                    ? (ParentAlertKinds.DataFolderRelocated, new ParentAlertPayload(From: r.From, To: r.To))
                    : default,
                "WEB_PORT_BLOCKED" => JsonSerializer.Deserialize<WebPortBlockedPayload>(payloadJson) is { } w
                    ? (ParentAlertKinds.WebPortBlocked, new ParentAlertPayload(Owner: w.Owner))
                    : default,
                // ADMIN_SIGN_IN of Local Mode has no SID; the lock button of an old alert is of no use later.
                _ => default((string, ParentAlertPayload)?),
            };
            return p is { } value ? new ParentAlert(alertId, value.Item1, eventTime, value.Item2) : null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException)
        {
            return null;
        }
    }

    public static void Delete(int rowId) => PendingNotificationRepository.Delete(rowId);

    private static void SetAlertId(int rowId, string alertId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE pending_telegram_queue SET alert_id = @alertId WHERE id = @id";
        cmd.Parameters.AddWithValue("@alertId", alertId);
        cmd.Parameters.AddWithValue("@id", rowId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>A time of the queue: ISO 8601 with an offset, or a local time of Local Mode without an offset.</summary>
    private static DateTimeOffset ParseTime(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value) ? value : DateTimeOffset.Now;
}

/// <summary>The log of the Request Decisions on the PC (table <c>server_decisions</c>, design D8).</summary>
public static class ServerDecisionRepository
{
    public static bool Exists(string decisionId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM server_decisions WHERE decision_id = @id";
        cmd.Parameters.AddWithValue("@id", decisionId);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>
    /// Records the decision and, if <paramref name="resolveStatus"/> is set, resolves the local request in the same
    /// transaction, only while it is pending. Returns false if the id was in the log already or the request was not
    /// pending (then nothing is resolved).
    /// </summary>
    public static bool RecordAndResolve(string decisionId, int graceRequestId, string kind, DateTimeOffset receivedUtc, string? resolveStatus,
        string? declineReason)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var transaction = connection.BeginTransaction();
        using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO server_decisions (decision_id, grace_request_id, kind, received_at_utc, applied, ack_sent)
                VALUES (@id, @request, @kind, @received, 0, 0)
                """;
            insert.Parameters.AddWithValue("@id", decisionId);
            insert.Parameters.AddWithValue("@request", graceRequestId);
            insert.Parameters.AddWithValue("@kind", kind);
            insert.Parameters.AddWithValue("@received", receivedUtc.UtcDateTime.ToString("o", CultureInfo.InvariantCulture));
            if (insert.ExecuteNonQuery() == 0)
                return false;
        }
        var resolved = false;
        if (resolveStatus is not null)
        {
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE grace_requests SET status = @status, decline_reason = COALESCE(@reason, decline_reason), resolved_at = @at
                WHERE id = @id AND status = 'PENDING'
                """;
            update.Parameters.AddWithValue("@status", resolveStatus);
            update.Parameters.AddWithValue("@reason", (object?)declineReason ?? DBNull.Value);
            update.Parameters.AddWithValue("@at", DateTime.Now.ToString("o", CultureInfo.InvariantCulture));
            update.Parameters.AddWithValue("@id", graceRequestId);
            resolved = update.ExecuteNonQuery() > 0;
            using var mark = connection.CreateCommand();
            mark.Transaction = transaction;
            mark.CommandText = "UPDATE server_decisions SET applied = @applied WHERE decision_id = @id";
            mark.Parameters.AddWithValue("@applied", resolved ? 1 : 0);
            mark.Parameters.AddWithValue("@id", decisionId);
            mark.ExecuteNonQuery();
        }
        transaction.Commit();
        return resolveStatus is null || resolved;
    }

    public static void MarkAckSent(string decisionId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE server_decisions SET ack_sent = 1 WHERE decision_id = @id";
        cmd.Parameters.AddWithValue("@id", decisionId);
        cmd.ExecuteNonQuery();
    }

    public static List<string> UnackedIds()
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT decision_id FROM server_decisions WHERE ack_sent = 0 ORDER BY received_at_utc LIMIT 50";
        var list = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            list.Add(reader.GetString(0));
        return list;
    }

    /// <summary>Deletes the rows older than 30 days after their receipt, in server time (design "New tables and columns").</summary>
    public static void DeleteOlderThan(DateTimeOffset serverNow)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM server_decisions WHERE received_at_utc < @before";
        cmd.Parameters.AddWithValue("@before", (serverNow - TimeSpan.FromDays(30)).UtcDateTime.ToString("o", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
