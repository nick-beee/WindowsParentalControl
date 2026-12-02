using System.Buffers.Text;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Domain.PolicySync;

// The bodies of the device routes (central-policy-server, design D4, D7, D12, D13, D14, D18). The PC and the Policy
// Server both use these records with PolicyJson, so the two sides have one contract. Each wire name is fixed with
// [JsonPropertyName]. Bytes are Base64url without padding (Base64UrlBytesConverter). Dates are "yyyy-MM-dd" in the
// Control Time Zone of the PC; times of day are "HH:mm"; points in time are ISO 8601 with an offset.

/// <summary>The paths of the device routes and the name of the signature header.</summary>
public static class DeviceRoutes
{
    /// <summary>The header with the <c>PC-Device</c> signature (<see cref="DeviceRequestSignature"/>).</summary>
    public const string AuthorizationHeader = "Authorization";

    /// <summary><c>POST</c>: <see cref="PairRequest"/> gives <see cref="PairResponse"/>. Not signed: the Pairing Code authorizes it.</summary>
    public const string Pair = "/api/pair";

    /// <summary><c>GET</c> with the query <c>after</c>: <see cref="PollResponse"/>, 204 for nothing new, 410 for a removed device.</summary>
    public const string Poll = "/api/device/poll";

    /// <summary><c>POST</c>: <see cref="UsageUpload"/> gives <see cref="UsageUploadResult"/>.</summary>
    public const string Usage = "/api/device/usage";

    /// <summary><c>DELETE</c>, no body: the unpair of a paired device (design D12).</summary>
    public const string Device = "/api/device";

    /// <summary>A device that is removed gets this status on each signed request (design D9).</summary>
    public const int RemovedStatus = 410;

    /// <summary>A poll without a new revision and without a command ends with this status after the hold.</summary>
    public const int NothingNewStatus = 204;

    /// <summary>The time that the server holds an open poll (design D4).</summary>
    public static readonly TimeSpan PollHold = TimeSpan.FromSeconds(50);

    /// <summary>The path and query of a poll, for example <c>/api/device/poll?after=7</c>.</summary>
    public static string PollAfter(long appliedRevision) =>
        Poll + "?after=" + appliedRevision.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The path and query of a poll with the policy features of the PC (ADR 0017, decision 2), for example
    /// <c>/api/device/poll?after=7&amp;features=category_breaks</c>. The query is part of the signed target, so the server
    /// can trust it. Without a feature the parameter is left out.
    /// </summary>
    public static string PollAfter(long appliedRevision, string features) =>
        string.IsNullOrEmpty(features)
            ? PollAfter(appliedRevision)
            : PollAfter(appliedRevision) + "&" + PolicyFeatures.QueryParameter + "=" + Uri.EscapeDataString(features);

    /// <summary><c>POST</c>: <see cref="ServerCommandResult"/> for a Server Command.</summary>
    public static string CommandResult(string commandId) => $"/api/device/commands/{Uri.EscapeDataString(commandId)}/result";

    /// <summary>
    /// <c>DELETE</c>, no body, signed with the new Device Key: the "Cancel" at the fingerprint (design D7, step 5).
    /// </summary>
    public static string PairCancel(string deviceId) => $"{Pair}/{Uri.EscapeDataString(deviceId)}";
}

/// <summary>
/// The refusal code in the body of a refused device request, for example <c>{"error": "time", ...}</c> (the server
/// answers <c>unsigned</c>, <c>unknownDevice</c>, <c>signature</c>, <c>time</c>, <c>replayed</c> or <c>removed</c>).
/// The PC puts it into its last error, so the parent sees the reason without the server log.
/// </summary>
public static class DeviceRefusal
{
    /// <summary>The longest code that the PC takes over. A longer value is not a code of the server.</summary>
    public const int MaxCodeLength = 32;

    /// <summary>
    /// The value of <c>error</c> if the body is a JSON object and the value is a short code of ASCII letters, digits and
    /// <c>_</c>; else null. A body of a proxy (HTML, text) or of an attacker thus never reaches the last error.
    /// </summary>
    public static string? Code(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty || body.Length > 4096)
            return null;
        try
        {
            var reader = new Utf8JsonReader(body);
            using var document = JsonDocument.ParseValue(ref reader);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("error", out var error)
                || error.ValueKind != JsonValueKind.String)
                return null;
            var code = error.GetString();
            if (string.IsNullOrEmpty(code) || code.Length > MaxCodeLength)
                return null;
            foreach (var c in code)
            {
                if (!(char.IsAsciiLetterOrDigit(c) || c == '_'))
                    return null;
            }
            return code;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The text of the last error for an HTTP status other than 200, 204 and 410, with the code if there is one.</summary>
    public static string Describe(int status, ReadOnlySpan<byte> body) =>
        Code(body) is { } code
            ? string.Create(CultureInfo.InvariantCulture, $"The server answered HTTP {status} ({code}).")
            : string.Create(CultureInfo.InvariantCulture, $"The server answered HTTP {status}.");
}

/// <summary>A signed document: the exact bytes that the server signed, and the detached signature (IEEE P1363).</summary>
/// <param name="Document">The UTF-8 bytes of a <see cref="PolicyRevisionDocument"/>, a <see cref="ServerCommandDocument"/> or a <see cref="RequestDecisionDocument"/>.</param>
public sealed record SignedDocument(
    [property: JsonPropertyName("document"), JsonConverter(typeof(Base64UrlBytesConverter))] byte[] Document,
    [property: JsonPropertyName("signature"), JsonConverter(typeof(Base64UrlBytesConverter))] byte[] Signature);

/// <summary>A local Windows user of the PC (table <c>users</c>).</summary>
public sealed record DeviceUser(
    [property: JsonPropertyName("sid")] string Sid,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("isRestricted")] bool IsRestricted);

/// <summary>
/// The body of <c>POST /api/pair</c> (design D7, step 3). <see cref="Policy"/> is the current policy of the PC with its
/// App Rules; the server keeps these rules for this PC only (design D10).
/// </summary>
/// <param name="DevicePublicKey">The DER SubjectPublicKeyInfo of the new Device Key.</param>
/// <param name="ControlTimeZone">The Windows time zone ID of the Control Time Zone, or null if the PC has none.</param>
/// <param name="Users">The local users of the PC (SID, name, restricted flag).</param>
public sealed record PairRequest(
    [property: JsonPropertyName("pairingCode")] string PairingCode,
    [property: JsonPropertyName("devicePublicKey"), JsonConverter(typeof(Base64UrlBytesConverter))] byte[] DevicePublicKey,
    [property: JsonPropertyName("machineName")] string MachineName,
    [property: JsonPropertyName("controlTimeZone")] string? ControlTimeZone,
    [property: JsonPropertyName("users")] IReadOnlyList<DeviceUser> Users,
    [property: JsonPropertyName("policy")] PolicyContent Policy);

/// <summary>
/// The answer to <c>POST /api/pair</c> (design D7, step 4). The PC shows the fingerprint of
/// <see cref="ServerSigningKey"/>, and after the confirmation it checks <see cref="FirstRevision"/> with that key.
/// </summary>
/// <param name="ServerSigningKey">The DER SubjectPublicKeyInfo of the Server Signing Key.</param>
public sealed record PairResponse(
    [property: JsonPropertyName("deviceId")] string DeviceId,
    [property: JsonPropertyName("serverSigningKey"), JsonConverter(typeof(Base64UrlBytesConverter))] byte[] ServerSigningKey,
    [property: JsonPropertyName("firstRevision")] SignedDocument FirstRevision);

/// <summary>
/// The answer 200 to <c>GET /api/device/poll?after=&lt;rev&gt;</c> (design D4, D18). <see cref="Revision"/> is set
/// only if the server has a revision higher than <c>after</c>. <see cref="Commands"/> are the waiting Server Commands.
/// <see cref="Decisions"/> are the signed Request Decisions that the PC did not confirm (server-telegram, design D8), and
/// <see cref="Features"/> names the features of the server (design D14). A server before server-telegram sends neither
/// field, so both are optional.
/// </summary>
public sealed record PollResponse(
    [property: JsonPropertyName("revision")] SignedDocument? Revision,
    [property: JsonPropertyName("commands")] IReadOnlyList<SignedDocument> Commands,
    [property: JsonPropertyName("decisions"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SignedDocument>? Decisions = null,
    [property: JsonPropertyName("features"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Features = null);

/// <summary>The body of <c>POST /api/device/usage</c> (design D14). It never contains a screen capture.</summary>
/// <param name="ControlTimeZone">The Windows time zone ID of the Control Time Zone, or null if the PC has none.</param>
public sealed record UsageUpload(
    [property: JsonPropertyName("controlTimeZone")] string? ControlTimeZone,
    [property: JsonPropertyName("days")] IReadOnlyList<UsageDay> Days);

/// <summary>
/// The summary of one user and one day. The server replaces its stored summary of (device, SID, date).
/// The process names, file names and paths are untrusted text: the web admin shows them as text only.
/// </summary>
/// <param name="MinutesUsed">The counted minutes (<c>usage.minutes_used</c>).</param>
/// <param name="BonusMinutes">All Bonus Minutes of the day (<c>usage.bonus_minutes</c>: the local ones and the server grants).</param>
/// <param name="CategoryUsage">The Category Usage: App Category to minutes (table <c>category_usage</c>).</param>
public sealed record UsageDay(
    [property: JsonPropertyName("sid")] string Sid,
    [property: JsonPropertyName("date")] DateOnly Date,
    [property: JsonPropertyName("minutesUsed")] int MinutesUsed,
    [property: JsonPropertyName("bonusMinutes")] int BonusMinutes,
    [property: JsonPropertyName("categoryUsage")] IReadOnlyDictionary<string, int> CategoryUsage,
    [property: JsonPropertyName("appActivity")] IReadOnlyList<AppActivityHour> AppActivity,
    [property: JsonPropertyName("blockedStarts")] IReadOnlyList<BlockedStartSummary> BlockedStarts,
    [property: JsonPropertyName("graceRequests")] IReadOnlyList<GraceRequestSummary> GraceRequests);

/// <summary>
/// A row of <c>app_activity_named</c>: the minutes of one exe name and App Name in one hour (0 to 23) of the day
/// (app-identity, design D5). <see cref="AppName"/> and <see cref="ExePath"/> are null if the row has none; an older PC
/// sends neither field. The row never carries a window title.
/// </summary>
/// <param name="AppName">The App Name: cosmetic and untrusted text, at most 128 characters.</param>
/// <param name="ExePath">The last full exe path of the row.</param>
public sealed record AppActivityHour(
    [property: JsonPropertyName("processName")] string ProcessName,
    [property: JsonPropertyName("hour")] int Hour,
    [property: JsonPropertyName("minutes")] int Minutes,
    [property: JsonPropertyName("appName")] string? AppName = null,
    [property: JsonPropertyName("exePath")] string? ExePath = null)
{
    /// <summary>The longest App Name that the Policy Server takes (the length that <see cref="AppNameResolver"/> cuts to).</summary>
    public const int MaxAppNameLength = AppNameResolver.MaxLength;

    /// <summary>The longest exe path that the Policy Server takes. One longer value refuses the whole upload.</summary>
    public const int MaxExePathLength = 1024;

    /// <summary>
    /// The row as the PC sends it (app-identity, design D5): an empty App Name or path becomes null, a path over
    /// <see cref="MaxExePathLength"/> becomes null, and an App Name over <see cref="MaxAppNameLength"/> is cut. So one
    /// long value never makes the server refuse the batch again and again. The row keeps its minutes.
    /// </summary>
    public static AppActivityHour ForUpload(string processName, int hour, int minutes, string? appName, string? exePath) =>
        new(processName, hour, minutes,
            string.IsNullOrEmpty(appName) ? null : appName.Length > MaxAppNameLength ? appName[..MaxAppNameLength] : appName,
            string.IsNullOrEmpty(exePath) || exePath.Length > MaxExePathLength ? null : exePath);
}

/// <summary>A row of <c>blocked_starts</c>: the starts of one Blocked Program on the day.</summary>
/// <param name="ClosedCount">The starts that the service closed.</param>
/// <param name="SuspendedCount">The starts that the service suspended.</param>
public sealed record BlockedStartSummary(
    [property: JsonPropertyName("fileName")] string FileName,
    [property: JsonPropertyName("exePath")] string ExePath,
    [property: JsonPropertyName("closedCount")] int ClosedCount,
    [property: JsonPropertyName("suspendedCount")] int SuspendedCount,
    [property: JsonPropertyName("firstAt")] DateTimeOffset FirstAt,
    [property: JsonPropertyName("lastAt")] DateTimeOffset LastAt)
{
    /// <summary>The longest file name that the Policy Server takes (the longest file name of Windows).</summary>
    public const int MaxFileNameLength = 260;

    /// <summary>
    /// The row as the PC sends it (#128): a path over <see cref="AppActivityHour.MaxExePathLength"/> keeps its end
    /// (the folder of the program and the file name) after a "…", and a file name over <see cref="MaxFileNameLength"/>
    /// is cut. So one long value never makes the server refuse the batch again and again. The counts stay.
    /// </summary>
    public static BlockedStartSummary ForUpload(string fileName, string exePath, int closedCount, int suspendedCount,
        DateTimeOffset firstAt, DateTimeOffset lastAt) =>
        new(fileName.Length > MaxFileNameLength ? fileName[..MaxFileNameLength] : fileName,
            exePath.Length > AppActivityHour.MaxExePathLength
                ? "…" + exePath[^(AppActivityHour.MaxExePathLength - 1)..]
                : exePath,
            closedCount, suspendedCount, firstAt, lastAt);
}

/// <summary>
/// A row of <c>grace_requests</c> of the day. <see cref="Kind"/> is <c>request_type</c> ("extension" or
/// "schedule_change"); <see cref="Status"/> is the stored status (for example "PENDING"). The free text of the child
/// and of the parent (<c>reason</c>, <c>decline_reason</c>) is not in the summary.
/// </summary>
/// <param name="Id">The local id of the request on the PC.</param>
/// <param name="TargetDate">The day of a schedule change, or null.</param>
/// <param name="RequestedStart">The requested start "HH:mm" of a schedule change, or null.</param>
/// <param name="RequestedEnd">The requested end "HH:mm" of a schedule change, or null.</param>
public sealed record GraceRequestSummary(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("requestedMinutes")] int RequestedMinutes,
    [property: JsonPropertyName("targetDate")] DateOnly? TargetDate,
    [property: JsonPropertyName("requestedStart")] string? RequestedStart,
    [property: JsonPropertyName("requestedEnd")] string? RequestedEnd,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt,
    [property: JsonPropertyName("resolvedAt")] DateTimeOffset? ResolvedAt);

/// <summary>
/// The answer to <c>POST /api/device/usage</c>. The server has the summaries of each day up to and with
/// <see cref="ConfirmedThrough"/>; the PC saves it in <c>server_link.usage_confirmed_through</c> and sends the later days again.
/// </summary>
public sealed record UsageUploadResult(
    [property: JsonPropertyName("confirmedThrough")] DateOnly ConfirmedThrough);

/// <summary>The body of <c>POST /api/device/commands/{id}/result</c> (design D18).</summary>
/// <param name="Result">One of <see cref="Done"/>, <see cref="NotSignedIn"/>, <see cref="NoBreak"/>, <see cref="Failed"/>.</param>
/// <param name="Detail">A short reason, or null.</param>
public sealed record ServerCommandResult(
    [property: JsonPropertyName("result")] string Result,
    [property: JsonPropertyName("detail")] string? Detail = null)
{
    public const string Done = "done";
    public const string NotSignedIn = "not_signed_in";
    public const string NoBreak = "no_break";
    public const string Failed = "failed";

    [JsonIgnore]
    public bool IsKnownResult => Result is Done or NotSignedIn or NoBreak or Failed;
}

/// <summary>
/// Writes bytes as Base64url without padding and reads only that canonical form. Standard Base64, padding or a
/// character outside the alphabet is a <see cref="JsonException"/>.
/// </summary>
public sealed class Base64UrlBytesConverter : JsonConverter<byte[]>
{
    public override byte[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("Bytes must be a Base64url string.");
        var text = reader.GetString()!;
        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(text);
        }
        catch (FormatException)
        {
            throw new JsonException("The string is not valid Base64url.");
        }
        if (Base64Url.EncodeToString(bytes) != text)
            throw new JsonException("The string is not canonical Base64url without padding.");
        return bytes;
    }

    public override void Write(Utf8JsonWriter writer, byte[] value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Base64Url.EncodeToString(value));
}
