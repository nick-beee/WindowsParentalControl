using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.Data;

/// <summary>An App Rule with its stored metadata.</summary>
public sealed record AppRuleRow(AppRule Rule, bool IsDefault, DateTime CreatedAtUtc);

/// <summary>
/// The App Rules (table <c>app_rules</c>). The two minute columns are the App Limit. <c>app_category</c> and
/// <c>exception</c> are the truth of this version; <c>category</c> and <c>is_blocked</c> hold the Legacy Shape
/// (<see cref="LegacyShape"/>) for a version before category-allow-deny. Each write stores all four in one transaction
/// (category-allow-deny, design D8).
/// </summary>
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
        return ReadRows(connection, null);
    }

    /// <summary>
    /// Reads each rule. A row whose truth columns are empty or do not give its Legacy Shape was written last by an older
    /// version after a rollback, so its old columns win (<see cref="LegacyShape.ReadStored"/>). One SQL statement reads the
    /// rules and the modes, so a change of a mode between two reads cannot make a row look older.
    /// </summary>
    internal static List<AppRuleRow> ReadRows(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            SELECT r.id, r.match_type, r.pattern, r.category, r.weekday_minutes, r.weekend_minutes, r.is_default, r.created_at,
                   r.is_blocked, r.app_category, r.exception, c.mode
            FROM app_rules r LEFT JOIN app_categories c ON c.category = r.app_category
            ORDER BY r.id
            """;

        var protectedPrograms = CategoryRepository.LocalProtectedPrograms();
        var list = new List<AppRuleRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (FromDb(reader.GetString(1)) is not { } type || !AppCategories.TryParse(reader.GetString(3), out var legacyCategory))
                continue;
            DailyLimit? appLimit = reader.IsDBNull(4) && reader.IsDBNull(5)
                ? null
                : new DailyLimit(reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.IsDBNull(5) ? null : reader.GetInt32(5));
            var legacy = new AppRule(reader.GetInt64(0), type, reader.GetString(2), legacyCategory, appLimit);
            AppRule? stored = null;
            var modes = new Dictionary<AppCategory, CategoryMode>();
            if (!reader.IsDBNull(9) && !reader.IsDBNull(10) && AppCategories.TryParse(reader.GetString(9), out var category)
                && RuleExceptions.TryParse(reader.GetString(10), out var exception))
            {
                stored = legacy with { Category = category, Exception = exception };
                if (!reader.IsDBNull(11) && CategoryModes.TryParse(reader.GetString(11), out var mode))
                    modes[category] = mode;
            }
            var rule = LegacyShape.ReadStored(stored, legacy, reader.GetInt32(8) != 0, modes, protectedPrograms);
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
    public static long Insert(RuleMatchType matchType, string pattern, AppCategory category, DailyLimit? appLimit,
        RuleException exception = RuleException.Inherit)
    {
        var normalized = Validate(matchType, pattern, category, appLimit, exception);

        using var connection = DatabaseManager.CreateConnection();
        using var transaction = connection.BeginTransaction();
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = InsertSql + " SELECT last_insert_rowid();";
        AddRuleParameters(cmd, new AppRule(0, matchType, normalized, category, appLimit, exception),
            CategoryRepository.GetModes(connection, transaction), CategoryRepository.LocalProtectedPrograms());
        cmd.Parameters.AddWithValue("@default", 0);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("o"));

        try
        {
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            transaction.Commit();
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
    /// A null <paramref name="exception"/> keeps the stored Rule Exception, and the validation uses the stored one.
    /// </summary>
    public static bool Update(long id, RuleMatchType matchType, string pattern, AppCategory category, DailyLimit? appLimit,
        RuleException? exception = null)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var transaction = connection.BeginTransaction();

        if (ReadRows(connection, transaction).FirstOrDefault(r => r.Rule.Id == id) is not { } stored)
            return false;
        var newException = exception ?? stored.Rule.Exception;
        var normalized = Validate(matchType, pattern, category, appLimit, newException);

        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            UPDATE app_rules
            SET match_type = @type, pattern = @pattern, category = @category,
                weekday_minutes = @weekday, weekend_minutes = @weekend, is_blocked = @blocked,
                app_category = @appCategory, exception = @exception
            WHERE id = @id
            """;
        AddRuleParameters(cmd, new AppRule(id, matchType, normalized, category, appLimit, newException),
            CategoryRepository.GetModes(connection, transaction), CategoryRepository.LocalProtectedPrograms());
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
                    app_category TEXT NULL,
                    exception TEXT NULL,
                    UNIQUE (match_type, pattern COLLATE NOCASE)
                );
                INSERT INTO app_rules_new (id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked,
                                           app_category, exception)
                    SELECT id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked,
                           app_category, exception FROM app_rules;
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

    private static string Validate(RuleMatchType matchType, string pattern, AppCategory category, DailyLimit? appLimit, RuleException exception)
    {
        var error = AppRule.Validate(matchType, pattern, category, appLimit, exception, CategoryRepository.LocalProtectedPrograms());
        if (error is not null)
            throw new ArgumentException(error);
        return AppRule.NormalizePattern(matchType, pattern)!;
    }

    /// <summary>The parameters of <see cref="AddRuleParameters"/> plus <c>@default</c> and <c>@now</c>.</summary>
    private const string InsertColumns = """
        INTO app_rules (match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked, app_category, exception)
        VALUES (@type, @pattern, @category, @weekday, @weekend, @default, @now, @blocked, @appCategory, @exception);
        """;

    internal const string InsertSql = "INSERT " + InsertColumns;

    /// <summary>Adds a default rule of a seed. A rule with the same match type and pattern stays as it is.</summary>
    internal static void InsertDefault(SqliteConnection connection, SqliteTransaction? transaction, AppRule rule,
        IReadOnlyDictionary<AppCategory, CategoryMode> modes)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "INSERT OR IGNORE " + InsertColumns;
        AddRuleParameters(cmd, rule, modes, CategoryRepository.LocalProtectedPrograms());
        cmd.Parameters.AddWithValue("@default", 1);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    /// <summary>Writes the truth columns and the Legacy Shape of a stored rule. The pattern and the App Limit stay.</summary>
    internal static void WriteCategoryAndBlock(SqliteConnection connection, SqliteTransaction? transaction, AppRule rule,
        IReadOnlyDictionary<AppCategory, CategoryMode> modes, ProtectedPrograms protectedPrograms)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "UPDATE app_rules SET category = @category, is_blocked = @blocked, app_category = @appCategory, exception = @exception WHERE id = @id";
        AddCategoryAndBlock(cmd, rule, modes, protectedPrograms);
        cmd.Parameters.AddWithValue("@id", rule.Id);
        cmd.ExecuteNonQuery();
    }

    internal static void AddRuleParameters(SqliteCommand cmd, AppRule rule, IReadOnlyDictionary<AppCategory, CategoryMode> modes,
        ProtectedPrograms protectedPrograms)
    {
        cmd.Parameters.AddWithValue("@type", ToDb(rule.MatchType));
        cmd.Parameters.AddWithValue("@pattern", rule.Pattern);
        cmd.Parameters.AddWithValue("@weekday", (object?)rule.AppLimit?.WeekdayMinutes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@weekend", (object?)rule.AppLimit?.WeekendMinutes ?? DBNull.Value);
        AddCategoryAndBlock(cmd, rule, modes, protectedPrograms);
    }

    /// <summary>The four columns that must always agree (design D8): one function gives them.</summary>
    private static void AddCategoryAndBlock(SqliteCommand cmd, AppRule rule, IReadOnlyDictionary<AppCategory, CategoryMode> modes,
        ProtectedPrograms protectedPrograms)
    {
        var legacy = LegacyShape.OfRule(rule, modes, protectedPrograms);
        cmd.Parameters.AddWithValue("@category", legacy.Category.ToString());
        cmd.Parameters.AddWithValue("@blocked", legacy.IsBlocked ? 1 : 0);
        cmd.Parameters.AddWithValue("@appCategory", rule.Category.ToString());
        cmd.Parameters.AddWithValue("@exception", RuleExceptions.ToText(rule.Exception));
    }
}
