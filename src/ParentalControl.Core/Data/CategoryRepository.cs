using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Categories;

namespace ParentalControl.Core.Data;

/// <summary>The Category Limits and the Category Modes (table <c>app_categories</c>). NULL minutes = no limit.</summary>
public static class CategoryRepository
{
    public const string KeyCategoriesSeeded = "categories_seeded";
    public const string KeyBlockedDefaultsSeeded = "blocked_defaults_seeded";
    public const string KeyPackageDefaultsSeeded = "package_defaults_seeded";
    public const string KeyCategoryModesMigrated = "category_modes_migrated";

    public static Dictionary<AppCategory, DailyLimit> GetLimits()
    {
        using var connection = DatabaseManager.CreateConnection();
        return GetLimits(connection, null);
    }

    internal static Dictionary<AppCategory, DailyLimit> GetLimits(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT category, weekday_minutes, weekend_minutes FROM app_categories";

        var limits = AppCategories.All.ToDictionary(c => c, _ => DailyLimit.None);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (!AppCategories.TryParse(reader.GetString(0), out var category))
                continue;
            limits[category] = new DailyLimit(
                reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.IsDBNull(2) ? null : reader.GetInt32(2));
        }
        return limits;
    }

    /// <summary>
    /// The Category Mode of each App Category (category-allow-deny, design D1). A category without a row or without a mode
    /// has its default mode: an older version writes rows without the column after a rollback, and it removes the row
    /// Browser at an apply, so Browser is then Blocked.
    /// </summary>
    public static Dictionary<AppCategory, CategoryMode> GetModes()
    {
        using var connection = DatabaseManager.CreateConnection();
        return GetModes(connection, null);
    }

    internal static Dictionary<AppCategory, CategoryMode> GetModes(SqliteConnection connection, SqliteTransaction? transaction)
    {
        var modes = AppCategories.All.ToDictionary(c => c, CategoryModes.Default);
        using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = "SELECT category, mode FROM app_categories WHERE mode IS NOT NULL";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (AppCategories.TryParse(reader.GetString(0), out var category) && CategoryModes.TryParse(reader.GetString(1), out var mode)
                && CategoryModes.IsAllowed(category, mode))
                modes[category] = mode;
        }
        return modes;
    }

    /// <summary>
    /// Sets the Category Mode of a category. In the same transaction it writes the Legacy Shape of each App Rule, because
    /// the Effective Block of a rule with <see cref="RuleException.Inherit"/> changes (design D8). It first reads the rules
    /// with the old modes, so a row that an older version wrote gets its truth columns. Throws ArgumentException for a
    /// mode that the category cannot have.
    /// </summary>
    public static void SetMode(AppCategory category, CategoryMode mode)
    {
        if (!CategoryModes.IsAllowed(category, mode))
            throw new ArgumentException($"{category} cannot be blocked.");

        using (var connection = DatabaseManager.CreateConnection())
        {
            using var transaction = connection.BeginTransaction();
            var rules = AppRuleRepository.ReadRows(connection, transaction);
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = """
                    INSERT INTO app_categories (category, weekday_minutes, weekend_minutes, mode) VALUES (@category, NULL, NULL, @mode)
                    ON CONFLICT(category) DO UPDATE SET mode = @mode
                    """;
                cmd.Parameters.AddWithValue("@category", category.ToString());
                cmd.Parameters.AddWithValue("@mode", CategoryModes.ToText(mode));
                cmd.ExecuteNonQuery();
            }
            var modes = GetModes(connection, transaction);
            foreach (var row in rules)
                AppRuleRepository.WriteCategoryAndBlock(connection, transaction, row.Rule, modes, LocalProtectedPrograms());
            transaction.Commit();
        }
        CategoryConfigCache.Invalidate();
    }

    /// <summary>
    /// The one-time migration of the block switch to the Rule Exceptions (category-allow-deny, design D6), while the setting
    /// <see cref="KeyCategoryModesMigrated"/> is absent. One transaction: either each rule has its truth columns and the key
    /// is set, or nothing changed. No rule changes its Effective Block or its limit
    /// (<see cref="CategoryDefaults.PlanCategoryModeMigration"/>).
    /// </summary>
    internal static void MigrateCategoryModesIfNeeded(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();

        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT COUNT(*) FROM app_settings WHERE key = @key";
            check.Parameters.AddWithValue("@key", KeyCategoryModesMigrated);
            if (Convert.ToInt32(check.ExecuteScalar()) > 0)
                return; // the transaction rolls back on dispose; it wrote nothing
        }

        // The old columns are the truth here: no version with the new columns ran before.
        var rules = new List<AppRule>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_blocked FROM app_rules ORDER BY id";
            using var reader = read.ExecuteReader();
            while (reader.Read())
            {
                if (AppRuleRepository.FromDb(reader.GetString(1)) is not { } type || !AppCategories.TryParse(reader.GetString(3), out var category))
                    continue; // no version reads such a row
                DailyLimit? appLimit = reader.IsDBNull(4) && reader.IsDBNull(5)
                    ? null
                    : new DailyLimit(reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.IsDBNull(5) ? null : reader.GetInt32(5));
                rules.Add(new AppRule(reader.GetInt64(0), type, reader.GetString(2), category, appLimit,
                    RuleExceptions.FromBlockSwitch(reader.GetInt32(6) != 0)));
            }
        }

        foreach (var category in AppCategories.All)
        {
            using var mode = connection.CreateCommand();
            mode.Transaction = transaction;
            mode.CommandText = """
                INSERT INTO app_categories (category, weekday_minutes, weekend_minutes, mode) VALUES (@category, NULL, NULL, @mode)
                ON CONFLICT(category) DO UPDATE SET mode = @mode
                """;
            mode.Parameters.AddWithValue("@category", category.ToString());
            mode.Parameters.AddWithValue("@mode", CategoryModes.ToText(CategoryModes.Default(category)));
            mode.ExecuteNonQuery();
        }

        var modes = GetModes(connection, transaction);
        foreach (var rule in CategoryDefaults.PlanCategoryModeMigration(rules, modes[AppCategory.Browser]))
            AppRuleRepository.WriteCategoryAndBlock(connection, transaction, rule, modes, LocalProtectedPrograms());

        using (var mark = connection.CreateCommand())
        {
            mark.Transaction = transaction;
            mark.CommandText = "INSERT INTO app_settings (key, value) VALUES (@key, @value)";
            mark.Parameters.AddWithValue("@key", KeyCategoryModesMigrated);
            mark.Parameters.AddWithValue("@value", DateTime.UtcNow.ToString("o"));
            mark.ExecuteNonQuery();
        }

        transaction.Commit();
        CategoryConfigCache.Invalidate();
    }

    /// <summary>Sets the limit of a category. Throws ArgumentException for System with a limit or a value out of range.</summary>
    public static void SetLimit(AppCategory category, DailyLimit limit)
    {
        if (!limit.IsValid)
            throw new ArgumentException($"A limit must be from 0 to {DailyLimit.MaxMinutes} minutes.");
        if (category == AppCategory.System && !limit.IsNone)
            throw new ArgumentException("System cannot have a limit.");

        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_categories (category, weekday_minutes, weekend_minutes, mode)
            VALUES (@category, @weekday, @weekend, @mode)
            ON CONFLICT(category) DO UPDATE SET weekday_minutes = @weekday, weekend_minutes = @weekend
            """;
        cmd.Parameters.AddWithValue("@category", category.ToString());
        cmd.Parameters.AddWithValue("@weekday", (object?)limit.WeekdayMinutes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@weekend", (object?)limit.WeekendMinutes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@mode", CategoryModes.ToText(CategoryModes.Default(category))); // only for a new row
        cmd.ExecuteNonQuery();
        CategoryConfigCache.Invalidate();
    }

    /// <summary>
    /// Creates a row for each category that has none, with its default limit and its default mode, and never changes a row.
    /// While the setting <see cref="KeyCategoriesSeeded"/> is absent, it also writes the default App Rules
    /// and then sets the key. Thus a default rule that the parent deletes stays deleted.
    /// </summary>
    internal static void SeedIfNeeded(SqliteConnection connection, DefaultRuleFolders folders)
    {
        using var transaction = connection.BeginTransaction();

        foreach (var category in AppCategories.All)
        {
            var limit = CategoryDefaults.Limits[category];
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT OR IGNORE INTO app_categories (category, weekday_minutes, weekend_minutes, mode)
                VALUES (@category, @weekday, @weekend, @mode)
                """;
            insert.Parameters.AddWithValue("@category", category.ToString());
            insert.Parameters.AddWithValue("@weekday", (object?)limit.WeekdayMinutes ?? DBNull.Value);
            insert.Parameters.AddWithValue("@weekend", (object?)limit.WeekendMinutes ?? DBNull.Value);
            insert.Parameters.AddWithValue("@mode", CategoryModes.ToText(CategoryModes.Default(category)));
            insert.ExecuteNonQuery();
        }

        // The default texts of the category messages come from SettingsRepository.SeedChildMessages.

        using var check = connection.CreateCommand();
        check.Transaction = transaction;
        check.CommandText = "SELECT COUNT(*) FROM app_settings WHERE key = @key";
        check.Parameters.AddWithValue("@key", KeyCategoriesSeeded);
        var seeded = Convert.ToInt32(check.ExecuteScalar()) > 0;

        if (!seeded)
        {
            var modes = GetModes(connection, transaction);
            foreach (var rule in CategoryDefaults.Rules(folders))
                AppRuleRepository.InsertDefault(connection, transaction, rule, modes);

            using var mark = connection.CreateCommand();
            mark.Transaction = transaction;
            mark.CommandText = "INSERT INTO app_settings (key, value) VALUES (@key, @value)";
            mark.Parameters.AddWithValue("@key", KeyCategoriesSeeded);
            mark.Parameters.AddWithValue("@value", DateTime.UtcNow.ToString("o"));
            mark.ExecuteNonQuery();
        }

        transaction.Commit();
        CategoryConfigCache.Invalidate();
    }

    /// <summary>
    /// While the setting <see cref="KeyBlockedDefaultsSeeded"/> is absent, it writes the default blocked browser rules
    /// in Browser and sets the exception "block" on an existing rule outside Browser with the same pattern, then sets the key. All in one transaction.
    /// Thus a default rule that the parent deletes stays deleted, and a block that the parent removes stays removed.
    /// </summary>
    internal static void SeedBlockedBrowsersIfNeeded(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();

        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT COUNT(*) FROM app_settings WHERE key = @key";
            check.Parameters.AddWithValue("@key", KeyBlockedDefaultsSeeded);
            if (Convert.ToInt32(check.ExecuteScalar()) > 0)
                return; // the transaction rolls back on dispose; it wrote nothing
        }

        var modes = GetModes(connection, transaction);
        var existing = AppRuleRepository.ReadRows(connection, transaction).Select(r => r.Rule).ToList();
        var plan = CategoryDefaults.PlanBlockedBrowserSeed(existing);
        foreach (var rule in plan.ToInsert)
            AppRuleRepository.InsertDefault(connection, transaction, rule, modes);
        foreach (var rule in existing.Where(r => plan.ToBlock.Contains(r.Id)))
            AppRuleRepository.WriteCategoryAndBlock(connection, transaction, rule with { Exception = RuleException.Block }, modes, LocalProtectedPrograms());

        using (var mark = connection.CreateCommand())
        {
            mark.Transaction = transaction;
            mark.CommandText = "INSERT INTO app_settings (key, value) VALUES (@key, @value)";
            mark.Parameters.AddWithValue("@key", KeyBlockedDefaultsSeeded);
            mark.Parameters.AddWithValue("@value", DateTime.UtcNow.ToString("o"));
            mark.ExecuteNonQuery();
        }

        transaction.Commit();
        CategoryConfigCache.Invalidate();
    }

    /// <summary>
    /// While the setting <see cref="KeyPackageDefaultsSeeded"/> is absent, it writes each default Package Rule that has
    /// no Package Rule of the same family name, then sets the key (store-package-rules, design D5). All in one
    /// transaction. It never changes an existing rule. Thus a default rule that the parent deletes stays deleted.
    /// </summary>
    internal static void SeedPackageRulesIfNeeded(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();

        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT COUNT(*) FROM app_settings WHERE key = @key";
            check.Parameters.AddWithValue("@key", KeyPackageDefaultsSeeded);
            if (Convert.ToInt32(check.ExecuteScalar()) > 0)
                return; // the transaction rolls back on dispose; it wrote nothing
        }

        var modes = GetModes(connection, transaction);
        foreach (var rule in CategoryDefaults.PlanPackageSeed(AppRuleRepository.ReadRows(connection, transaction).Select(r => r.Rule)))
            AppRuleRepository.InsertDefault(connection, transaction, rule, modes);

        using (var mark = connection.CreateCommand())
        {
            mark.Transaction = transaction;
            mark.CommandText = "INSERT INTO app_settings (key, value) VALUES (@key, @value)";
            mark.Parameters.AddWithValue("@key", KeyPackageDefaultsSeeded);
            mark.Parameters.AddWithValue("@value", DateTime.UtcNow.ToString("o"));
            mark.ExecuteNonQuery();
        }

        transaction.Commit();
        CategoryConfigCache.Invalidate();
    }

    private static readonly Lazy<ProtectedPrograms> LocalProtected = new(() =>
    {
        // The install folder of the installer, and the folder of this program. The service, the agent and the
        // admin app run from {app}\service, {app}\agent and {app}\admin, so the parent of that folder is {app}.
        var baseDir = AppContext.BaseDirectory;
        var folders = new List<string?> { LocalDefaultRuleFolders().InstallFolder, baseDir };
        var trimmed = baseDir.TrimEnd('\\', '/');
        var last = Path.GetFileName(trimmed);
        if (last is "service" or "agent" or "admin")
            folders.Add(Path.GetDirectoryName(trimmed));
        // The Trusted WebView2 Runtime (suspend-untrusted-webview2, design D1): one instance for the block, the
        // suspension and the counting of the Session Probe.
        var trustedWebView2 = new TrustedWebView2(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        return new ProtectedPrograms(Environment.GetFolderPath(Environment.SpecialFolder.Windows), folders, trustedWebView2);
    });

    /// <summary>The programs of this computer that a block never closes or suspends.</summary>
    public static ProtectedPrograms LocalProtectedPrograms() => LocalProtected.Value;

    /// <summary>
    /// The real WindowsApps folder of this computer: the Program Files known folder (<c>SHGetKnownFolderPath</c> with
    /// <c>FOLDERID_ProgramFiles</c>) plus <c>\WindowsApps</c>. A Package Rule matches only an exe below it
    /// (store-package-rules, design D2). The service runs as a 64-bit process, so the value is <c>C:\Program Files</c>.
    /// </summary>
    public static string LocalWindowsAppsFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");

    /// <summary>
    /// The known folders of this computer for the App Name and the rule target of an App Usage row (app-identity,
    /// design D2): the same folders as the default rules and the Package Rules.
    /// </summary>
    public static AppFolders LocalAppFolders()
    {
        var folders = LocalDefaultRuleFolders();
        var windows = WindowsPath.Canonicalize(folders.WindowsFolder);
        var drive = windows is { Length: >= 2 } && windows[1] == ':' ? windows[..2] : "C:";
        return new AppFolders(LocalWindowsAppsFolder(), folders.ProgramFiles, folders.ProgramFilesX86, drive);
    }

    /// <summary>The folders of this computer for the default rules.</summary>
    internal static DefaultRuleFolders LocalDefaultRuleFolders()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (string.IsNullOrEmpty(programFilesX86))
            programFilesX86 = programFiles;
        return new DefaultRuleFolders(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            programFiles,
            programFilesX86,
            Path.Combine(programFiles, "ParentalControl")); // DefaultDirName in installer/ParentalControl.iss
    }
}
