using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// A Server Command as the server signs it (design D18). <see cref="Kind"/> stays a string in the document, so an
/// unknown kind in a signed document gives the refusal <see cref="ServerCommandRefusal.UnknownKind"/>.
/// <see cref="NotAfter"/> is in server time.
/// </summary>
public sealed record ServerCommandDocument(
    [property: JsonPropertyName("commandId")] string CommandId,
    [property: JsonPropertyName("deviceId")] string DeviceId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("sid")] string Sid,
    [property: JsonPropertyName("parameters")] ServerCommandParameters? Parameters,
    [property: JsonPropertyName("notAfter")] DateTimeOffset NotAfter);

/// <summary>The parameters of a Server Command.</summary>
/// <param name="LockSeconds">The countdown of a <c>lock</c>, 5 to 60 seconds.</param>
/// <param name="Message">The optional message of a <c>lock</c>. Null or empty gives the default text on the PC.</param>
/// <param name="SessionId">The Windows session of a <c>security_lock</c> (server-telegram, design D9). Required for it.</param>
/// <param name="BreakStartedUtc">
/// The start of the Break that an <c>end_break</c> or an <c>end_category_break</c> ends (server-telegram, design D9;
/// category-breaks, design D8). Optional: without it the PC ends the running Break, as for the web admin; with it the PC
/// ends only a Break with this start (to the second).
/// </param>
/// <param name="Category">The App Category of an <c>end_category_break</c> (category-breaks, design D8). Required for it.</param>
public sealed record ServerCommandParameters(
    [property: JsonPropertyName("lockSeconds")] int? LockSeconds = null,
    [property: JsonPropertyName("message")] string? Message = null,
    [property: JsonPropertyName("sessionId")] int? SessionId = null,
    [property: JsonPropertyName("breakStartedUtc")] DateTimeOffset? BreakStartedUtc = null,
    [property: JsonPropertyName("category"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null);

public enum ServerCommandKind
{
    /// <summary>Lock the sessions of the user, as the lock of the parent in the local web admin.</summary>
    Lock,

    /// <summary>Sign out the user, as the local Forced Logoff (it resumes the Suspended Apps first).</summary>
    SignOut,

    /// <summary>End the running Break of the user, as the local end of a Break.</summary>
    EndBreak,

    /// <summary>
    /// Lock one session and the console session at once, with no countdown, as the lock button of the administrator
    /// sign-in alert (server-telegram, design D9). The target is the session id, not a user of the policy.
    /// </summary>
    SecurityLock,

    /// <summary>
    /// End the running Category Break of one App Category of the user (category-breaks, design D8). A new kind, not a field
    /// of <c>end_break</c>: a PC before this change refuses it (<see cref="ServerCommandRefusal.UnknownKind"/>) instead of
    /// a wrong end of the session Break (ADR 0017, decision 4).
    /// </summary>
    EndCategoryBreak,
}

/// <summary>A Server Command that passed <see cref="ServerCommandCheck.Check"/>.</summary>
/// <param name="LockSeconds">The countdown for <see cref="ServerCommandKind.Lock"/>; null for the other kinds.</param>
/// <param name="Message">The message for <see cref="ServerCommandKind.Lock"/>; null for the other kinds.</param>
/// <param name="SessionId">The session for <see cref="ServerCommandKind.SecurityLock"/>; null for the other kinds.</param>
/// <param name="BreakStartedUtc">The start of the Break for <see cref="ServerCommandKind.EndBreak"/> and
/// <see cref="ServerCommandKind.EndCategoryBreak"/>, or null for any Break.</param>
/// <param name="Category">The App Category for <see cref="ServerCommandKind.EndCategoryBreak"/>; null for the other kinds.</param>
public sealed record ServerCommand(string CommandId, ServerCommandKind Kind, string Sid, int? LockSeconds, string? Message,
    DateTimeOffset NotAfter, int? SessionId = null, DateTimeOffset? BreakStartedUtc = null, Categories.AppCategory? Category = null);

/// <summary>The reason why the PC refuses a Server Command.</summary>
public enum ServerCommandRefusal
{
    None,

    /// <summary>The signature is not valid for the saved Server Signing Key.</summary>
    BadSignature,

    /// <summary>The signature is valid, but the bytes are not a valid command document.</summary>
    Malformed,

    /// <summary>The command names the Device ID of another PC.</summary>
    OtherDevice,

    /// <summary>The kind is not <c>lock</c>, <c>sign_out</c>, <c>end_break</c>, <c>security_lock</c> or <c>end_category_break</c>.</summary>
    UnknownKind,

    /// <summary>
    /// A <c>lock</c> has no countdown or a countdown outside 5 to 60 seconds, a <c>security_lock</c> has no session, or an
    /// <c>end_category_break</c> has no App Category, System, or an unknown category.
    /// </summary>
    BadParameters,

    /// <summary>The PC has no server time yet (no valid server answer since the start).</summary>
    NoServerTime,

    /// <summary><c>notAfter</c> is past in server time.</summary>
    Expired,

    /// <summary><c>notAfter</c> is more than <see cref="ServerCommandCheck.MaxLifetime"/> after the server time.</summary>
    ExpiryTooFar,

    /// <summary>The PC got a command with the same id before.</summary>
    AlreadySeen,
}

/// <summary>The result of <see cref="ServerCommandCheck.Check"/>. <see cref="Command"/> is set only if valid.</summary>
/// <param name="Detail">A short English text for the event, or null if valid.</param>
public sealed record ServerCommandCheckResult(ServerCommandRefusal Refusal, ServerCommand? Command, string? Detail)
{
    public bool IsValid => Refusal == ServerCommandRefusal.None && Command != null;

    internal static ServerCommandCheckResult Valid(ServerCommand command) => new(ServerCommandRefusal.None, command, null);

    internal static ServerCommandCheckResult Refused(ServerCommandRefusal refusal, string detail) => new(refusal, null, detail);
}

/// <summary>The ids of the Server Commands that the PC got (table <c>server_commands</c>).</summary>
public interface IServerCommandLog
{
    /// <summary>
    /// Writes the id of the command in one atomic step, before the PC runs it. Returns false if the id is already in
    /// the log. The PC keeps the ids for 7 days (design D18).
    /// </summary>
    bool TryRecord(ServerCommand command);
}

/// <summary>
/// The check of a received Server Command on the PC (design D18; spec "Server Commands run one time and only in
/// time"). The order: the signature over the received bytes, the parse, the Device ID, the kind and its parameters,
/// the expiry in server time, and last the record of the id. The expiry uses only the server time of
/// <see cref="DeviceRequestClock.ServerNow"/>, never the clock of the PC.
/// </summary>
public static class ServerCommandCheck
{
    public const string KindLock = "lock";
    public const string KindSignOut = "sign_out";
    public const string KindEndBreak = "end_break";
    public const string KindSecurityLock = "security_lock";
    public const string KindEndCategoryBreak = "end_category_break";

    public const int MinLockSeconds = 5;
    public const int MaxLockSeconds = 60;

    /// <summary>The length of a command id in bytes (128 random bits, 22 Base64url characters).</summary>
    public const int CommandIdBytes = 16;

    /// <summary>The server sets <c>notAfter</c> to this time after the parent sent the command.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The PC refuses a command with a <c>notAfter</c> further than this after the server time. So no command stays
    /// valid after the PC deletes its id from the log (7 days).
    /// </summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Makes a new command id: 16 random bytes as Base64url without padding.</summary>
    public static string NewCommandId() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(CommandIdBytes));

    /// <summary>The wire name of a kind.</summary>
    public static string WireName(ServerCommandKind kind) => kind switch
    {
        ServerCommandKind.Lock => KindLock,
        ServerCommandKind.SignOut => KindSignOut,
        ServerCommandKind.EndBreak => KindEndBreak,
        ServerCommandKind.SecurityLock => KindSecurityLock,
        ServerCommandKind.EndCategoryBreak => KindEndCategoryBreak,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <param name="document">The UTF-8 bytes of the document, exactly as received.</param>
    /// <param name="signature">The detached signature (IEEE P1363, 64 bytes).</param>
    /// <param name="serverSigningKey">The SubjectPublicKeyInfo of the Server Signing Key that the Pairing saved.</param>
    /// <param name="deviceId">The Device ID of this PC.</param>
    /// <param name="serverNow">The server time of <see cref="DeviceRequestClock.ServerNow"/>; null before the first answer.</param>
    /// <param name="log">The log of the command ids. The check calls it only for a command that passed all other checks.</param>
    public static ServerCommandCheckResult Check(ReadOnlySpan<byte> document, ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> serverSigningKey, string deviceId, DateTimeOffset? serverNow, IServerCommandLog log)
    {
        ArgumentNullException.ThrowIfNull(log);

        if (!P256Signature.Verify(serverSigningKey, document, signature))
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.BadSignature,
                "The signature is not valid for the saved Server Signing Key.");

        ServerCommandDocument command;
        try
        {
            command = PolicyJson.Deserialize<ServerCommandDocument>(document);
        }
        catch (JsonException ex)
        {
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.Malformed, $"The document is not valid JSON for a command: {ex.Message}");
        }

        if (!IsCommandId(command.CommandId))
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.Malformed, "The command id is not 16 bytes of Base64url.");
        if (string.IsNullOrWhiteSpace(command.Sid))
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.Malformed, "The command has no SID.");

        if (!string.Equals(command.DeviceId, deviceId, StringComparison.Ordinal))
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.OtherDevice,
                $"The command is for another Device ID ({command.DeviceId}).");

        ServerCommandKind kind;
        switch (command.Kind)
        {
            case KindLock: kind = ServerCommandKind.Lock; break;
            case KindSignOut: kind = ServerCommandKind.SignOut; break;
            case KindEndBreak: kind = ServerCommandKind.EndBreak; break;
            case KindSecurityLock: kind = ServerCommandKind.SecurityLock; break;
            case KindEndCategoryBreak: kind = ServerCommandKind.EndCategoryBreak; break;
            default:
                return ServerCommandCheckResult.Refused(ServerCommandRefusal.UnknownKind, $"The kind '{command.Kind}' is not known.");
        }

        int? lockSeconds = null;
        string? message = null;
        if (kind == ServerCommandKind.Lock)
        {
            lockSeconds = command.Parameters?.LockSeconds;
            if (lockSeconds is not (>= MinLockSeconds and <= MaxLockSeconds))
                return ServerCommandCheckResult.Refused(ServerCommandRefusal.BadParameters,
                    $"The lock countdown must be {MinLockSeconds} to {MaxLockSeconds} seconds.");
            message = command.Parameters?.Message;
        }

        int? sessionId = null;
        if (kind == ServerCommandKind.SecurityLock)
        {
            sessionId = command.Parameters?.SessionId;
            if (sessionId is not (>= 1))
                return ServerCommandCheckResult.Refused(ServerCommandRefusal.BadParameters, "A security lock needs a session id of 1 or more.");
        }
        Categories.AppCategory? category = null;
        if (kind == ServerCommandKind.EndCategoryBreak)
        {
            if (!Categories.AppCategories.TryParse(command.Parameters?.Category, out var parsed) || !Breaks.CategoryBreakRule.IsAllowedCategory(parsed))
                return ServerCommandCheckResult.Refused(ServerCommandRefusal.BadParameters,
                    "An end of a Category Break needs an App Category other than System.");
            category = parsed;
        }
        var breakStartedUtc = kind is ServerCommandKind.EndBreak or ServerCommandKind.EndCategoryBreak ? command.Parameters?.BreakStartedUtc : null;

        if (serverNow is not { } now)
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.NoServerTime, "The PC has no server time yet.");
        if (now > command.NotAfter)
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.Expired,
                $"The command expired at {command.NotAfter:O} (server time {now:O}).");
        if (command.NotAfter - now > MaxLifetime)
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.ExpiryTooFar,
                $"The expiry {command.NotAfter:O} is too far after the server time {now:O}.");

        var valid = new ServerCommand(command.CommandId, kind, command.Sid, lockSeconds, message, command.NotAfter, sessionId, breakStartedUtc,
            category);
        if (!log.TryRecord(valid))
            return ServerCommandCheckResult.Refused(ServerCommandRefusal.AlreadySeen, "The PC got this command before.");

        return ServerCommandCheckResult.Valid(valid);
    }

    private static bool IsCommandId(string id) => CanonicalBase64Url.Decode(id, CommandIdBytes) != null;
}
