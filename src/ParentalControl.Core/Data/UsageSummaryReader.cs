using System.Globalization;
using Microsoft.Data.Sqlite;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.Data;

/// <summary>
/// Reads the day summaries of the usage upload (central-policy-server, design D14) from the local tables: one
/// <see cref="UsageDay"/> for each Restricted User and day, with <c>usage</c>, <c>category_usage</c>,
/// <c>app_activity_named</c> (the exe name, the App Name and the path; app-identity, design D5), <c>blocked_starts</c> and
/// <c>grace_requests</c>. It never reads <c>screen_captures</c>, the files of <c>captures/</c>, a window title
/// (<c>app_usage_named</c> and <c>app_usage</c>) or the free text of the Grace Requests (<c>reason</c>, <c>decline_reason</c>).
/// </summary>
public static class UsageSummaryReader
{
    private const string RestrictedUsers = "SELECT id FROM users WHERE is_restricted = 1";

    /// <summary>The first day with usage data of a Restricted User, or null if there is none.</summary>
    public static DateOnly? FirstDayWithData()
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT MIN(date) FROM (
                SELECT date FROM usage WHERE user_id IN ({RestrictedUsers})
                UNION ALL SELECT date FROM category_usage WHERE user_id IN ({RestrictedUsers})
                UNION ALL SELECT date FROM app_activity_named WHERE user_id IN ({RestrictedUsers})
                UNION ALL SELECT date FROM blocked_starts WHERE user_id IN ({RestrictedUsers})
                UNION ALL SELECT date FROM grace_requests WHERE user_id IN ({RestrictedUsers})
            )
            """;
        return cmd.ExecuteScalar() is string text && TryParseDate(text, out var date) ? date : null;
    }

    /// <summary>One summary for each Restricted User and each day of <paramref name="days"/>, also for a day without data.</summary>
    public static IReadOnlyList<UsageDay> Read(IEnumerable<DateOnly> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        var dayList = days.ToList();
        using var connection = DatabaseManager.CreateConnection();
        var users = new List<(int Id, string Sid)>();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id, sid FROM users WHERE is_restricted = 1 ORDER BY sid";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                users.Add((reader.GetInt32(0), reader.GetString(1)));
        }

        var result = new List<UsageDay>();
        foreach (var (id, sid) in users)
        {
            foreach (var day in dayList)
            {
                var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var (minutes, bonus) = ReadUsage(connection, id, date);
                result.Add(new UsageDay(sid, day, minutes, bonus, ReadCategoryUsage(connection, id, date),
                    ReadAppActivity(connection, id, date), ReadBlockedStarts(connection, id, date, day),
                    ReadGraceRequests(connection, id, date, day)));
            }
        }
        return result;
    }

    private static (int Minutes, int Bonus) ReadUsage(SqliteConnection connection, int userId, string date)
    {
        using var cmd = Command(connection, "SELECT minutes_used, bonus_minutes FROM usage WHERE user_id = @u AND date = @d", userId, date);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? (reader.GetInt32(0), reader.GetInt32(1)) : (0, 0);
    }

    private static SortedDictionary<string, int> ReadCategoryUsage(SqliteConnection connection, int userId, string date)
    {
        var map = new SortedDictionary<string, int>(StringComparer.Ordinal);
        using var cmd = Command(connection, "SELECT category, minutes FROM category_usage WHERE user_id = @u AND date = @d", userId, date);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            map[reader.GetString(0)] = map.GetValueOrDefault(reader.GetString(0)) + reader.GetInt32(1);
        return map;
    }

    private static List<AppActivityHour> ReadAppActivity(SqliteConnection connection, int userId, string date)
    {
        var list = new List<AppActivityHour>();
        // Never the window title: the table has none, and the upload must not carry one (spec server-mode).
        using var cmd = Command(connection, """
            SELECT process_name, hour, minutes, app_name, exe_path FROM app_activity_named
            WHERE user_id = @u AND date = @d ORDER BY hour, process_name, app_name
            """, userId, date);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            // A path over the limit of the server goes up as null: one long path must not refuse the whole batch.
            list.Add(AppActivityHour.ForUpload(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2),
                reader.GetString(3), reader.GetString(4)));
        return list;
    }

    private static List<BlockedStartSummary> ReadBlockedStarts(SqliteConnection connection, int userId, string date, DateOnly day)
    {
        var list = new List<BlockedStartSummary>();
        using var cmd = Command(connection, """
            SELECT file_name, exe_path, closed_count, suspended_count, first_at, last_at
            FROM blocked_starts WHERE user_id = @u AND date = @d ORDER BY first_at, file_name
            """, userId, date);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var first = ParseStoredTime(reader.GetString(4)) ?? StartOf(day);
            var last = ParseStoredTime(reader.GetString(5)) ?? first;
            list.Add(BlockedStartSummary.ForUpload(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3), first, last));
        }
        return list;
    }

    private static List<GraceRequestSummary> ReadGraceRequests(SqliteConnection connection, int userId, string date, DateOnly day)
    {
        var list = new List<GraceRequestSummary>();
        // Not reason and not decline_reason: the free text of the child and of the parent stays on the PC.
        using var cmd = Command(connection, """
            SELECT id, request_type, status, requested_minutes, target_date, requested_start, requested_end, created_at, resolved_at
            FROM grace_requests WHERE user_id = @u AND date = @d ORDER BY id
            """, userId, date);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            DateOnly? target = !reader.IsDBNull(4) && TryParseDate(reader.GetString(4), out var parsed) ? parsed : null;
            list.Add(new GraceRequestSummary(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                target,
                reader.IsDBNull(5) ? null : PolicyContentReader.NormalizeTime(reader.GetString(5)),
                reader.IsDBNull(6) ? null : PolicyContentReader.NormalizeTime(reader.GetString(6)),
                ParseStoredTime(reader.GetString(7)) ?? StartOf(day),
                reader.IsDBNull(8) ? null : ParseStoredTime(reader.GetString(8))));
        }
        return list;
    }

    /// <summary>
    /// A stored point in time: the "o" form with an offset (local <c>DateTime.Now</c>) or with Z (UTC). A value without an
    /// offset is local time of the PC. A value that does not parse gives null, so one bad row does not stop the upload.
    /// </summary>
    public static DateTimeOffset? ParseStoredTime(string? stored) =>
        !string.IsNullOrWhiteSpace(stored)
        && DateTimeOffset.TryParse(stored, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value)
            ? value
            : null;

    private static DateTimeOffset StartOf(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static bool TryParseDate(string stored, out DateOnly date) =>
        DateOnly.TryParseExact(stored, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static SqliteCommand Command(SqliteConnection connection, string sql, int userId, string date)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@u", userId);
        cmd.Parameters.AddWithValue("@d", date);
        return cmd;
    }
}
