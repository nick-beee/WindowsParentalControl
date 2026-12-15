using System.Globalization;
using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.Data;

/// <summary>
/// Reads the current policy of the PC from the local tables as a <see cref="PolicyContent"/> (central-policy-server,
/// design D7 step 3, spec "The first policy comes from the PC"). It is the inverse of the mapping of
/// <see cref="PolicyRevisionStore.Apply"/>: an apply of the content that this reader gives leaves the policy tables with
/// the same policy. The Pairing sends it in <see cref="PairRequest.Policy"/>.
/// <para>
/// The order of each list is fixed (users by SID, day schedules by weekday, exceptions by date, the App Categories in
/// the order of <see cref="AppCategories.All"/>, App Rules by match type and pattern, settings by key), so two reads of
/// the same tables give the same JSON bytes. The content has no Bonus Grants: those come only from the server.
/// </para>
/// </summary>
public static class PolicyContentReader
{
    /// <summary>Reads the policy. <paramref name="today"/> is the first day of the schedule exceptions (design D8).</summary>
    public static PolicyContent Read(DateOnly today)
    {
        using var connection = DatabaseManager.CreateConnection();
        var users = new List<PolicyUser>();
        foreach (var (id, sid, name, restricted) in ReadUsers(connection))
        {
            users.Add(new PolicyUser(sid, name, restricted, ReadLimit(connection, id), ReadDays(connection, id),
                ReadExceptions(connection, id, today), ReadBreakRule(connection, id),
                // category-breaks: the stored Category Break Rules, also as an empty list (ADR 0017, decision 6).
                CategoryBreakRules: CategoryBreakRepository.GetRules(connection, id)
                    .OrderBy(e => e.Key)
                    .Select(e => new PolicyCategoryBreakRule(e.Key.ToString(), e.Value.Enabled, e.Value.UseMinutes, e.Value.BreakMinutes))
                    .ToList(),
                // bedtime-extension: the day off of today only; an older day has no effect, so it is not sent.
                BreaksOffDate: TodayOverrideRepository.GetBreaksOffDate(connection, id) is { } off && off >= today ? off : null));
        }

        // The limit of each App Category as the enforcement reads it: a category without a row has no limit. The apply
        // writes a row for each category, so the round trip gives the same limits. The policy is in the full shape: with the
        // Category Modes, the Rule Exceptions and Browser (category-allow-deny, design D15).
        var limits = CategoryRepository.GetLimits(connection, null);
        var modes = CategoryRepository.GetModes(connection, null);
        var categories = AppCategories.All
            .Select(c => new PolicyAppCategory(c.ToString(), limits[c].WeekdayMinutes, limits[c].WeekendMinutes, CategoryModes.ToText(modes[c])))
            .ToList();

        return new PolicyContent(users, categories, ReadAppRules(connection, modes), ReadSettings(connection), []);
    }

    private static List<(int Id, string Sid, string Name, bool Restricted)> ReadUsers(SqliteConnection connection)
    {
        var list = new List<(int, string, string, bool)>();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT id, sid, username, is_restricted FROM users";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            list.Add((reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3) != 0));
        return list.OrderBy(u => u.Item2, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static PolicyLimit? ReadLimit(SqliteConnection connection, int userId)
    {
        using var cmd = Command(connection, "SELECT daily_minutes, schedule_start, schedule_end FROM limits WHERE user_id = @u", userId);
        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? new PolicyLimit(reader.GetInt32(0), NormalizeTime(reader.GetString(1)), NormalizeTime(reader.GetString(2)))
            : null;
    }

    private static List<PolicyScheduleDay> ReadDays(SqliteConnection connection, int userId)
    {
        var list = new List<PolicyScheduleDay>();
        using var cmd = Command(connection,
            "SELECT day_of_week, daily_minutes, schedule_start, schedule_end FROM schedule_days WHERE user_id = @u ORDER BY day_of_week, id", userId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new PolicyScheduleDay(reader.GetInt32(0), reader.GetInt32(1), NormalizeTime(reader.GetString(2)),
                NormalizeTime(reader.GetString(3))));
        }
        return list;
    }

    private static List<PolicyScheduleException> ReadExceptions(SqliteConnection connection, int userId, DateOnly today)
    {
        var list = new List<PolicyScheduleException>();
        using var cmd = Command(connection,
            "SELECT exception_date, daily_minutes, schedule_start, schedule_end FROM schedule_exceptions WHERE user_id = @u", userId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            // An exception before today has no effect on the limits, and the revision has only the exceptions from today on.
            if (!TryParseDate(reader.GetString(0), out var date) || date < today)
                continue;
            list.Add(new PolicyScheduleException(date, reader.GetInt32(1), NormalizeTime(reader.GetString(2)), NormalizeTime(reader.GetString(3))));
        }
        return list.OrderBy(e => e.Date).ToList();
    }

    private static PolicyBreakRule? ReadBreakRule(SqliteConnection connection, int userId)
    {
        using var cmd = Command(connection, "SELECT enabled, use_minutes, break_minutes FROM break_rules WHERE user_id = @u", userId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new PolicyBreakRule(reader.GetInt32(0) != 0, reader.GetInt32(1), reader.GetInt32(2)) : null;
    }

    private static List<PolicyAppRule> ReadAppRules(SqliteConnection connection, IReadOnlyDictionary<AppCategory, CategoryMode> modes) =>
        AppRuleRepository.ReadRows(connection, null)
            .Select(r => new PolicyAppRule(AppRuleRepository.ToDb(r.Rule.MatchType), r.Rule.Pattern, r.Rule.Category.ToString(),
                r.Rule.AppLimit?.WeekdayMinutes, r.Rule.AppLimit?.WeekendMinutes, r.IsDefault,
                LegacyShape.OfRule(r.Rule, modes, CategoryRepository.LocalProtectedPrograms()).IsBlocked, RuleExceptions.ToText(r.Rule.Exception)))
            .OrderBy(r => r.MatchType, StringComparer.Ordinal)
            .ThenBy(r => r.Pattern, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Pattern, StringComparer.Ordinal)
            .ToList();

    /// <summary>Only the allowlisted keys that have a row (design D8): never a secret, a local setting or an internal flag.</summary>
    private static SortedDictionary<string, string> ReadSettings(SqliteConnection connection)
    {
        var settings = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM app_settings";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var key = reader.GetString(0);
            if (PolicySettings.IsAllowed(key))
                settings[key] = reader.GetString(1);
        }
        return settings;
    }

    /// <summary>
    /// The stored form "HH:mm" of a time of day. Older rows were written with the time separator of the culture of the
    /// PC, so the reader parses them and writes them again in the invariant form that the revision check expects.
    /// </summary>
    internal static string NormalizeTime(string stored)
    {
        if (PolicyContentValidator.IsTimeOfDay(stored))
            return stored;
        if (TimeOnly.TryParse(stored, CultureInfo.InvariantCulture, out var time) || TimeOnly.TryParse(stored, CultureInfo.CurrentCulture, out time))
            return time.ToString("HH:mm", CultureInfo.InvariantCulture);
        return stored; // the check before the send refuses it
    }

    private static bool TryParseDate(string stored, out DateOnly date) =>
        DateOnly.TryParseExact(stored, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        || DateOnly.TryParse(stored, CultureInfo.InvariantCulture, out date);

    private static SqliteCommand Command(SqliteConnection connection, string sql, int userId)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@u", userId);
        return cmd;
    }
}
