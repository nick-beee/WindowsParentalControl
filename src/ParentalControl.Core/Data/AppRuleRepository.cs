using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Core.Data;

/// <summary>An App Rule with its stored metadata.</summary>
public sealed record AppRuleRow(AppRule Rule, bool IsDefault, DateTime CreatedAtUtc);

/// <summary>The App Rules (table <c>app_rules</c>). The two minute columns are the App Limit; <c>is_blocked</c> is the block.</summary>
public static class AppRuleRepository
{
    internal static string ToDb(RuleMatchType type) => type switch
    {
        RuleMatchType.File => "file",
        RuleMatchType.Folder => "folder",
        RuleMatchType.Package => "package",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>The match type of a stored value, or null for an unknown value (the row is skipped).</summary>
    internal static RuleMatchType? FromDb(string text) => text switch
    {
        "file" => RuleMatchType.File,
        "folder" => RuleMatchType.Folder,
        "package" => RuleMatchType.Package,
        _ => null,
    };

    public static List<AppRuleRow> GetAllRows()
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked
            FROM app_rules ORDER BY id
            """;

        var list = new List<AppRuleRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (FromDb(reader.GetString(1)) is not { } type || !AppCategories.TryParse(reader.GetString(3), out var category))
                continue;
            DailyLimit? appLimit = reader.IsDBNull(4) && reader.IsDBNull(5)
                ? null
                : new DailyLimit(reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.IsDBNull(5) ? null : reader.GetInt32(5));
            var rule = new AppRule(reader.GetInt64(0), type, reader.GetString(2), category, appLimit, reader.GetInt32(8) != 0);
            DateTime.TryParse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind, out var created);
            list.Add(new AppRuleRow(rule, reader.GetInt32(6) != 0, created));
        }
        return list;
    }

    public static List<AppRule> GetAll() => GetAllRows().Select(r => r.Rule).ToList();

    public static AppRule? GetById(long id) => GetAllRows().FirstOrDefault(r => r.Rule.Id == id)?.Rule;

    /// <summary>
    /// Adds a rule. Throws ArgumentException if the rule is not valid, and InvalidOperationException
    /// if a rule with the same match type and pattern exists. Returns the new id.
    /// </summary>
    public static long Insert(RuleMatchType matchType, string pattern, AppCategory category, DailyLimit? appLimit, bool isBlocked = false)
    {
        var normalized = Validate(matchType, pattern, category, appLimit, isBlocked);

        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_rules (match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked)
            VALUES (@type, @pattern, @category, @weekday, @weekend, 0, @now, @blocked);
            SELECT last_insert_rowid();
            """;
        AddRuleParameters(cmd, matchType, normalized, category, appLimit);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("o"));
        cmd.Parameters.AddWithValue("@blocked", isBlocked ? 1 : 0);

        try
        {
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            CategoryConfigCache.Invalidate();
            return id;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // SQLITE_CONSTRAINT
        {
            throw new InvalidOperationException("A rule for this file name, folder or Store app already exists.", ex);
        }
    }

    /// <summary>
    /// Changes a rule. Returns false if no rule has this id. Throws like <see cref="Insert"/>.
    /// A null <paramref name="isBlocked"/> keeps the stored block, and the validation uses the stored block.
    /// </summary>
    public static bool Update(long id, RuleMatchType matchType, string pattern, AppCategory category, DailyLimit? appLimit, bool? isBlocked = null)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var transaction = connection.BeginTransaction();

        bool blocked;
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT is_blocked FROM app_rules WHERE id = @id";
            read.Parameters.AddWithValue("@id", id);
            if (read.ExecuteScalar() is not { } stored)
                return false;
            blocked = isBlocked ?? Convert.ToInt32(stored) != 0;
        }

        var normalized = Validate(matchType, pattern, category, appLimit, blocked);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            UPDATE app_rules
            SET match_type = @type, pattern = @pattern, category = @category,
                weekday_minutes = @weekday, weekend_minutes = @weekend, is_blocked = @blocked
            WHERE id = @id
            """;
        AddRuleParameters(cmd, matchType, normalized, category, appLimit);
        cmd.Parameters.AddWithValue("@blocked", blocked ? 1 : 0);
        cmd.Parameters.AddWithValue("@id", id);

        try
        {
            var changed = cmd.ExecuteNonQuery() > 0;
            transaction.Commit();
            CategoryConfigCache.Invalidate();
            return changed;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new InvalidOperationException("A rule for this file name, folder or Store app already exists.", ex);
        }
    }

    public static bool Delete(long id)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM app_rules WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        var deleted = cmd.ExecuteNonQuery() > 0;
        CategoryConfigCache.Invalidate();
        return deleted;
    }

    /// <summary>
    /// Rebuilds the table <c>app_rules</c> one time if its CHECK does not accept <c>'package'</c> (store-package-rules,
    /// design D7). In one transaction: a new table with the new CHECK, a copy of each row with its id, the AUTOINCREMENT
    /// counter of the old table, then the old table is dropped and the new one renamed. Each rule keeps its id, because
    /// the daily warning keys use it (<c>rule:{id}</c>). The step does nothing if the table already accepts the value.
    /// </summary>
    internal static void RebuildForPackageRulesIfNeeded(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();

        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'app_rules'";
            if (read.ExecuteScalar() is not string sql || sql.Contains("'package'", StringComparison.Ordinal))
                return; // the transaction rolls back on dispose; it wrote nothing
        }

        using (var rebuild = connection.CreateCommand())
        {
            rebuild.Transaction = transaction;
            rebuild.CommandText = """
                DROP TABLE IF EXISTS app_rules_new;
                CREATE TABLE app_rules_new (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    match_type TEXT NOT NULL CHECK (match_type IN ('file', 'folder', 'package')),
                    pattern TEXT NOT NULL,
                    category TEXT NOT NULL,
                    weekday_minutes INTEGER NULL,
                    weekend_minutes INTEGER NULL,
                    is_default INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL,
                    is_blocked INTEGER NOT NULL DEFAULT 0,
                    UNIQUE (match_type, pattern COLLATE NOCASE)
                );
                INSERT INTO app_rules_new (id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked)
                    SELECT id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked FROM app_rules;
                DELETE FROM sqlite_sequence WHERE name = 'app_rules_new';
                INSERT INTO sqlite_sequence (name, seq)
                    SELECT 'app_rules_new', MAX(COALESCE((SELECT seq FROM sqlite_sequence WHERE name = 'app_rules'), 0),
                                                COALESCE((SELECT MAX(id) FROM app_rules), 0));
                DROP TABLE app_rules;
                ALTER TABLE app_rules_new RENAME TO app_rules;
                """;
            rebuild.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private static string Validate(RuleMatchType matchType, string pattern, AppCategory category, DailyLimit? appLimit, bool isBlocked)
    {
        var error = AppRule.Validate(matchType, pattern, category, appLimit, isBlocked, CategoryRepository.LocalProtectedPrograms());
        if (error is not null)
            throw new ArgumentException(error);
        return AppRule.NormalizePattern(matchType, pattern)!;
    }

    private static void AddRuleParameters(SqliteCommand cmd, RuleMatchType matchType, string pattern, AppCategory category, DailyLimit? appLimit)
    {
        cmd.Parameters.AddWithValue("@type", ToDb(matchType));
        cmd.Parameters.AddWithValue("@pattern", pattern);
        cmd.Parameters.AddWithValue("@category", category.ToString());
        cmd.Parameters.AddWithValue("@weekday", (object?)appLimit?.WeekdayMinutes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@weekend", (object?)appLimit?.WeekendMinutes ?? DBNull.Value);
    }
}
