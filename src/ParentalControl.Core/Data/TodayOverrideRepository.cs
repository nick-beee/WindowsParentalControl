using System.Globalization;
using Microsoft.Data.Sqlite;

namespace ParentalControl.Core.Data;

/// <summary>
/// The day of Breaks Off Today of each user (table <c>today_overrides</c>, change <c>bedtime-extension</c>, design D4).
/// Only a date equal to today of the Control Time Zone turns the Breaks off.
/// </summary>
public static class TodayOverrideRepository
{
    /// <summary>The stored day off of the user, or null.</summary>
    public static DateOnly? GetBreaksOffDate(int userId)
    {
        using var connection = DatabaseManager.CreateConnection();
        return GetBreaksOffDate(connection, userId);
    }

    public static DateOnly? GetBreaksOffDate(SqliteConnection connection, int userId)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT breaks_off_date FROM today_overrides WHERE user_id = @user";
        cmd.Parameters.AddWithValue("@user", userId);
        return cmd.ExecuteScalar() is string text
               && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    /// <summary>True if the user has Breaks Off Today on <paramref name="today"/>.</summary>
    public static bool IsBreaksOff(int userId, DateOnly today) => GetBreaksOffDate(userId) == today;

    /// <summary>Stores the day off of the user; null clears it.</summary>
    public static void SetBreaksOffDate(int userId, DateOnly? date)
    {
        using var connection = DatabaseManager.CreateConnection();
        SetBreaksOffDate(connection, null, userId, date);
    }

    public static void SetBreaksOffDate(SqliteConnection connection, SqliteTransaction? transaction, int userId, DateOnly? date)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO today_overrides (user_id, breaks_off_date) VALUES (@user, @date)
            ON CONFLICT(user_id) DO UPDATE SET breaks_off_date = @date
            """;
        cmd.Parameters.AddWithValue("@user", userId);
        cmd.Parameters.AddWithValue("@date", date is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
