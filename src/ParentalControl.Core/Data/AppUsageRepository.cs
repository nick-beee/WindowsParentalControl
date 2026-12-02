using Microsoft.Data.Sqlite;
using ParentalControl.Core.Models;

namespace ParentalControl.Core.Data;

/// <summary>
/// The App Usage and the App Activity of the Restricted Users (app-identity, design D1 and D3): one row per exe name and
/// App Name, in the tables <c>app_usage_named</c> (per day) and <c>app_activity_named</c> (per hour). The old tables
/// <c>app_usage</c> and <c>app_activity_hourly</c> are only cleaned up here, for a downgrade.
/// </summary>
public static class AppUsageRepository
{
    private sealed class ActivityAccumulator
    {
        public int Seconds;
        public DateOnly LastDate;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int UserId, string ProcessName, string AppName), ActivityAccumulator> _accumulators = new();

    public static void ResetAccumulators()
    {
        _accumulators.Clear();
    }

    /// <summary>
    /// Adds counted seconds of one exe and App Name. Each full minute goes to the database. The App Name is
    /// <c>""</c> if the exe has none; the exe path is the canonical full path.
    /// </summary>
    public static void AddSeconds(int userId, DateOnly date, string processName, string appName, string exePath, string windowTitle,
        int seconds, int hour = -1)
    {
        if (string.IsNullOrWhiteSpace(processName) || seconds <= 0) return;
        appName ??= "";

        var key = (userId, processName.ToLowerInvariant(), appName);
        var acc = _accumulators.GetOrAdd(key, _ => new ActivityAccumulator());
        int minutesToAdd = 0;
        lock (acc)
        {
            if (acc.LastDate != date)
            {
                acc.LastDate = date;
                acc.Seconds = 0;
            }

            acc.Seconds += seconds;
            if (acc.Seconds >= 60)
            {
                minutesToAdd = acc.Seconds / 60;
                acc.Seconds %= 60;
            }
        }

        if (minutesToAdd > 0)
        {
            AddMinutes(userId, date, processName, appName, exePath, windowTitle, minutesToAdd, hour);
        }
    }

    public static void AddMinutes(int userId, DateOnly date, string processName, string appName, string exePath, string windowTitle,
        int minutes, int hour = -1)
    {
        if (string.IsNullOrWhiteSpace(processName) || minutes <= 0) return;
        // The hour bucket of the Control Time Zone, the same clock as the date (control-clock D2).
        if (hour < 0 || hour > 23) hour = ControlTime.Current.TimeOfDay.Hour;

        using var connection = DatabaseManager.CreateConnection();
        using var transaction = connection.BeginTransaction();

        // The last path wins, but an empty path never replaces a known one.
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT INTO app_usage_named (user_id, date, process_name, app_name, exe_path, window_title, minutes)
                VALUES (@userId, @date, @process, @app, @path, @title, @minutes)
                ON CONFLICT(user_id, date, process_name, app_name) DO UPDATE SET
                    minutes = minutes + @minutes,
                    exe_path = CASE WHEN @path <> '' THEN @path ELSE exe_path END,
                    window_title = @title
                """;
            cmd.Parameters.AddWithValue("@userId", userId);
            cmd.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("@process", processName);
            cmd.Parameters.AddWithValue("@app", appName ?? string.Empty);
            cmd.Parameters.AddWithValue("@path", exePath ?? string.Empty);
            cmd.Parameters.AddWithValue("@title", windowTitle ?? string.Empty);
            cmd.Parameters.AddWithValue("@minutes", minutes);
            cmd.ExecuteNonQuery();
        }

        using (var hourlyCmd = connection.CreateCommand())
        {
            hourlyCmd.Transaction = transaction;
            hourlyCmd.CommandText = """
                INSERT INTO app_activity_named (user_id, date, hour, process_name, app_name, exe_path, minutes)
                VALUES (@userId, @date, @hour, @process, @app, @path, @minutes)
                ON CONFLICT(user_id, date, hour, process_name, app_name) DO UPDATE SET
                    minutes = minutes + @minutes,
                    exe_path = CASE WHEN @path <> '' THEN @path ELSE exe_path END
                """;
            hourlyCmd.Parameters.AddWithValue("@userId", userId);
            hourlyCmd.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd"));
            hourlyCmd.Parameters.AddWithValue("@hour", hour);
            hourlyCmd.Parameters.AddWithValue("@process", processName);
            hourlyCmd.Parameters.AddWithValue("@app", appName ?? string.Empty);
            hourlyCmd.Parameters.AddWithValue("@path", exePath ?? string.Empty);
            hourlyCmd.Parameters.AddWithValue("@minutes", minutes);
            hourlyCmd.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    /// <summary>The App Usage rows of one user and day, the largest first.</summary>
    public static List<AppUsageRecord> GetForUserAndDate(int userId, DateOnly date)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, user_id, date, process_name, app_name, exe_path, window_title, minutes
            FROM app_usage_named
            WHERE user_id = @userId AND date = @date
            ORDER BY minutes DESC
            """;
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@date", date.ToString("yyyy-MM-dd"));

        var list = new List<AppUsageRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new AppUsageRecord
            {
                Id = reader.GetInt32(0),
                UserId = reader.GetInt32(1),
                Date = DateOnly.Parse(reader.GetString(2)),
                ProcessName = reader.GetString(3),
                AppName = reader.GetString(4),
                ExePath = reader.GetString(5),
                WindowTitle = reader.GetString(6),
                Minutes = reader.GetInt32(7)
            });
        }
        return list;
    }

    /// <summary>
    /// The App Usage of a date range, one row per user, exe name (ignoring case) and App Name, the largest first. Each
    /// row has the last non-empty exe path and window title of the range.
    /// </summary>
    public static List<AppUsageRecord> GetUsageForRange(int? userId, DateOnly from, DateOnly to)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();

        // The latest non-empty value of a column in the same group and range.
        static string Last(string column) => $"""
            (SELECT b.{column} FROM app_usage_named b
             WHERE b.user_id = a.user_id AND b.process_name = a.process_name AND b.app_name = a.app_name
               AND b.date >= @from AND b.date <= @to AND b.{column} <> ''
             ORDER BY b.date DESC, b.id DESC LIMIT 1)
            """;
        cmd.CommandText = $"""
            SELECT a.user_id, a.process_name, a.app_name, {Last("exe_path")}, {Last("window_title")}, SUM(a.minutes) AS total_minutes
            FROM app_usage_named a
            WHERE a.date >= @from AND a.date <= @to {(userId.HasValue ? "AND a.user_id = @userId" : "")}
            GROUP BY a.user_id, a.process_name, a.app_name
            ORDER BY total_minutes DESC
            """;
        if (userId.HasValue)
            cmd.Parameters.AddWithValue("@userId", userId.Value);
        cmd.Parameters.AddWithValue("@from", from.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("@to", to.ToString("yyyy-MM-dd"));

        var list = new List<AppUsageRecord>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new AppUsageRecord
            {
                UserId = reader.GetInt32(0),
                ProcessName = reader.GetString(1),
                AppName = reader.GetString(2),
                ExePath = reader.IsDBNull(3) ? "" : reader.GetString(3),
                WindowTitle = reader.IsDBNull(4) ? "" : reader.GetString(4),
                Minutes = Convert.ToInt32(reader.GetInt64(5)),
                Date = to
            });
        }
        return list;
    }

    public static int[] GetHourlyDistribution(int? userId, DateOnly from, DateOnly to)
    {
        var distribution = new int[24];
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();

        if (userId.HasValue)
        {
            cmd.CommandText = """
                SELECT hour, SUM(minutes)
                FROM app_activity_named
                WHERE user_id = @userId AND date >= @from AND date <= @to
                GROUP BY hour
                """;
            cmd.Parameters.AddWithValue("@userId", userId.Value);
        }
        else
        {
            cmd.CommandText = """
                SELECT hour, SUM(minutes)
                FROM app_activity_named
                WHERE date >= @from AND date <= @to
                GROUP BY hour
                """;
        }

        cmd.Parameters.AddWithValue("@from", from.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("@to", to.ToString("yyyy-MM-dd"));

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var h = reader.GetInt32(0);
            var m = Convert.ToInt32(reader.GetInt64(1));
            if (h >= 0 && h < 24)
            {
                var maxForSlot = Math.Max(60, (to.DayNumber - from.DayNumber + 1) * 60);
                distribution[h] = Math.Clamp(m, 0, maxForSlot);
            }
        }
        return distribution;
    }

    /// <summary>
    /// Deletes the App Usage and the App Activity before <paramref name="cutoff"/>, in the new tables and in the old
    /// tables of the versions before app-identity. Returns the deleted rows of <c>app_usage_named</c> and <c>app_usage</c>.
    /// </summary>
    public static int DeleteOlderThan(DateOnly cutoff)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var transaction = connection.BeginTransaction();

        var count = 0;
        foreach (var (table, counted) in new[]
                 {
                     ("app_usage_named", true), ("app_usage", true), ("app_activity_named", false), ("app_activity_hourly", false),
                 })
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = $"DELETE FROM {table} WHERE date < @cutoff";
            cmd.Parameters.AddWithValue("@cutoff", cutoff.ToString("yyyy-MM-dd"));
            var deleted = cmd.ExecuteNonQuery();
            if (counted) count += deleted;
        }

        transaction.Commit();
        return count;
    }
}
