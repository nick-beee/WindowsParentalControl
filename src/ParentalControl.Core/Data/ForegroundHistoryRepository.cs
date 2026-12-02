using System.Globalization;

namespace ParentalControl.Core.Data;

/// <summary>
/// The stored Foreground Window exes of each Restricted User and day (table <c>foreground_history</c>), so that the
/// suspend candidates survive a service restart (#133). The service keeps only the rows of the current day.
/// </summary>
public static class ForegroundHistoryRepository
{
    private static string DateToDb(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Stores one canonical exe path. A path that is stored already changes nothing.</summary>
    public static void Add(int userId, DateOnly date, string exePath)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO foreground_history (user_id, date, exe_path) VALUES (@user, @date, @path)
            ON CONFLICT (user_id, date, exe_path) DO NOTHING
            """;
        cmd.Parameters.AddWithValue("@user", userId);
        cmd.Parameters.AddWithValue("@date", DateToDb(date));
        cmd.Parameters.AddWithValue("@path", exePath);
        cmd.ExecuteNonQuery();
    }

    /// <summary>The stored exe paths of the day, per user.</summary>
    public static Dictionary<int, List<string>> GetDay(DateOnly date)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT user_id, exe_path FROM foreground_history WHERE date = @date";
        cmd.Parameters.AddWithValue("@date", DateToDb(date));

        var byUser = new Dictionary<int, List<string>>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var userId = reader.GetInt32(0);
            if (!byUser.TryGetValue(userId, out var paths))
                byUser[userId] = paths = [];
            paths.Add(reader.GetString(1));
        }
        return byUser;
    }

    /// <summary>Deletes the rows of each day before <paramref name="date"/>. A later day stays: the probe can store it
    /// before the first enforcer tick of that day, or a change of the Control Time Zone can move the day back.</summary>
    public static int DeleteOlderDays(DateOnly date)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM foreground_history WHERE date < @date";
        cmd.Parameters.AddWithValue("@date", DateToDb(date));
        return cmd.ExecuteNonQuery();
    }
}
