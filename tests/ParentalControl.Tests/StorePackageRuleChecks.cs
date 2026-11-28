using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ParentalControl.Core.Data;
using ParentalControl.Domain.Categories;

/// <summary>
/// Self-checks of change store-package-rules (task 2.5): the rebuild of <c>app_rules</c>, the seed of the default
/// Package Rules and the repository. Program.cs calls them; a failed Debug.Assert stops the run.
/// </summary>
internal static class StorePackageRuleChecks
{
    private const string NotepadExe =
        @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe";

    public static void Run()
    {
        // A new database (the database of the main checks) has the 7 default Package Rules.
        var mainDefaults = AppRuleRepository.GetAllRows().Where(r => r.Rule.MatchType == RuleMatchType.Package && r.IsDefault).ToList();
        Debug.Assert(mainDefaults.Count == CategoryDefaults.Packages.Count,
            $"A new database should have {CategoryDefaults.Packages.Count} default Package Rules, has {mainDefaults.Count}");
        Debug.Assert(CategoryConfigCache.Current.Resolver.Resolve(NotepadExe).Category == AppCategory.System,
            "The resolver of the service should put the Store Notepad in System");
        Debug.Assert(CategoryConfigCache.Fallback().Resolver.Resolve(NotepadExe).Category == AppCategory.System,
            "The fallback snapshot should put the Store Notepad in System");
        Debug.Assert(string.Equals(CategoryRepository.LocalWindowsAppsFolder(), @"C:\Program Files\WindowsApps", StringComparison.OrdinalIgnoreCase),
            $"The WindowsApps folder should be C:\\Program Files\\WindowsApps, is {CategoryRepository.LocalWindowsAppsFolder()}");

        CheckUpgrade();
        Console.WriteLine("✅ Store package rules (store-package-rules) Passed.");
    }

    private static void CheckUpgrade()
    {
        const string envName = "PARENTAL_CONTROL_DATA_DIR";
        var mainDir = Environment.GetEnvironmentVariable(envName);
        var oldDir = Path.Combine(Path.GetTempPath(), "ParentalControlPackage_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(oldDir);
        try
        {
            Environment.SetEnvironmentVariable(envName, oldDir);
            using (var c = new SqliteConnection($"Data Source={Path.Combine(oldDir, "data.db")};Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                // The table of the previous version: the CHECK refuses 'package'. Rule 4 is deleted, so the
                // AUTOINCREMENT counter (4) is above the highest id (3).
                cmd.CommandText = """
                    CREATE TABLE app_settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                    CREATE TABLE app_rules (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        match_type TEXT NOT NULL CHECK (match_type IN ('file', 'folder')),
                        pattern TEXT NOT NULL, category TEXT NOT NULL,
                        weekday_minutes INTEGER NULL, weekend_minutes INTEGER NULL,
                        is_default INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL,
                        is_blocked INTEGER NOT NULL DEFAULT 0,
                        UNIQUE (match_type, pattern COLLATE NOCASE));
                    INSERT INTO app_settings (key, value) VALUES ('categories_seeded', '2026-11-01T00:00:00Z');
                    INSERT INTO app_settings (key, value) VALUES ('blocked_defaults_seeded', '2026-11-01T00:00:00Z');
                    INSERT INTO app_rules (id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked)
                        VALUES (1, 'file', 'Minecraft.Test.exe', 'Games', 180, 240, 0, '2026-11-01T00:00:00Z', 0);
                    INSERT INTO app_rules (id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked)
                        VALUES (2, 'folder', 'C:\Kid Games\', 'Games', NULL, NULL, 1, '2026-11-02T00:00:00Z', 0);
                    INSERT INTO app_rules (id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked)
                        VALUES (3, 'file', 'chrome.exe', 'Unknown', NULL, NULL, 1, '2026-11-03T00:00:00Z', 1);
                    INSERT INTO app_rules (id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked)
                        VALUES (4, 'file', 'deleted.exe', 'Games', NULL, NULL, 0, '2026-11-04T00:00:00Z', 0);
                    DELETE FROM app_rules WHERE id = 4;
                    """;
                cmd.ExecuteNonQuery();
            }

            DatabaseManager.Initialize();
            Debug.Assert(TableSql(oldDir).Contains("'package'"), "The rebuilt table should accept 'package'");

            var rows = AppRuleRepository.GetAllRows();
            var minecraft = rows.Single(r => r.Rule.Id == 1);
            Debug.Assert(minecraft.Rule.MatchType == RuleMatchType.File && minecraft.Rule.Pattern == "Minecraft.Test.exe"
                && minecraft.Rule.Category == AppCategory.Games && minecraft.Rule.AppLimit == new DailyLimit(180, 240) && !minecraft.IsDefault
                && minecraft.CreatedAtUtc == new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), "Rule 1 should keep its id and its values");
            var folder = rows.Single(r => r.Rule.Id == 2);
            Debug.Assert(folder.Rule.MatchType == RuleMatchType.Folder && folder.Rule.Pattern == @"C:\Kid Games\" && folder.IsDefault,
                "Rule 2 should keep its id and its values");
            var chrome = rows.Single(r => r.Rule.Id == 3);
            Debug.Assert(chrome.Rule.Pattern == "chrome.exe" && chrome.Rule.IsBlocked && chrome.IsDefault, "The blocked browser rule should keep its id and its block");

            var packages = rows.Where(r => r.Rule.MatchType == RuleMatchType.Package).ToList();
            Debug.Assert(packages.Count == CategoryDefaults.Packages.Count && packages.All(r => r.IsDefault && !r.Rule.IsBlocked && r.Rule.AppLimit is null),
                "The upgrade should add each default Package Rule one time, as a default without a block");
            Debug.Assert(packages.All(r => r.Rule.Id > 4), "A new rule should never get the id of a deleted rule");
            Debug.Assert(CategoryConfigCache.Current.Resolver.Resolve(NotepadExe).Category == AppCategory.System,
                "After the upgrade the Store Notepad should be in System");

            // The repository: a new Package Rule, a refused block, a refused duplicate in another letter case.
            var uwpId = AppRuleRepository.Insert(RuleMatchType.Package, " Microsoft.MinecraftUWP_8WEKYB3D8BBWE ", AppCategory.Games, new DailyLimit(60, 90));
            var uwp = AppRuleRepository.GetById(uwpId)!;
            Debug.Assert(uwp.MatchType == RuleMatchType.Package && uwp.Pattern == "Microsoft.MinecraftUWP_8wekyb3d8bbwe" && uwp.AppLimit == new DailyLimit(60, 90),
                "A Package Rule should store the family name with a lower case PublisherId and its App Limit");
            var blockRefused = false;
            try { AppRuleRepository.Insert(RuleMatchType.Package, "Microsoft.Test_8wekyb3d8bbwe", AppCategory.Games, null, isBlocked: true); }
            catch (ArgumentException) { blockRefused = true; }
            Debug.Assert(blockRefused, "A Package Rule with a block should be refused");
            var blockOnUpdateRefused = false;
            try { AppRuleRepository.Update(uwpId, RuleMatchType.Package, uwp.Pattern, AppCategory.Games, null, isBlocked: true); }
            catch (ArgumentException) { blockOnUpdateRefused = true; }
            Debug.Assert(blockOnUpdateRefused && !AppRuleRepository.GetById(uwpId)!.IsBlocked, "A block on an existing Package Rule should be refused");
            var duplicateRefused = false;
            try { AppRuleRepository.Insert(RuleMatchType.Package, "microsoft.windowsnotepad_8wekyb3d8bbwe", AppCategory.Games, null); }
            catch (InvalidOperationException) { duplicateRefused = true; }
            Debug.Assert(duplicateRefused, "A duplicate family name in another letter case should be refused");
            var pathRefused = false;
            try { AppRuleRepository.Insert(RuleMatchType.Package, @"C:\Program Files\WindowsApps\Microsoft.X_8wekyb3d8bbwe", AppCategory.Games, null); }
            catch (ArgumentException) { pathRefused = true; }
            Debug.Assert(pathRefused, "A Package Rule with a path should be refused");

            // A second start: no new rebuild, no second default, and a deleted default stays deleted.
            var calculator = AppRuleRepository.GetAll().Single(r => r.Pattern == "Microsoft.WindowsCalculator_8wekyb3d8bbwe");
            Debug.Assert(AppRuleRepository.Delete(calculator.Id), "The default Package Rule for Calculator should be deleted");
            var sqlBefore = TableSql(oldDir);
            var countBefore = AppRuleRepository.GetAll().Count;
            DatabaseManager.Initialize();
            DatabaseManager.Initialize();
            Debug.Assert(TableSql(oldDir) == sqlBefore, "A second start should not rebuild the table again");
            Debug.Assert(AppRuleRepository.GetAll().Count == countBefore, "A second start should add no rule");
            Debug.Assert(AppRuleRepository.GetAll().All(r => r.Pattern != "Microsoft.WindowsCalculator_8wekyb3d8bbwe"),
                "A deleted default Package Rule should stay deleted");
            Debug.Assert(CategoryConfigCache.Current.Resolver.Resolve(
                    @"C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_11.2410.0.0_x64__8wekyb3d8bbwe\CalculatorApp.exe").Category == AppCategory.Unknown,
                "Without its rule, Calculator should be in Unknown");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, mainDir);
            SqliteConnection.ClearAllPools();
            CategoryConfigCache.Invalidate();
            try { Directory.Delete(oldDir, true); } catch { }
        }
    }

    private static string TableSql(string dir)
    {
        using var c = new SqliteConnection($"Data Source={Path.Combine(dir, "data.db")};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table' AND name = 'app_rules'";
        return (string)cmd.ExecuteScalar()!;
    }
}
