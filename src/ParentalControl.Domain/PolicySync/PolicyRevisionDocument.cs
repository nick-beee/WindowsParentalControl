using System.Text.Json.Serialization;

namespace ParentalControl.Domain.PolicySync;

// The Policy Revision document (central-policy-server, design D6 and D8). Each wire name is fixed with
// [JsonPropertyName], so a rename in C# does not change the JSON. The Policy Server signs the UTF-8 bytes of this
// document, and the PC checks the signature before it parses them (PolicyRevisionCheck).

/// <summary>
/// A Policy Revision: the complete policy of one Device, with a number that only grows.
/// <see cref="CreatedUtc"/> is only for display. The PC never uses a time for the order.
/// </summary>
public sealed record PolicyRevisionDocument(
    [property: JsonPropertyName("deviceId")] string DeviceId,
    [property: JsonPropertyName("revision")] long Revision,
    [property: JsonPropertyName("createdUtc")] DateTimeOffset CreatedUtc,
    [property: JsonPropertyName("policy")] PolicyContent Policy);

/// <summary>The policy part of a Policy Revision (design D8).</summary>
/// <param name="Users">The users of the Device, each with its per-user policy.</param>
/// <param name="AppCategories">The App Categories (table <c>app_categories</c>).</param>
/// <param name="AppRules">The App Rules for all PCs and for this PC (design D10).</param>
/// <param name="Settings">Only keys of <see cref="PolicySettings.AllowedKeys"/>. Another key makes the revision invalid.</param>
/// <param name="BonusGrants">The Bonus Grants of the server for today and the day before.</param>
public sealed record PolicyContent(
    [property: JsonPropertyName("users")] IReadOnlyList<PolicyUser> Users,
    [property: JsonPropertyName("appCategories")] IReadOnlyList<PolicyAppCategory> AppCategories,
    [property: JsonPropertyName("appRules")] IReadOnlyList<PolicyAppRule> AppRules,
    [property: JsonPropertyName("settings")] IReadOnlyDictionary<string, string> Settings,
    [property: JsonPropertyName("bonusGrants")] IReadOnlyList<PolicyBonusGrant> BonusGrants);

/// <summary>
/// A user of the Device (table <c>users</c>) and its policy. The SID is the key on the PC.
/// <see cref="Removed"/> is true only if the parent removed the user on the server: then the apply sets
/// <c>is_restricted = 0</c>. A local user that the revision does not name keeps its row (design D8, step 2).
/// </summary>
/// <param name="Limit">The daily limit and window (table <c>limits</c>), or null for none.</param>
/// <param name="ScheduleDays">The day schedules (table <c>schedule_days</c>).</param>
/// <param name="ScheduleExceptions">The schedule exceptions from today on (table <c>schedule_exceptions</c>).</param>
/// <param name="BreakRule">The Break Rule (table <c>break_rules</c>), or null for none.</param>
/// <param name="CategoryBreakRules">
/// The Category Break Rules (table <c>category_break_rules</c>, change <c>category-breaks</c>, design D10). A list replaces
/// the stored rules of the user, an empty list removes them. Null means a server that does not know the field: the PC
/// keeps its stored rules (ADR 0017, decision 6). The constructor default keeps the field optional for
/// <see cref="PolicyJson"/>, so a document of an older server or PC still parses; a null list is not written.
/// </param>
/// <param name="BreaksOffDate">
/// The day of Breaks Off Today of the user (change <c>bedtime-extension</c>, design D4), or null for none. The PC has no
/// Breaks on the day of its Control Time Zone that equals it. A null value is not written, so an older PC or server
/// ignores it; it only relaxes, so a side that drops it restricts more.
/// </param>
public sealed record PolicyUser(
    [property: JsonPropertyName("sid")] string Sid,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("isRestricted")] bool IsRestricted,
    [property: JsonPropertyName("limit")] PolicyLimit? Limit,
    [property: JsonPropertyName("scheduleDays")] IReadOnlyList<PolicyScheduleDay> ScheduleDays,
    [property: JsonPropertyName("scheduleExceptions")] IReadOnlyList<PolicyScheduleException> ScheduleExceptions,
    [property: JsonPropertyName("breakRule")] PolicyBreakRule? BreakRule,
    [property: JsonPropertyName("removed")] bool Removed = false,
    [property: JsonPropertyName("categoryBreakRules"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<PolicyCategoryBreakRule>? CategoryBreakRules = null,
    [property: JsonPropertyName("breaksOffDate"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateOnly? BreaksOffDate = null);

/// <summary>A row of <c>limits</c>. The times are "HH:mm", as the PC stores them.</summary>
public sealed record PolicyLimit(
    [property: JsonPropertyName("dailyMinutes")] int DailyMinutes,
    [property: JsonPropertyName("scheduleStart")] string ScheduleStart,
    [property: JsonPropertyName("scheduleEnd")] string ScheduleEnd);

/// <summary>A row of <c>schedule_days</c>. <see cref="DayOfWeek"/> has the value of <c>day_of_week</c>.</summary>
public sealed record PolicyScheduleDay(
    [property: JsonPropertyName("dayOfWeek")] int DayOfWeek,
    [property: JsonPropertyName("dailyMinutes")] int DailyMinutes,
    [property: JsonPropertyName("scheduleStart")] string ScheduleStart,
    [property: JsonPropertyName("scheduleEnd")] string ScheduleEnd);

/// <summary>A row of <c>schedule_exceptions</c>. The date is "yyyy-MM-dd" in the Control Time Zone of the PC.</summary>
public sealed record PolicyScheduleException(
    [property: JsonPropertyName("date")] DateOnly Date,
    [property: JsonPropertyName("dailyMinutes")] int DailyMinutes,
    [property: JsonPropertyName("scheduleStart")] string ScheduleStart,
    [property: JsonPropertyName("scheduleEnd")] string ScheduleEnd);

/// <summary>A row of <c>break_rules</c>.</summary>
public sealed record PolicyBreakRule(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("useMinutes")] int UseMinutes,
    [property: JsonPropertyName("breakMinutes")] int BreakMinutes);

/// <summary>A row of <c>category_break_rules</c>. <see cref="Category"/> is the name of an App Category except System.</summary>
public sealed record PolicyCategoryBreakRule(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("useMinutes")] int UseMinutes,
    [property: JsonPropertyName("breakMinutes")] int BreakMinutes);

/// <summary>A row of <c>app_categories</c>. A null limit means no limit on that kind of day.</summary>
/// <param name="Mode">
/// The Category Mode "allowed" or "blocked" (change <c>category-allow-deny</c>, design D9). Null means a side that does not
/// know the field: the PC keeps its stored mode. A null value is not written.
/// </param>
public sealed record PolicyAppCategory(
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("weekdayMinutes")] int? WeekdayMinutes,
    [property: JsonPropertyName("weekendMinutes")] int? WeekendMinutes,
    [property: JsonPropertyName("mode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mode = null);

/// <summary>
/// A row of <c>app_rules</c>. <see cref="MatchType"/> is "file", "folder" or "package", as in the table.
/// The revision has no local row id: the apply replaces all rows.
/// </summary>
/// <param name="IsBlocked">
/// The block switch of the Legacy Shape (<see cref="LegacyShape.OfRule"/>). A PC that reads <paramref name="Exception"/>
/// does not use it.
/// </param>
/// <param name="Exception">
/// The Rule Exception "inherit", "allow" or "block" (change <c>category-allow-deny</c>, design D9). Null means a side that
/// does not know the field: then <paramref name="IsBlocked"/> gives "block" or "inherit". A null value is not written.
/// </param>
public sealed record PolicyAppRule(
    [property: JsonPropertyName("matchType")] string MatchType,
    [property: JsonPropertyName("pattern")] string Pattern,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("weekdayMinutes")] int? WeekdayMinutes,
    [property: JsonPropertyName("weekendMinutes")] int? WeekendMinutes,
    [property: JsonPropertyName("isDefault")] bool IsDefault,
    [property: JsonPropertyName("isBlocked")] bool IsBlocked,
    [property: JsonPropertyName("exception"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Exception = null);

/// <summary>
/// A Bonus Grant of the server. The PC adds <see cref="Minutes"/> to the Bonus Minutes of the user and day one time
/// only, by <see cref="Id"/>. The date is in the Control Time Zone of the PC.
/// </summary>
public sealed record PolicyBonusGrant(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("sid")] string Sid,
    [property: JsonPropertyName("date")] DateOnly Date,
    [property: JsonPropertyName("minutes")] int Minutes);
