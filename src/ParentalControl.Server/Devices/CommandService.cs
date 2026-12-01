using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Security;

namespace ParentalControl.Server.Devices;

/// <summary>One row of <c>commands</c>.</summary>
/// <param name="State">waiting, delivered, done, failed or expired.</param>
/// <param name="Result">The result of the PC (done, not_signed_in, no_break, failed), or null.</param>
public sealed record CommandRow(string CommandId, string DeviceId, string Kind, string Sid, string Parameters,
    DateTimeOffset CreatedUtc, DateTimeOffset NotAfterUtc, string State, DateTimeOffset? DeliveredUtc, string? Result,
    string? ResultDetail, DateTimeOffset? ResultUtc);

public enum CommandResultOutcome
{
    Stored,

    /// <summary>The command has a result already. The first result stays; the answer is 200 (the PC sends it again after an error).</summary>
    AlreadyStored,

    /// <summary>The command does not exist, or it belongs to another device.</summary>
    NotFound,
}

/// <summary>
/// The Server Commands (design D18; spec "Server Commands from the web admin"). A command is signed with the Server
/// Signing Key, has an expiry of <see cref="ServerCommandCheck.Lifetime"/> after the send, and waits in
/// <c>commands</c>. The next poll of the device takes it (state delivered); an open poll wakes up at once. The server
/// never delivers a command after its expiry: it shows it as expired. The result of the PC sets the state done (for
/// <c>done</c>) or failed (for each other result), and keeps the result and its detail.
/// </summary>
/// <summary>The device did not name the policy feature that a command needs (category-breaks, ADR 0017).</summary>
public sealed class FeatureMissingException(string feature) : InvalidOperationException($"The device does not know the policy feature {feature}.");

public sealed class CommandService(ServerDatabase database, ServerSigningKey key, DeviceSignals signals, TimeProvider time)
{
    public const int MaxMessageLength = 500;
    public const int MaxDetailLength = 500;

    public const string StateWaiting = "waiting";
    public const string StateDelivered = "delivered";
    public const string StateDone = "done";
    public const string StateFailed = "failed";
    public const string StateExpired = "expired";

    /// <summary>
    /// Signs and stores a command for a user of a device and wakes the open poll. The caller checked the kind, the user
    /// and the parameters (a lock countdown of 5 to 60 seconds).
    /// </summary>
    public CommandRow Send(string deviceId, ServerCommandKind kind, string sid, ServerCommandParameters? parameters, string actor)
    {
        var now = time.GetUtcNow();
        var row = database.Write(db => Insert(db, key, now, deviceId, kind, sid, parameters, actor));
        signals.Wake(deviceId);
        return row;
    }

    /// <summary>
    /// Signs and stores a command in the transaction of the caller (the bot of the server, which saves the Telegram
    /// offset in the same transaction). The caller wakes the poll of the device after the commit. Each kind keeps only
    /// its own parameters: <c>lock</c> the countdown and the message, <c>end_break</c> the Break start,
    /// <c>security_lock</c> the session, <c>end_category_break</c> the category and the Break start.
    /// </summary>
    public static CommandRow Insert(DbSession db, ServerSigningKey key, DateTimeOffset now, string deviceId, ServerCommandKind kind, string sid,
        ServerCommandParameters? parameters, string actor)
    {
        var wire = ServerCommandCheck.WireName(kind);
        ServerCommandParameters? effective;
        switch (kind)
        {
            case ServerCommandKind.Lock:
                if (parameters?.LockSeconds is not (>= ServerCommandCheck.MinLockSeconds and <= ServerCommandCheck.MaxLockSeconds))
                    throw new ArgumentException("A lock needs a countdown of 5 to 60 seconds.", nameof(parameters));
                effective = new ServerCommandParameters(parameters.LockSeconds, parameters.Message);
                break;
            case ServerCommandKind.EndBreak:
                effective = parameters?.BreakStartedUtc is { } start ? new ServerCommandParameters(BreakStartedUtc: start) : null;
                break;
            case ServerCommandKind.EndCategoryBreak:
                // category-breaks (design D8, spec "The server sends end_category_break"): only to a device that named the
                // feature in its last valid poll. The check runs in the transaction of the insert, so a poll that clears the
                // features cannot slip between the check and the insert.
                if (!DeviceRepository.HasPolicyFeature(db, deviceId, PolicyFeatures.CategoryBreaks))
                    throw new FeatureMissingException(PolicyFeatures.CategoryBreaks);
                // The category, and the start only from a Telegram button.
                if (!Domain.Categories.AppCategories.TryParse(parameters?.Category, out var category)
                    || !Domain.Breaks.CategoryBreakRule.IsAllowedCategory(category))
                    throw new ArgumentException("An end of a Category Break needs an App Category other than System.", nameof(parameters));
                effective = new ServerCommandParameters(BreakStartedUtc: parameters!.BreakStartedUtc, Category: category.ToString());
                break;
            case ServerCommandKind.SecurityLock:
                if (parameters?.SessionId is not (>= 1))
                    throw new ArgumentException("A security lock needs a session id.", nameof(parameters));
                effective = new ServerCommandParameters(SessionId: parameters.SessionId);
                break;
            default:
                effective = null;
                break;
        }

        var document = new ServerCommandDocument(ServerCommandCheck.NewCommandId(), deviceId, wire, sid, effective,
            now + ServerCommandCheck.Lifetime);
        var bytes = PolicyJson.Serialize(document);
        var signature = key.Sign(bytes);
        var parametersJson = effective is null ? "{}" : System.Text.Encoding.UTF8.GetString(PolicyJson.Serialize(effective));

        db.Execute(
            """
            INSERT INTO commands (command_id, device_id, kind, sid, parameters, document, signature, created_at_utc, not_after_utc, state)
            VALUES ($id, $device, $kind, $sid, $parameters, $document, $signature, $now, $notAfter, 'waiting')
            """,
            ("$id", document.CommandId), ("$device", deviceId), ("$kind", wire), ("$sid", sid), ("$parameters", parametersJson),
            ("$document", bytes), ("$signature", signature), ("$now", DbSession.Time(now)), ("$notAfter", DbSession.Time(document.NotAfter)));
        AuditLog.Write(db, now, actor, "command." + wire, deviceId, $"{document.CommandId} {sid}");
        return Get(db, document.CommandId)!;
    }

    /// <summary>
    /// Sets each command whose expiry is past to expired: a waiting command, and a delivered command without a result
    /// (the PC is offline, or its result did not arrive). The PC never runs a command after its expiry. A result that
    /// arrives later is still stored (<see cref="StoreResult"/>), because the PC ran the command before the expiry.
    /// </summary>
    public static void ExpireDue(DbSession db, DateTimeOffset nowUtc) => db.Execute(
        """
        UPDATE commands SET state = 'expired'
        WHERE (state = 'waiting' OR (state = 'delivered' AND result IS NULL)) AND not_after_utc < $now
        """, ("$now", DbSession.Time(nowUtc)));

    /// <summary>True if the device has a waiting command that is not expired.</summary>
    public static bool HasWaiting(DbSession db, string deviceId, DateTimeOffset nowUtc) => (db.ScalarLong(
        "SELECT COUNT(*) FROM commands WHERE device_id = $device AND state = 'waiting' AND not_after_utc >= $now",
        ("$device", deviceId), ("$now", DbSession.Time(nowUtc))) ?? 0) > 0;

    /// <summary>
    /// Takes the waiting commands of the device that are not expired, in the order of their send, and marks them as
    /// delivered. Only these make a held poll answer at once; see <see cref="Redeliverable"/> for the commands that a
    /// poll answer carries again.
    /// </summary>
    public static List<SignedDocument> TakeWaiting(DbSession db, string deviceId, DateTimeOffset nowUtc)
    {
        ExpireDue(db, nowUtc);
        var rows = db.Query(
            """
            SELECT command_id, document, signature FROM commands
            WHERE device_id = $device AND state = 'waiting' AND not_after_utc >= $now ORDER BY created_at_utc, command_id
            """,
            r => (Id: r.GetString(0), Doc: new SignedDocument((byte[])r[1], (byte[])r[2])),
            ("$device", deviceId), ("$now", DbSession.Time(nowUtc)));
        foreach (var row in rows)
        {
            db.Execute("UPDATE commands SET state = 'delivered', delivered_at_utc = $now WHERE command_id = $id",
                ("$now", DbSession.Time(nowUtc)), ("$id", row.Id));
        }
        return rows.Select(r => r.Doc).ToList();
    }

    /// <summary>
    /// The commands of the device that a poll answer carried, that have no result yet and are not expired. A poll answer
    /// carries them again, because the answer that carried them can be lost (a network error, a poll that the PC gave
    /// up). This is safe: the PC records each id before it runs the command and refuses a second delivery. Such
    /// commands alone never make a held poll answer at once; they go with a revision, a new command, or the end of
    /// the hold.
    /// </summary>
    public static List<SignedDocument> Redeliverable(DbSession db, string deviceId, DateTimeOffset nowUtc) => db.Query(
        """
        SELECT document, signature FROM commands
        WHERE device_id = $device AND state = 'delivered' AND result IS NULL AND not_after_utc >= $now
        ORDER BY created_at_utc, command_id
        """,
        r => new SignedDocument((byte[])r[0], (byte[])r[1]),
        ("$device", deviceId), ("$now", DbSession.Time(nowUtc)));

    /// <summary>Stores the result of the PC for its own command.</summary>
    public CommandResultOutcome StoreResult(string deviceId, string commandId, ServerCommandResult result)
    {
        var now = time.GetUtcNow();
        return database.Write(db =>
        {
            var row = Get(db, commandId);
            if (row is null || row.DeviceId != deviceId)
                return CommandResultOutcome.NotFound;
            if (row.Result is not null)
                return CommandResultOutcome.AlreadyStored;
            var detail = result.Detail is { Length: > MaxDetailLength } text ? text[..MaxDetailLength] : result.Detail;
            db.Execute(
                """
                UPDATE commands SET state = $state, result = $result, result_detail = $detail, result_at_utc = $now,
                    delivered_at_utc = IFNULL(delivered_at_utc, $now)
                WHERE command_id = $id
                """,
                ("$state", result.Result == ServerCommandResult.Done ? StateDone : StateFailed), ("$result", result.Result),
                ("$detail", detail), ("$now", DbSession.Time(now)), ("$id", commandId));
            AuditLog.Write(db, now, "device:" + deviceId, "command.result", deviceId, $"{commandId} {result.Result}");
            return CommandResultOutcome.Stored;
        });
    }

    public static CommandRow? Get(DbSession db, string commandId) =>
        db.QuerySingle($"SELECT {Columns} FROM commands WHERE command_id = $id", Map, ("$id", commandId));

    /// <summary>The newest commands of the device, the newest first. Expired waiting commands show as expired.</summary>
    public static List<CommandRow> List(DbSession db, string deviceId, int limit) => db.Query(
        $"SELECT {Columns} FROM commands WHERE device_id = $device ORDER BY created_at_utc DESC, command_id LIMIT $limit",
        Map, ("$device", deviceId), ("$limit", limit));

    private const string Columns =
        "command_id, device_id, kind, sid, parameters, created_at_utc, not_after_utc, state, delivered_at_utc, result, result_detail, result_at_utc";

    private static CommandRow Map(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
        DbSession.ParseTime(r.GetString(5)), DbSession.ParseTime(r.GetString(6)), r.GetString(7),
        r.IsDBNull(8) ? null : DbSession.ParseTime(r.GetString(8)),
        r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
        r.IsDBNull(11) ? null : DbSession.ParseTime(r.GetString(11)));
}
