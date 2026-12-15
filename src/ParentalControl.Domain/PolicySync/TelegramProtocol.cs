using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace ParentalControl.Domain.PolicySync;

// The device routes of server-telegram (design D6, D7, D8, D11, D14). The PC sends typed data; the Policy Server writes
// the German Telegram text. Each value from a device is untrusted: the server escapes it, limits its length and never
// puts it into the data of a button (spec "Data from a device is shown only as text").

/// <summary>The paths of the device routes of server-telegram and the feature names of the server.</summary>
public static class TelegramRoutes
{
    /// <summary><c>POST</c>: <see cref="ParentAlertBatch"/> gives <see cref="ParentAlertBatchResult"/>.</summary>
    public const string Alerts = "/api/device/alerts";

    /// <summary><c>POST</c>: <see cref="DeviceGraceRequest"/> gives <see cref="DeviceGraceRequestResult"/>.</summary>
    public const string GraceRequests = "/api/device/grace-requests";

    /// <summary><c>POST</c>: <see cref="TelegramBotOffer"/> gives <see cref="TelegramBotOfferResult"/>.</summary>
    public const string TelegramOffer = "/api/device/telegram-offer";

    /// <summary>
    /// The header with the features of the server, on each answer of a device route, also on 204 (design D14). The PC
    /// reads it from each answer, so a PC without a new revision still learns that the server has the feature.
    /// </summary>
    public const string FeaturesHeader = "X-PC-Server-Features";

    /// <summary>The feature of a server with the Telegram bot of server-telegram.</summary>
    public const string FeatureTelegram = "telegram";

    /// <summary>
    /// The feature of a server with the Category Break Rules of change category-breaks (ADR 0017): it stores them, sends
    /// them in each revision and takes the Parent Alert <see cref="ParentAlertKinds.CategoryBreakStarted"/>.
    /// </summary>
    public const string FeatureCategoryBreaks = PolicyFeatures.CategoryBreaks;

    /// <summary>
    /// The feature of a server with the Category Modes, the Rule Exceptions and the category Browser (category-allow-deny,
    /// ADR 0020). Without it, the PC adds the Browser minutes to Unknown in its usage upload.
    /// </summary>
    public const string FeatureCategoryModes = PolicyFeatures.CategoryModes;

    /// <summary><c>POST</c>, empty body: the PC applied (or refused for good) the Request Decision.</summary>
    public static string DecisionAck(string decisionId) => $"/api/device/decisions/{Uri.EscapeDataString(decisionId)}/ack";

    /// <summary>The features in the value of <see cref="FeaturesHeader"/> (a list with commas).</summary>
    public static IReadOnlyList<string> ParseFeatures(string? header) =>
        string.IsNullOrWhiteSpace(header)
            ? []
            : header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(f => f.Length <= 32 && f.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
                .ToList();
}

/// <summary>The kinds of a Parent Alert (design D6). The server refuses each other kind.</summary>
public static class ParentAlertKinds
{
    public const string UserSignIn = "user_sign_in";
    public const string UserSignOut = "user_sign_out";
    public const string AdminSignIn = "admin_sign_in";
    public const string AdminLoginBlocked = "admin_login_blocked";
    public const string AdminSetupNeeded = "admin_setup_needed";
    public const string DataFolderQuarantined = "data_folder_quarantined";
    public const string DataFolderRelocated = "data_folder_relocated";
    public const string WebPortBlocked = "web_port_blocked";
    public const string BreakStarted = "break_started";

    /// <summary>A Category Break started (category-breaks, design D9). The PC sends it only to a server with the feature.</summary>
    public const string CategoryBreakStarted = "category_break_started";
    public const string BlockedStart = "blocked_start";

    /// <summary>A German text that the PC made, sent without markup.</summary>
    public const string Text = "text";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        UserSignIn, UserSignOut, AdminSignIn, AdminLoginBlocked, AdminSetupNeeded, DataFolderQuarantined, DataFolderRelocated,
        WebPortBlocked, BreakStarted, BlockedStart, Text, CategoryBreakStarted,
    };
}

/// <summary>
/// The typed data of a Parent Alert. Each kind uses some of the fields (see <see cref="ParentAlertCheck"/>); the
/// others stay null. Each text is untrusted.
/// </summary>
/// <param name="Username">The Windows user of the event.</param>
/// <param name="Sid">The SID of the user (<c>admin_sign_in</c>, <c>break_started</c>).</param>
/// <param name="SessionId">The Windows session of <c>admin_sign_in</c>, for the button "Nicht ich — PC sperren".</param>
/// <param name="RemainingMinutes">The Allowance Time left at a sign-in.</param>
/// <param name="ScheduleStart">The start "HH:mm" of the Schedule Window at a sign-in, or null.</param>
/// <param name="ScheduleEnd">The end "HH:mm" of the Schedule Window at a sign-in, or null.</param>
/// <param name="MinutesUsedToday">The minutes of the day at a sign-out.</param>
/// <param name="Source">The source of <c>admin_login_blocked</c>.</param>
/// <param name="AllSources">True if <c>admin_login_blocked</c> blocks each source.</param>
/// <param name="Until">The end of the block of <c>admin_login_blocked</c>.</param>
/// <param name="From">The old data folder of <c>data_folder_relocated</c>.</param>
/// <param name="To">The new data folder (<c>data_folder_relocated</c>) or the moved folder (<c>data_folder_quarantined</c>).</param>
/// <param name="Owner">The program that holds the port (<c>web_port_blocked</c>).</param>
/// <param name="BreakStartedUtc">The start of the Break (<c>break_started</c>).</param>
/// <param name="BreakEndsUtc">The planned end of the Break (<c>break_started</c>).</param>
/// <param name="FileName">The exe file name of <c>blocked_start</c>.</param>
/// <param name="ExePath">The exe path of <c>blocked_start</c>.</param>
/// <param name="Closed">True if the service closed the Blocked Start; false if it suspended it.</param>
/// <param name="Text">The German text of the kind <c>text</c>.</param>
/// <param name="Category">The App Category of <c>category_break_started</c> (category-breaks, design D9).</param>
public sealed record ParentAlertPayload(
    [property: JsonPropertyName("username")] string? Username = null,
    [property: JsonPropertyName("sid")] string? Sid = null,
    [property: JsonPropertyName("sessionId")] int? SessionId = null,
    [property: JsonPropertyName("remainingMinutes")] int? RemainingMinutes = null,
    [property: JsonPropertyName("scheduleStart")] string? ScheduleStart = null,
    [property: JsonPropertyName("scheduleEnd")] string? ScheduleEnd = null,
    [property: JsonPropertyName("minutesUsedToday")] int? MinutesUsedToday = null,
    [property: JsonPropertyName("source")] string? Source = null,
    [property: JsonPropertyName("allSources")] bool? AllSources = null,
    [property: JsonPropertyName("until")] DateTimeOffset? Until = null,
    [property: JsonPropertyName("from")] string? From = null,
    [property: JsonPropertyName("to")] string? To = null,
    [property: JsonPropertyName("owner")] string? Owner = null,
    [property: JsonPropertyName("breakStartedUtc")] DateTimeOffset? BreakStartedUtc = null,
    [property: JsonPropertyName("breakEndsUtc")] DateTimeOffset? BreakEndsUtc = null,
    [property: JsonPropertyName("fileName")] string? FileName = null,
    [property: JsonPropertyName("exePath")] string? ExePath = null,
    [property: JsonPropertyName("closed")] bool? Closed = null,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("category"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Category = null);

/// <summary>One Parent Alert (design D6).</summary>
/// <param name="AlertId">128 random bits from the PC as Base64url (<see cref="ParentAlertCheck.NewAlertId"/>). The server sends an id one time only.</param>
/// <param name="Kind">One of <see cref="ParentAlertKinds"/>.</param>
/// <param name="EventTime">The time of the event as the PC recorded it, with its offset. Display data only.</param>
public sealed record ParentAlert(
    [property: JsonPropertyName("alertId")] string AlertId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("eventTime")] DateTimeOffset EventTime,
    [property: JsonPropertyName("payload")] ParentAlertPayload Payload);

/// <summary>The body of <c>POST /api/device/alerts</c>: at most <see cref="ParentAlertCheck.MaxBatch"/> alerts.</summary>
public sealed record ParentAlertBatch(
    [property: JsonPropertyName("alerts")] IReadOnlyList<ParentAlert> Alerts);

/// <summary>
/// The answer to <c>POST /api/device/alerts</c>: the ids that the server took (also a known id, and an alert above the
/// hourly cap that the server drops). The PC deletes these alerts. An id that is not in the list was refused for
/// good (a bad shape): the PC deletes it too and does not send it again.
/// </summary>
public sealed record ParentAlertBatchResult(
    [property: JsonPropertyName("accepted")] IReadOnlyList<string> Accepted,
    [property: JsonPropertyName("refused")] IReadOnlyList<string> Refused);

/// <summary>The checks of a Parent Alert that both sides use.</summary>
public static class ParentAlertCheck
{
    public const int AlertIdBytes = 16;
    public const int MaxBatch = 20;
    public const int MaxTextLength = 2000;
    public const int MaxValueLength = 1024;

    /// <summary>The server accepts at most this many alerts of one device in one hour (design D6).</summary>
    public const int MaxPerHour = 60;

    /// <summary>The PC and the server keep an alert that they could not send at most this long (design D6).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    public static string NewAlertId() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(AlertIdBytes));

    public static bool IsAlertId(string? id) => id is not null && CanonicalBase64Url.Decode(id, AlertIdBytes) != null;

    /// <summary>Null if the alert has a valid id, a known kind and the fields of its kind; else the reason.</summary>
    public static string? Error(ParentAlert alert)
    {
        if (!IsAlertId(alert.AlertId))
            return "The alert id is not 16 bytes of Base64url.";
        if (!ParentAlertKinds.All.Contains(alert.Kind))
            return $"The kind '{alert.Kind}' is not known.";
        var p = alert.Payload;
        foreach (var value in new[] { p.Username, p.Sid, p.ScheduleStart, p.ScheduleEnd, p.Source, p.From, p.To, p.Owner, p.FileName, p.ExePath, p.Category })
        {
            if (value is { Length: > MaxValueLength })
                return "A value of the alert is too long.";
        }
        return alert.Kind switch
        {
            ParentAlertKinds.UserSignIn or ParentAlertKinds.UserSignOut when string.IsNullOrWhiteSpace(p.Username) => "The alert has no user.",
            ParentAlertKinds.AdminSignIn when string.IsNullOrWhiteSpace(p.Username) || p.SessionId is not (>= 0) => "The alert has no user or session.",
            ParentAlertKinds.BreakStarted when string.IsNullOrWhiteSpace(p.Sid) || p.BreakStartedUtc is null || p.BreakEndsUtc is null
                || p.BreakEndsUtc <= p.BreakStartedUtc => "The Break alert has no SID, start or end.",
            ParentAlertKinds.CategoryBreakStarted when string.IsNullOrWhiteSpace(p.Sid) || p.BreakStartedUtc is null || p.BreakEndsUtc is null
                || p.BreakEndsUtc <= p.BreakStartedUtc
                || !Categories.AppCategories.TryParse(p.Category, out var category) || !Breaks.CategoryBreakRule.IsAllowedCategory(category)
                => "The Category Break alert has no SID, category, start or end.",
            ParentAlertKinds.BlockedStart when string.IsNullOrWhiteSpace(p.FileName) || p.Closed is null => "The alert has no exe.",
            ParentAlertKinds.Text when string.IsNullOrWhiteSpace(p.Text) || p.Text.Length > MaxTextLength => "The text is empty or too long.",
            _ => null,
        };
    }
}

/// <summary>
/// The body of <c>POST /api/device/grace-requests</c> (design D7): a Grace Request that the child saved on the PC.
/// </summary>
/// <param name="LocalId">The id of the request in <c>grace_requests</c> on the PC.</param>
/// <param name="Kind"><c>extension</c> or <c>schedule_change</c>.</param>
/// <param name="Minutes">The requested minutes (extension) or the daily minutes of the schedule change.</param>
/// <param name="Date">The day of the request in the Control Time Zone of the PC.</param>
/// <param name="TargetDate">The day of a schedule change, or null.</param>
/// <param name="RequestedStart">The start "HH:mm" of a schedule change, or null.</param>
/// <param name="RequestedEnd">The end "HH:mm" of a schedule change, or null.</param>
/// <param name="Reason">The text of the child, at most <see cref="DeviceGraceRequest.MaxReasonLength"/> characters. Untrusted.</param>
/// <param name="CreatedAt">The time of the request on the PC, with its offset.</param>
public sealed record DeviceGraceRequest(
    [property: JsonPropertyName("localId")] long LocalId,
    [property: JsonPropertyName("sid")] string Sid,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("minutes")] int Minutes,
    [property: JsonPropertyName("date")] DateOnly Date,
    [property: JsonPropertyName("targetDate")] DateOnly? TargetDate,
    [property: JsonPropertyName("requestedStart")] string? RequestedStart,
    [property: JsonPropertyName("requestedEnd")] string? RequestedEnd,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt)
{
    public const string KindExtension = "extension";
    public const string KindScheduleChange = "schedule_change";
    public const int MaxReasonLength = 500;

    /// <summary>Null if the request has a valid shape; else the reason. The server checks the user and the day itself.</summary>
    [JsonIgnore]
    public string? Error
    {
        get
        {
            if (LocalId <= 0)
                return "The local id must be positive.";
            if (string.IsNullOrWhiteSpace(Sid) || Sid.Length > 256)
                return "The SID is not valid.";
            if (Username is null || Username.Length > 256)
                return "The user name is not valid.";
            if (Reason is { Length: > MaxReasonLength })
                return "The reason is too long.";
            return Kind switch
            {
                KindExtension when Minutes is >= 1 and <= Categories.DailyLimit.MaxMinutes => null,
                KindScheduleChange when TargetDate is not null && Minutes is >= 0 and <= Categories.DailyLimit.MaxMinutes
                    && PolicyContentValidator.IsTimeOfDay(RequestedStart) && PolicyContentValidator.IsTimeOfDay(RequestedEnd) => null,
                KindExtension or KindScheduleChange => "The minutes, the day or the times are not valid.",
                _ => $"The kind '{Kind}' is not known.",
            };
        }
    }
}

/// <summary>The answer to <c>POST /api/device/grace-requests</c>. The PC marks the request as sent.</summary>
public sealed record DeviceGraceRequestResult(
    [property: JsonPropertyName("accepted")] bool Accepted);

/// <summary>The body of <c>POST /api/device/telegram-offer</c> (design D11): the local bot token of the PC.</summary>
public sealed record TelegramBotOffer(
    [property: JsonPropertyName("botToken")] string BotToken);

/// <summary>
/// The answer to <c>POST /api/device/telegram-offer</c>. The PC deletes its local token only if
/// <see cref="Accepted"/> is true. <see cref="Reason"/> is <c>serverHasBot</c>, <c>offerOpen</c> or <c>tokenRefused</c>.
/// </summary>
public sealed record TelegramBotOfferResult(
    [property: JsonPropertyName("accepted")] bool Accepted,
    [property: JsonPropertyName("reason")] string? Reason = null)
{
    public const string ReasonServerHasBot = "serverHasBot";
    public const string ReasonOfferOpen = "offerOpen";
    public const string ReasonTokenRefused = "tokenRefused";
}

/// <summary>The kinds of a Request Decision (design D8).</summary>
public static class RequestDecisionKinds
{
    public const string ApprovedMinutes = "approved_minutes";
    public const string ApprovedException = "approved_exception";
    public const string ApprovedWeekly = "approved_weekly";
    public const string Declined = "declined";
}

/// <summary>
/// A Request Decision as the server signs it (design D8): the answer of the parent to one Grace Request of one PC.
/// <see cref="NotAfter"/> is in server time, 7 days after the decision.
/// </summary>
/// <param name="LocalRequestId">The id of the request on the PC (<see cref="DeviceGraceRequest.LocalId"/>).</param>
/// <param name="Minutes">The approved minutes, or the daily minutes of a schedule change; null for a decline.</param>
/// <param name="Date">The day of the request (minutes) or of the exception; null for a weekly change and a decline.</param>
/// <param name="DayOfWeek">The weekday 0 (Sunday) to 6 of a weekly change, else null.</param>
/// <param name="Start">The start "HH:mm" of a schedule change, else null.</param>
/// <param name="End">The end "HH:mm" of a schedule change, else null.</param>
/// <param name="PresetReason">The decline preset 1 to 4, or null.</param>
/// <param name="CustomReason">The decline text of the parent, at most 200 characters, or null.</param>
/// <param name="MinRevision">The PC applies the decision only after it applied this revision; 0 for a decline.</param>
public sealed record RequestDecisionDocument(
    [property: JsonPropertyName("decisionId")] string DecisionId,
    [property: JsonPropertyName("deviceId")] string DeviceId,
    [property: JsonPropertyName("localRequestId")] long LocalRequestId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("minutes")] int? Minutes,
    [property: JsonPropertyName("date")] DateOnly? Date,
    [property: JsonPropertyName("dayOfWeek")] int? DayOfWeek,
    [property: JsonPropertyName("start")] string? Start,
    [property: JsonPropertyName("end")] string? End,
    [property: JsonPropertyName("presetReason")] int? PresetReason,
    [property: JsonPropertyName("customReason")] string? CustomReason,
    [property: JsonPropertyName("minRevision")] long MinRevision,
    [property: JsonPropertyName("notAfter")] DateTimeOffset NotAfter);

/// <summary>A Request Decision that passed <see cref="RequestDecisionCheck.Check"/>.</summary>
public sealed record RequestDecision(
    string DecisionId,
    long LocalRequestId,
    string Kind,
    int? Minutes,
    DateOnly? Date,
    DayOfWeek? DayOfWeek,
    TimeOnly? Start,
    TimeOnly? End,
    int? PresetReason,
    string? CustomReason,
    long MinRevision,
    DateTimeOffset NotAfter)
{
    public bool IsApproval => Kind != RequestDecisionKinds.Declined;
}

/// <summary>Formats of the dates and times on the wire of server-telegram.</summary>
public static class TelegramWire
{
    public static string Time(TimeOnly value) => value.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static TimeOnly? ParseTime(string? value) =>
        PolicyContentValidator.IsTimeOfDay(value) ? TimeOnly.ParseExact(value!, "HH:mm", CultureInfo.InvariantCulture) : null;
}
