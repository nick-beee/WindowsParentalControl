using System.Globalization;
using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Core.Data;

/// <summary>
/// The Category Break Rules (table <c>category_break_rules</c>) and the Category Break states (table
/// <c>category_break_state</c>) of each Restricted User and App Category (change <c>category-breaks</c>, design D12).
/// A category without a rule row has no Category Break. A category without a state row has
/// <see cref="CategoryBreakState.Empty"/>. The category is stored by its enum name. All times are UTC in ISO 8601.
/// </summary>
public static class CategoryBreakRepository
{
    private static string? ToDb(DateTime? utc) =>
        utc is { } value ? DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture) : null;

    private static DateTime? FromDb(object value) =>
        value is string text && !string.IsNullOrEmpty(text)
            ? DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime()
            : null;

    /// <summary>The stored rules of the user by category. A row with an unknown category or System is left out.</summary>
    public static Dictionary<AppCategory, CategoryBreakRule> GetRules(int userId)
    {
        using var connection = DatabaseManager.CreateConnection();
        return GetRules(connection, userId);
    }

    internal static Dictionary<AppCategory, CategoryBreakRule> GetRules(SqliteConnection connection, int userId)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT category, enabled, use_minutes, break_minutes FROM category_break_rules WHERE user_id = @user";
        cmd.Parameters.AddWithValue("@user", userId);
        using var reader = cmd.ExecuteReader();
        var rules = new Dictionary<AppCategory, CategoryBreakRule>();
        while (reader.Read())
        {
            if (!AppCategories.TryParse(reader.GetString(0), out var category) || !CategoryBreakRule.IsAllowedCategory(category))
                continue;
            rules[category] = new CategoryBreakRule(reader.GetInt32(1) != 0, reader.GetInt32(2), reader.GetInt32(3));
        }
        return rules;
    }

    /// <summary>The stored rule of one category, or null without a row.</summary>
    public static CategoryBreakRule? GetRule(int userId, AppCategory category) =>
        GetRules(userId).TryGetValue(category, out var rule) ? rule : null;

    /// <summary>Stores the rule. The caller checks the category and the range (<see cref="CategoryBreakRule.Error"/>).</summary>
    public static void SetRule(int userId, AppCategory category, CategoryBreakRule rule)
    {
        if (CategoryBreakRule.Error(category, rule.UseMinutes, rule.BreakMinutes) is { } error)
            throw new ArgumentException(error, nameof(rule));
        using var connection = DatabaseManager.CreateConnection();
        InsertRule(connection, null, userId, category, rule, DateTime.UtcNow);
    }

    /// <summary>Removes the rule of one category. The category then has no Category Break.</summary>
    public static void DeleteRule(int userId, AppCategory category)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM category_break_rules WHERE user_id = @user AND category = @category";
        cmd.Parameters.AddWithValue("@user", userId);
        cmd.Parameters.AddWithValue("@category", category.ToString());
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Replaces the rules of the user in a transaction of the caller (the apply of a Policy Revision, design D12). The
    /// caller checked each rule (<see cref="ParentalControl.Domain.PolicySync.PolicyContentValidator"/>).
    /// </summary>
    internal static void ReplaceRules(SqliteConnection connection, SqliteTransaction? transaction, int userId,
        IEnumerable<(AppCategory Category, CategoryBreakRule Rule)> rules, DateTime nowUtc)
    {
        using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM category_break_rules WHERE user_id = @user";
            delete.Parameters.AddWithValue("@user", userId);
            delete.ExecuteNonQuery();
        }
        foreach (var (category, rule) in rules)
            InsertRule(connection, transaction, userId, category, rule, nowUtc);
    }

    private static void InsertRule(SqliteConnection connection, SqliteTransaction? transaction, int userId, AppCategory category,
        CategoryBreakRule rule, DateTime nowUtc)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO category_break_rules (user_id, category, enabled, use_minutes, break_minutes, updated_at)
            VALUES (@user, @category, @enabled, @use, @break, @now)
            ON CONFLICT(user_id, category) DO UPDATE SET
                enabled = @enabled, use_minutes = @use, break_minutes = @break, updated_at = @now
            """;
        cmd.Parameters.AddWithValue("@user", userId);
        cmd.Parameters.AddWithValue("@category", category.ToString());
        cmd.Parameters.AddWithValue("@enabled", rule.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@use", rule.UseMinutes);
        cmd.Parameters.AddWithValue("@break", rule.BreakMinutes);
        cmd.Parameters.AddWithValue("@now", nowUtc.ToString("o", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    /// <summary>The stored state, or the empty state without a row.</summary>
    public static CategoryBreakState GetState(int userId, AppCategory category) =>
        GetStates(userId).TryGetValue(category, out var state) ? state : CategoryBreakState.Empty;

    /// <summary>The stored states of the user by category. A row with an unknown category is left out.</summary>
    public static Dictionary<AppCategory, CategoryBreakState> GetStates(int userId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT category, play_minutes, last_play_utc, break_started_utc, break_ends_utc, suspended_any, warned_5, warned_1,
                planned_play_minutes, plan_basis, bonus_day, bonus_seen_minutes, cycle_bonus_minutes
            FROM category_break_state WHERE user_id = @user
            """;
        cmd.Parameters.AddWithValue("@user", userId);
        using var reader = cmd.ExecuteReader();
        var states = new Dictionary<AppCategory, CategoryBreakState>();
        while (reader.Read())
        {
            if (!AppCategories.TryParse(reader.GetString(0), out var category))
                continue;
            states[category] = new CategoryBreakState(
                reader.GetInt32(1),
                FromDb(reader.GetValue(2)),
                FromDb(reader.GetValue(3)),
                FromDb(reader.GetValue(4)),
                reader.GetInt32(5) != 0,
                reader.GetInt32(6) != 0,
                reader.GetInt32(7) != 0,
                reader.IsDBNull(8) ? null : reader.GetInt32(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.IsDBNull(11) ? 0 : reader.GetInt32(11),
                reader.IsDBNull(12) ? 0 : reader.GetInt32(12));
        }
        return states;
    }

    public static void SaveState(int userId, AppCategory category, CategoryBreakState state)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO category_break_state
                (user_id, category, play_minutes, last_play_utc, break_started_utc, break_ends_utc, suspended_any, warned_5, warned_1,
                 planned_play_minutes, plan_basis, bonus_day, bonus_seen_minutes, cycle_bonus_minutes)
            VALUES (@user, @category, @play, @last, @start, @end, @any, @w5, @w1, @planned, @basis, @bonusDay, @bonusSeen, @cycleBonus)
            ON CONFLICT(user_id, category) DO UPDATE SET
                play_minutes = @play, last_play_utc = @last, break_started_utc = @start, break_ends_utc = @end,
                suspended_any = @any, warned_5 = @w5, warned_1 = @w1, planned_play_minutes = @planned, plan_basis = @basis,
                bonus_day = @bonusDay, bonus_seen_minutes = @bonusSeen, cycle_bonus_minutes = @cycleBonus
            """;
        cmd.Parameters.AddWithValue("@user", userId);
        cmd.Parameters.AddWithValue("@category", category.ToString());
        cmd.Parameters.AddWithValue("@play", state.PlayMinutes);
        cmd.Parameters.AddWithValue("@last", (object?)ToDb(state.LastPlayUtc) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@start", (object?)ToDb(state.BreakStartedUtc) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@end", (object?)ToDb(state.BreakEndsUtc) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@any", state.SuspendedAny ? 1 : 0);
        cmd.Parameters.AddWithValue("@w5", state.Warned5 ? 1 : 0);
        cmd.Parameters.AddWithValue("@w1", state.Warned1 ? 1 : 0);
        cmd.Parameters.AddWithValue("@planned", (object?)state.PlannedPlayMinutes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@basis", (object?)state.PlanBasis ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@bonusDay", (object?)state.BonusDay ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@bonusSeen", state.BonusSeenMinutes);
        cmd.Parameters.AddWithValue("@cycleBonus", state.CycleBonusMinutes);
        cmd.ExecuteNonQuery();
    }

    /// <summary>The users and categories with a stored Category Break whose end time is after <paramref name="nowUtc"/>.</summary>
    public static List<(int UserId, AppCategory Category, DateTime StartUtc, DateTime EndsUtc)> GetRunning(DateTime nowUtc)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT user_id, category, break_started_utc, break_ends_utc FROM category_break_state WHERE break_ends_utc IS NOT NULL";
        using var reader = cmd.ExecuteReader();
        var list = new List<(int, AppCategory, DateTime, DateTime)>();
        while (reader.Read())
        {
            if (!AppCategories.TryParse(reader.GetString(1), out var category) || FromDb(reader.GetValue(3)) is not { } end || end <= nowUtc)
                continue;
            var start = FromDb(reader.GetValue(2)) ?? end;
            list.Add((reader.GetInt32(0), category, start, end));
        }
        return list;
    }
}
