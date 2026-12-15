using ParentalControl.Domain.Messages;
using System.Globalization;
using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;

namespace ParentalControl.Server.Policy;

/// <summary>A user in the policy of one device (table <c>policy_users</c>, design D11). <see cref="Id"/> is the <c>userId</c> of the admin routes.</summary>
public sealed record PolicyUserRow(long Id, string DeviceId, string Sid, string DisplayName, bool IsRestricted, bool Removed);

/// <summary>A row of <c>schedule_exceptions</c>.</summary>
public sealed record ScheduleExceptionRow(long Id, long UserId, DateOnly Date, int DailyMinutes, string ScheduleStart, string ScheduleEnd);

/// <summary>
/// A row of <c>app_rules</c>. <see cref="DeviceScope"/> is null for all devices (design D10). The category and the Rule
/// Exception are the truth; an older PC gets the Legacy Shape from them (category-allow-deny, design D17).
/// </summary>
public sealed record AppRuleRow(long Id, string MatchType, string Pattern, string Category, int? WeekdayMinutes, int? WeekendMinutes,
    bool IsDefault, RuleException Exception, string? DeviceScope)
{
    /// <summary>The rule as the Domain type. The stored values passed the checks of the routes.</summary>
    public AppRule ToAppRule() => new(Id, PolicyRepository.ParseMatchType(MatchType)!.Value, Pattern,
        AppCategories.TryParse(Category, out var category) ? category : AppCategory.Unknown,
        WeekdayMinutes is null && WeekendMinutes is null ? null : new DailyLimit(WeekdayMinutes, WeekendMinutes), Exception);
}

/// <summary>A row of <c>bonus_grants</c>.</summary>
public sealed record BonusGrantRow(string GrantId, string DeviceId, long UserId, string Sid, DateOnly Date, int Minutes);

/// <summary>
/// The policy tables of the server: the per-user tables (per device and SID), the App Categories, the App Rules with
/// their device scope, the settings and the Bonus Grants. Each method takes a <see cref="DbSession"/>; a change runs
/// in the transaction of <see cref="PolicyService.Change{T}"/>, which then makes the revisions.
/// </summary>
public static class PolicyRepository
{
    public const string DateFormat = "yyyy-MM-dd";

    // ── Users ──

    private const string UserColumns = "id, device_id, sid, display_name, is_restricted, removed";

    public static PolicyUserRow? GetUser(DbSession db, long userId) =>
        db.QuerySingle($"SELECT {UserColumns} FROM policy_users WHERE id = $id", MapUser, ("$id", userId));

    public static PolicyUserRow? GetUserBySid(DbSession db, string deviceId, string sid) =>
        db.QuerySingle($"SELECT {UserColumns} FROM policy_users WHERE device_id = $device AND sid = $sid COLLATE NOCASE",
            MapUser, ("$device", deviceId), ("$sid", sid));

    /// <summary>The users of a device, ordered by SID (the order of the revision).</summary>
    public static List<PolicyUserRow> Users(DbSession db, string deviceId) =>
        db.Query($"SELECT {UserColumns} FROM policy_users WHERE device_id = $device ORDER BY sid", MapUser, ("$device", deviceId));

    /// <summary>Adds the user or updates its name and flag. Returns its id.</summary>
    public static long UpsertUser(DbSession db, string deviceId, string sid, string displayName, bool isRestricted)
    {
        db.Execute(
            """
            INSERT INTO policy_users (device_id, sid, display_name, is_restricted)
            VALUES ($device, $sid, $name, $restricted)
            ON CONFLICT (device_id, sid) DO UPDATE SET display_name = excluded.display_name, is_restricted = excluded.is_restricted
            """,
            ("$device", deviceId), ("$sid", sid), ("$name", displayName), ("$restricted", isRestricted ? 1 : 0));
        return db.ScalarLong("SELECT id FROM policy_users WHERE device_id = $device AND sid = $sid", ("$device", deviceId), ("$sid", sid))!.Value;
    }

    private static PolicyUserRow MapUser(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0, r.GetInt64(5) != 0);

    // ── Breaks Off Today (bedtime-extension, design D4) ──

    /// <summary>The stored day of Breaks Off Today of the user, or null.</summary>
    public static DateOnly? GetBreaksOffDate(DbSession db, long userId) =>
        db.QuerySingle("SELECT breaks_off_date FROM policy_users WHERE id = $id",
            r => r.IsDBNull(0) ? (DateOnly?)null : ParseDate(r.GetString(0)), ("$id", userId));

    /// <summary>Stores the day of Breaks Off Today, or clears it with null.</summary>
    public static void SetBreaksOffDate(DbSession db, long userId, DateOnly? date) =>
        db.Execute("UPDATE policy_users SET breaks_off_date = $date WHERE id = $id",
            ("$id", userId), ("$date", date is { } d ? Date(d) : null));

    // ── Limits and schedules ──

    public static PolicyLimit? GetLimit(DbSession db, long userId) => db.QuerySingle(
        "SELECT daily_minutes, schedule_start, schedule_end FROM limits WHERE user_id = $id",
        r => new PolicyLimit(r.GetInt32(0), r.GetString(1), r.GetString(2)), ("$id", userId));

    public static void SetLimit(DbSession db, long userId, PolicyLimit limit) => db.Execute(
        """
        INSERT INTO limits (user_id, daily_minutes, schedule_start, schedule_end) VALUES ($id, $minutes, $start, $end)
        ON CONFLICT (user_id) DO UPDATE SET daily_minutes = excluded.daily_minutes, schedule_start = excluded.schedule_start,
            schedule_end = excluded.schedule_end
        """,
        ("$id", userId), ("$minutes", limit.DailyMinutes), ("$start", limit.ScheduleStart), ("$end", limit.ScheduleEnd));

    public static List<PolicyScheduleDay> ScheduleDays(DbSession db, long userId) => db.Query(
        "SELECT day_of_week, daily_minutes, schedule_start, schedule_end FROM schedule_days WHERE user_id = $id ORDER BY day_of_week",
        r => new PolicyScheduleDay(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3)), ("$id", userId));

    public static void SetScheduleDay(DbSession db, long userId, PolicyScheduleDay day) => db.Execute(
        """
        INSERT INTO schedule_days (user_id, day_of_week, daily_minutes, schedule_start, schedule_end)
        VALUES ($id, $day, $minutes, $start, $end)
        ON CONFLICT (user_id, day_of_week) DO UPDATE SET daily_minutes = excluded.daily_minutes,
            schedule_start = excluded.schedule_start, schedule_end = excluded.schedule_end
        """,
        ("$id", userId), ("$day", day.DayOfWeek), ("$minutes", day.DailyMinutes), ("$start", day.ScheduleStart), ("$end", day.ScheduleEnd));

    public static void DeleteScheduleDay(DbSession db, long userId, int dayOfWeek) =>
        db.Execute("DELETE FROM schedule_days WHERE user_id = $id AND day_of_week = $day", ("$id", userId), ("$day", dayOfWeek));

    /// <summary>The schedule exceptions of the user from <paramref name="fromDate"/> on, ordered by date.</summary>
    public static List<ScheduleExceptionRow> ScheduleExceptions(DbSession db, long userId, DateOnly fromDate) => db.Query(
        """
        SELECT id, user_id, exception_date, daily_minutes, schedule_start, schedule_end FROM schedule_exceptions
        WHERE user_id = $id AND exception_date >= $from ORDER BY exception_date
        """,
        MapException, ("$id", userId), ("$from", Date(fromDate)));

    public static ScheduleExceptionRow? GetScheduleException(DbSession db, long id) => db.QuerySingle(
        "SELECT id, user_id, exception_date, daily_minutes, schedule_start, schedule_end FROM schedule_exceptions WHERE id = $id",
        MapException, ("$id", id));

    public static void UpsertScheduleException(DbSession db, long userId, PolicyScheduleException exception, DateTimeOffset nowUtc) => db.Execute(
        """
        INSERT INTO schedule_exceptions (user_id, exception_date, daily_minutes, schedule_start, schedule_end, created_at)
        VALUES ($id, $date, $minutes, $start, $end, $now)
        ON CONFLICT (user_id, exception_date) DO UPDATE SET daily_minutes = excluded.daily_minutes,
            schedule_start = excluded.schedule_start, schedule_end = excluded.schedule_end, created_at = excluded.created_at
        """,
        ("$id", userId), ("$date", Date(exception.Date)), ("$minutes", exception.DailyMinutes),
        ("$start", exception.ScheduleStart), ("$end", exception.ScheduleEnd), ("$now", DbSession.Time(nowUtc)));

    public static void DeleteScheduleException(DbSession db, long id) =>
        db.Execute("DELETE FROM schedule_exceptions WHERE id = $id", ("$id", id));

    private static ScheduleExceptionRow MapException(SqliteDataReader r) => new(r.GetInt64(0), r.GetInt64(1),
        ParseDate(r.GetString(2)), r.GetInt32(3), r.GetString(4), r.GetString(5));

    // ── Break Rules ──

    public static PolicyBreakRule? GetBreakRule(DbSession db, long userId) => db.QuerySingle(
        "SELECT enabled, use_minutes, break_minutes FROM break_rules WHERE user_id = $id",
        r => new PolicyBreakRule(r.GetInt64(0) != 0, r.GetInt32(1), r.GetInt32(2)), ("$id", userId));

    /// <summary>The stored Break Rule, or <see cref="BreakRule.Default"/> as the PC uses it for a user without a rule.</summary>
    public static PolicyBreakRule EffectiveBreakRule(DbSession db, long userId) =>
        GetBreakRule(db, userId) ?? new PolicyBreakRule(BreakRule.Default.Enabled, BreakRule.Default.UseMinutes, BreakRule.Default.BreakMinutes);

    public static void SetBreakRule(DbSession db, long userId, PolicyBreakRule rule, DateTimeOffset nowUtc) => db.Execute(
        """
        INSERT INTO break_rules (user_id, enabled, use_minutes, break_minutes, updated_at) VALUES ($id, $enabled, $use, $break, $now)
        ON CONFLICT (user_id) DO UPDATE SET enabled = excluded.enabled, use_minutes = excluded.use_minutes,
            break_minutes = excluded.break_minutes, updated_at = excluded.updated_at
        """,
        ("$id", userId), ("$enabled", rule.Enabled ? 1 : 0), ("$use", rule.UseMinutes), ("$break", rule.BreakMinutes),
        ("$now", DbSession.Time(nowUtc)));

    // ── App Categories (global) ──

    // ── Category Break Rules (category-breaks, design D12) ──

    /// <summary>The Category Break Rules of the user, ordered by the category (also an empty list).</summary>
    public static List<PolicyCategoryBreakRule> CategoryBreakRules(DbSession db, long userId) => db.Query(
        "SELECT category, enabled, use_minutes, break_minutes FROM category_break_rules WHERE user_id = $id ORDER BY category",
        r => new PolicyCategoryBreakRule(r.GetString(0), r.GetInt64(1) != 0, r.GetInt32(2), r.GetInt32(3)), ("$id", userId));

    /// <summary>Stores the rule of one category. The caller checked the category and the range.</summary>
    public static void SetCategoryBreakRule(DbSession db, long userId, AppCategory category, CategoryBreakRule rule) => db.Execute(
        """
        INSERT INTO category_break_rules (user_id, category, enabled, use_minutes, break_minutes) VALUES ($id, $category, $enabled, $use, $break)
        ON CONFLICT(user_id, category) DO UPDATE SET enabled = $enabled, use_minutes = $use, break_minutes = $break
        """,
        ("$id", userId), ("$category", category.ToString()), ("$enabled", rule.Enabled ? 1 : 0), ("$use", rule.UseMinutes),
        ("$break", rule.BreakMinutes));

    /// <summary>True if a user of the device has a Category Break Rule that is on.</summary>
    public static bool HasEnabledCategoryBreakRule(DbSession db, string deviceId) => (db.ScalarLong(
        """
        SELECT COUNT(*) FROM category_break_rules r JOIN policy_users u ON u.id = r.user_id
        WHERE u.device_id = $device AND r.enabled = 1 AND u.removed = 0
        """, ("$device", deviceId)) ?? 0) > 0;

    public static bool HasCategories(DbSession db) => (db.ScalarLong("SELECT COUNT(*) FROM app_categories") ?? 0) > 0;

    /// <summary>The limit of each App Category. A category without a row has no limit, as on the PC after an apply.</summary>
    public static Dictionary<AppCategory, DailyLimit> CategoryLimits(DbSession db)
    {
        var limits = AppCategories.All.ToDictionary(c => c, _ => DailyLimit.None);
        foreach (var (name, weekday, weekend) in db.Query(
                     "SELECT category, weekday_minutes, weekend_minutes FROM app_categories",
                     r => (r.GetString(0), r.IsDBNull(1) ? (int?)null : r.GetInt32(1), r.IsDBNull(2) ? (int?)null : r.GetInt32(2))))
        {
            if (AppCategories.TryParse(name, out var category))
                limits[category] = new DailyLimit(weekday, weekend);
        }
        return limits;
    }

    /// <summary>Stores the limit. A new row gets the default Category Mode: Browser is Blocked.</summary>
    public static void SetCategoryLimit(DbSession db, AppCategory category, DailyLimit limit) => db.Execute(
        """
        INSERT INTO app_categories (category, weekday_minutes, weekend_minutes, mode) VALUES ($category, $weekday, $weekend, $mode)
        ON CONFLICT (category) DO UPDATE SET weekday_minutes = excluded.weekday_minutes, weekend_minutes = excluded.weekend_minutes
        """,
        ("$category", category.ToString()), ("$weekday", limit.WeekdayMinutes), ("$weekend", limit.WeekendMinutes),
        ("$mode", CategoryModes.ToText(CategoryModes.Default(category))));

    /// <summary>The Category Mode of each App Category, for all devices. A category without a row has its default mode.</summary>
    public static Dictionary<AppCategory, CategoryMode> Modes(DbSession db)
    {
        var modes = AppCategories.All.ToDictionary(c => c, CategoryModes.Default);
        foreach (var (name, text) in db.Query("SELECT category, mode FROM app_categories", r => (r.GetString(0), r.GetString(1))))
        {
            if (AppCategories.TryParse(name, out var category) && CategoryModes.TryParse(text, out var mode))
                modes[category] = mode;
        }
        return modes;
    }

    /// <summary>Stores the Category Mode. The caller checked it with <see cref="CategoryModes.IsAllowed"/>.</summary>
    public static void SetMode(DbSession db, AppCategory category, CategoryMode mode) => db.Execute(
        """
        INSERT INTO app_categories (category, mode) VALUES ($category, $mode)
        ON CONFLICT (category) DO UPDATE SET mode = excluded.mode
        """,
        ("$category", category.ToString()), ("$mode", CategoryModes.ToText(mode)));

    // ── App Rules (global or device-scoped) ──

    private const string RuleColumns =
        "id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, exception, device_scope";

    public static AppRuleRow? GetRule(DbSession db, long id) =>
        db.QuerySingle($"SELECT {RuleColumns} FROM app_rules WHERE id = $id", MapRule, ("$id", id));

    /// <summary>The rules for all devices and the rules of this device (design D10), in the order of their ids.</summary>
    public static List<AppRuleRow> RulesForDevice(DbSession db, string deviceId) => db.Query(
        $"SELECT {RuleColumns} FROM app_rules WHERE device_scope IS NULL OR device_scope = $device ORDER BY id",
        MapRule, ("$device", deviceId));

    /// <summary>True if another rule with the same key (type, pattern without case, scope) exists.</summary>
    public static bool RuleKeyExists(DbSession db, string matchType, string pattern, string? deviceScope, long? exceptId) =>
        (db.ScalarLong(
            """
            SELECT COUNT(*) FROM app_rules WHERE match_type = $type AND pattern = $pattern COLLATE NOCASE
                AND IFNULL(device_scope, '') = IFNULL($scope, '') AND id <> IFNULL($except, -1)
            """,
            ("$type", matchType), ("$pattern", pattern), ("$scope", deviceScope), ("$except", exceptId)) ?? 0) > 0;

    public static long InsertRule(DbSession db, string matchType, string pattern, AppCategory category, DailyLimit? appLimit,
        bool isDefault, RuleException exception, string? deviceScope, DateTimeOffset nowUtc)
    {
        db.Execute(
            """
            INSERT INTO app_rules (match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, exception, device_scope)
            VALUES ($type, $pattern, $category, $weekday, $weekend, $default, $now, $exception, $scope)
            """,
            ("$type", matchType), ("$pattern", pattern), ("$category", category.ToString()),
            ("$weekday", appLimit?.WeekdayMinutes), ("$weekend", appLimit?.WeekendMinutes), ("$default", isDefault ? 1 : 0),
            ("$now", DbSession.Time(nowUtc)), ("$exception", RuleExceptions.ToText(exception)), ("$scope", deviceScope));
        return db.ScalarLong("SELECT last_insert_rowid()")!.Value;
    }

    public static void UpdateRule(DbSession db, long id, string matchType, string pattern, AppCategory category, DailyLimit? appLimit,
        RuleException exception) =>
        db.Execute(
            """
            UPDATE app_rules SET match_type = $type, pattern = $pattern, category = $category, weekday_minutes = $weekday,
                weekend_minutes = $weekend, exception = $exception WHERE id = $id
            """,
            ("$id", id), ("$type", matchType), ("$pattern", pattern), ("$category", category.ToString()),
            ("$weekday", appLimit?.WeekdayMinutes), ("$weekend", appLimit?.WeekendMinutes), ("$exception", RuleExceptions.ToText(exception)));

    public static void DeleteRule(DbSession db, long id) => db.Execute("DELETE FROM app_rules WHERE id = $id", ("$id", id));

    private static AppRuleRow MapRule(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetInt32(4), r.IsDBNull(5) ? null : r.GetInt32(5), r.GetInt64(6) != 0,
        RuleExceptions.TryParse(r.GetString(7), out var exception) ? exception : throw new InvalidDataException($"The Rule Exception '{r.GetString(7)}' is not known."),
        r.IsDBNull(8) ? null : r.GetString(8));

    /// <summary>The wire name of a match type ("file", "folder", "package").</summary>
    public static string MatchTypeName(RuleMatchType type) => type switch
    {
        RuleMatchType.File => "file",
        RuleMatchType.Folder => "folder",
        RuleMatchType.Package => "package",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    public static RuleMatchType? ParseMatchType(string? text) => text?.ToLowerInvariant() switch
    {
        "file" => RuleMatchType.File,
        "folder" => RuleMatchType.Folder,
        "package" => RuleMatchType.Package,
        _ => null,
    };

    // ── Settings (global, allowlist only) ──

    public static SortedDictionary<string, string> Settings(DbSession db)
    {
        var settings = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in db.Query("SELECT key, value FROM settings", r => (r.GetString(0), r.GetString(1))))
        {
            if (PolicySettings.IsAllowed(key))
                settings[key] = value;
        }
        // remove-indonesian-texts: a server never gives "id" or an earlier Indonesian default text to a PC or the page.
        return RetiredPreset.NormalizeSettings(settings);
    }

    public static bool HasSettings(DbSession db) => (db.ScalarLong("SELECT COUNT(*) FROM settings") ?? 0) > 0;

    /// <summary>Saves an allowlisted key. Another key is a bug of the caller: the settings go into each revision.</summary>
    public static void SetSetting(DbSession db, string key, string value)
    {
        if (!PolicySettings.IsAllowed(key))
            throw new ArgumentException($"The key '{key}' is not in the settings allowlist.", nameof(key));
        db.Execute("INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
            ("$key", key), ("$value", value));
    }

    // ── Bonus Grants ──

    public static void InsertGrant(DbSession db, string grantId, string deviceId, long userId, DateOnly date, int minutes, DateTimeOffset nowUtc) =>
        db.Execute(
            """
            INSERT INTO bonus_grants (grant_id, device_id, user_id, date, minutes, created_at_utc)
            VALUES ($id, $device, $user, $date, $minutes, $now)
            """,
            ("$id", grantId), ("$device", deviceId), ("$user", userId), ("$date", Date(date)), ("$minutes", minutes),
            ("$now", DbSession.Time(nowUtc)));

    /// <summary>The Bonus Grants of the device for the days from <paramref name="fromDate"/> to <paramref name="toDate"/>.</summary>
    public static List<BonusGrantRow> Grants(DbSession db, string deviceId, DateOnly fromDate, DateOnly toDate) => db.Query(
        """
        SELECT g.grant_id, g.device_id, g.user_id, u.sid, g.date, g.minutes FROM bonus_grants g
        JOIN policy_users u ON u.id = g.user_id
        WHERE g.device_id = $device AND g.date >= $from AND g.date <= $to ORDER BY g.date, g.grant_id
        """,
        r => new BonusGrantRow(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3), ParseDate(r.GetString(4)), r.GetInt32(5)),
        ("$device", deviceId), ("$from", Date(fromDate)), ("$to", Date(toDate)));

    public static string Date(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, DateFormat, CultureInfo.InvariantCulture);
}
