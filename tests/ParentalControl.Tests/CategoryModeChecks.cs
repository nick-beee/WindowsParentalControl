using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Services;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Service;
using ParentalControl.Service.ServerSync;

/// <summary>Self-checks of change category-allow-deny, tasks 2.1 to 2.4, 3.1 and 3.3. A failed Debug.Assert stops the run.</summary>
internal static class CategoryModeChecks
{
    private static readonly Serilog.ILogger Logger = new Serilog.LoggerConfiguration().CreateLogger();

    public static void Run()
    {
        WithDatabase(null, CheckNewDatabase);
        WithDatabase(V174Rows("('file','firefox.exe','Unknown',NULL,NULL,1,@t,1)", "('file','chrome.exe','Unknown',NULL,NULL,1,@t,1)"), CheckUntouchedBrowsers);
        WithDatabase(V174Rows("('file','firefox.exe','Unknown',NULL,NULL,1,@t,0)", "('file','chrome.exe','Video',60,90,1,@t,1)"), CheckChangedBrowsers);
        WithDatabase(null, CheckFourColumns);
        WithDatabase(null, CheckOlderVersionRow);
        WithDatabase(null, CheckApply);
        CheckEnforcement();
        Console.WriteLine("✅ Category Modes and Rule Exceptions (category-allow-deny) Passed.");
    }

    // ── 2.1, 2.2: the migration ──

    private static void CheckNewDatabase()
    {
        var browsers = AppRuleRepository.GetAllRows().Where(r => CategoryDefaults.IsBlockedBrowser(r.Rule.MatchType, r.Rule.Pattern)).ToList();
        Debug.Assert(browsers.Count == 15 && browsers.All(r => r.IsDefault && r.Rule is { Category: AppCategory.Browser, Exception: RuleException.Inherit }),
            "2.2: a new database should have 15 rules in Browser with inherit");
        Debug.Assert(CategoryRepository.GetModes()[AppCategory.Browser] == CategoryMode.Blocked
                     && CategoryRepository.GetModes().Where(m => m.Key != AppCategory.Browser).All(m => m.Value == CategoryMode.Allowed),
            "2.2: in a new database only Browser should be Blocked");
        Debug.Assert(CategoryRepository.GetLimits()[AppCategory.Browser].IsNone, "2.2: Browser should have no Category Limit");
        Debug.Assert(AppRuleRepository.GetAll().Count(r => EffectiveBlock.Of(r, CategoryRepository.GetModes())) == 15, "2.2: only the 15 browsers should be blocked");
        Debug.Assert(!string.IsNullOrEmpty(SettingsRepository.Get(CategoryRepository.KeyCategoryModesMigrated)), "2.2: the migration key should be set");
    }

    private static void CheckUntouchedBrowsers()
    {
        foreach (var (table, column) in new[] { ("app_categories", "mode"), ("app_rules", "app_category"), ("app_rules", "exception") })
            Debug.Assert(Scalar($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}'") == 1, $"2.1: the column {table}.{column} should exist");

        foreach (var name in new[] { "firefox.exe", "chrome.exe" })
        {
            Debug.Assert(Rule(name) is { Category: AppCategory.Browser, Exception: RuleException.Inherit }, $"2.2: {name} should move to Browser with inherit");
            Debug.Assert(Columns(name) == ("Unknown", 1, "Browser", "inherit"), $"2.1: {name} should keep its old columns: {Columns(name)}");
        }
        CheckParentRules();
        CheckSecondStart();
    }

    private static void CheckChangedBrowsers()
    {
        var resolver = CategoryConfigCache.Current.Resolver;
        Debug.Assert(Rule("firefox.exe") is { Category: AppCategory.Unknown, Exception: RuleException.Inherit } && Columns("firefox.exe") == ("Unknown", 0, "Unknown", "inherit"),
            "2.2: the unblocked firefox.exe should stay in Unknown");
        Debug.Assert(!resolver.Resolve(@"C:\F\firefox.exe").IsBlocked, "2.2: firefox.exe should stay free");
        Debug.Assert(Rule("chrome.exe") is { Category: AppCategory.Video, Exception: RuleException.Block } chrome && chrome.AppLimit == new DailyLimit(60, 90),
            "2.2: chrome.exe in Video should keep Video, its App Limit and its block");
        Debug.Assert(resolver.Resolve(@"C:\C\chrome.exe").IsBlocked, "2.2: chrome.exe should stay blocked");
        CheckParentRules();
        CheckSecondStart();
    }

    /// <summary>The other rules and the limits of <see cref="V174Rows"/>: nothing may get lost.</summary>
    private static void CheckParentRules()
    {
        Debug.Assert(Rule("roblox.exe") is { Category: AppCategory.Games, Exception: RuleException.Block } && Columns("roblox.exe") == ("Games", 1, "Games", "block"),
            "2.2: a block of the parent should stay a block");
        Debug.Assert(Rule("minecraft.exe") is { Category: AppCategory.Games, Exception: RuleException.Inherit } game && game.AppLimit == new DailyLimit(30, 45),
            "2.2: an App Limit of the parent should stay");
        var limits = CategoryRepository.GetLimits();
        Debug.Assert(limits[AppCategory.Games] == new DailyLimit(90, 180) && limits[AppCategory.Unknown] == new DailyLimit(45, 60) && limits[AppCategory.Browser].IsNone,
            "2.2: the Category Limits of the parent should stay");
        Debug.Assert(AppRuleRepository.GetAll().All(r => r.Pattern != "opera.exe"), "2.2: a deleted default rule should stay deleted");
    }

    private static void CheckSecondStart()
    {
        // A choice of the parent after the migration survives the next start.
        CategoryRepository.SetMode(AppCategory.Browser, CategoryMode.Allowed);
        var before = AppRuleRepository.GetAll();
        DatabaseManager.Initialize();
        Debug.Assert(AppRuleRepository.GetAll().SequenceEqual(before), "2.2: a second start should change no rule");
        Debug.Assert(CategoryRepository.GetModes()[AppCategory.Browser] == CategoryMode.Allowed, "2.2: a second start should keep the modes");
    }

    // ── 2.3: the four columns ──

    private static void CheckFourColumns()
    {
        var id = AppRuleRepository.Insert(RuleMatchType.File, "cad1.exe", AppCategory.Games, null, RuleException.Block);
        Debug.Assert(Columns("cad1.exe") == ("Games", 1, "Games", "block"), "2.3: insert with block: " + Columns("cad1.exe"));
        AppRuleRepository.Update(id, RuleMatchType.File, "cad1.exe", AppCategory.Browser, null, RuleException.Inherit);
        Debug.Assert(Columns("cad1.exe") == ("Unknown", 1, "Browser", "inherit"), "2.3: a change to Browser: " + Columns("cad1.exe"));
        AppRuleRepository.Update(id, RuleMatchType.File, "cad1.exe", AppCategory.Browser, null, RuleException.Allow);
        Debug.Assert(Columns("cad1.exe") == ("Unknown", 0, "Browser", "allow"), "2.3: an allow in Browser: " + Columns("cad1.exe"));
        AppRuleRepository.Update(id, RuleMatchType.File, "cad1.exe", AppCategory.Browser, new DailyLimit(5, 5));
        Debug.Assert(Rule("cad1.exe").Exception == RuleException.Allow, "2.3: an update without an exception should keep it");

        var gameId = AppRuleRepository.Insert(RuleMatchType.File, "cad2.exe", AppCategory.Games, null);
        Debug.Assert(Columns("cad2.exe") == ("Games", 0, "Games", "inherit"), "2.3: insert without an exception: " + Columns("cad2.exe"));
        CategoryRepository.SetMode(AppCategory.Games, CategoryMode.Blocked);
        Debug.Assert(Columns("cad2.exe") == ("Games", 1, "Games", "inherit"), "2.3: Games Blocked should set the block of an inherit rule: " + Columns("cad2.exe"));
        Debug.Assert(Rule("cad2.exe").Exception == RuleException.Inherit, "2.3: the rule should still inherit");
        CategoryRepository.SetMode(AppCategory.Games, CategoryMode.Allowed);
        Debug.Assert(Columns("cad2.exe") == ("Games", 0, "Games", "inherit"), "2.3: Games Allowed should remove it: " + Columns("cad2.exe"));
        CategoryRepository.SetMode(AppCategory.Browser, CategoryMode.Allowed);
        Debug.Assert(Columns("chrome.exe") == ("Unknown", 0, "Browser", "inherit"), "2.3: Browser Allowed: " + Columns("chrome.exe"));
        CategoryRepository.SetMode(AppCategory.Browser, CategoryMode.Blocked);
        Debug.Assert(Columns("chrome.exe") == ("Unknown", 1, "Browser", "inherit"), "2.3: Browser Blocked: " + Columns("chrome.exe"));

        AppRuleRepository.Delete(gameId);
        Debug.Assert(Scalar("SELECT COUNT(*) FROM app_rules WHERE pattern = 'cad2.exe'") == 0, "2.3: a deleted rule should leave no row");

        foreach (var category in new[] { AppCategory.System, AppCategory.Unknown })
        {
            var refused = false;
            try { CategoryRepository.SetMode(category, CategoryMode.Blocked); }
            catch (ArgumentException) { refused = true; }
            Debug.Assert(refused && CategoryRepository.GetModes()[category] == CategoryMode.Allowed, $"2.3: {category} should never be Blocked");
        }
    }

    private static void CheckOlderVersionRow()
    {
        // v1.7.4 after a rollback: the parent changes category and is_blocked; it does not know the other columns.
        AppRuleRepository.Insert(RuleMatchType.File, "cad3.exe", AppCategory.Games, null, RuleException.Block);
        AppRuleRepository.Insert(RuleMatchType.File, "cad4.exe", AppCategory.Games, null);
        Sql("UPDATE app_rules SET is_blocked = 0 WHERE pattern = 'cad3.exe'");
        Sql("UPDATE app_rules SET category = 'Video', is_blocked = 1 WHERE pattern = 'cad4.exe'");
        Sql("UPDATE app_rules SET is_blocked = 0 WHERE pattern = 'firefox.exe'");
        Sql("""
            INSERT INTO app_rules (match_type, pattern, category, is_default, created_at, is_blocked)
            VALUES ('file', 'cad5.exe', 'Unknown', 0, '2026-12-01T00:00:00Z', 1)
            """);
        CategoryConfigCache.Invalidate();
        Debug.Assert(Rule("cad3.exe") is { Category: AppCategory.Games, Exception: RuleException.Inherit }, "2.3: a block that v1.7.4 removed should be gone");
        Debug.Assert(Rule("cad4.exe") is { Category: AppCategory.Video, Exception: RuleException.Block }, "2.3: a category and a block of v1.7.4 should win");
        Debug.Assert(Rule("cad5.exe") is { Category: AppCategory.Unknown, Exception: RuleException.Block }, "2.3: a rule of v1.7.4 should have its block");
        Debug.Assert(Rule("firefox.exe") is { Category: AppCategory.Unknown, Exception: RuleException.Inherit }
                     && !CategoryConfigCache.Current.Resolver.Resolve(@"C:\F\firefox.exe").IsBlocked, "2.3: a browser that v1.7.4 unblocked should be free");
        Debug.Assert(Rule("chrome.exe") is { Category: AppCategory.Browser, Exception: RuleException.Inherit }, "2.3: an unchanged row should keep its truth columns");

        // A mode change writes the truth columns of each row, so the values of v1.7.4 stay.
        CategoryRepository.SetMode(AppCategory.Video, CategoryMode.Blocked);
        Debug.Assert(Columns("cad4.exe") == ("Video", 1, "Video", "block") && Columns("cad5.exe") == ("Unknown", 1, "Unknown", "block"),
            $"2.3: a mode change should repair the rows: {Columns("cad4.exe")} {Columns("cad5.exe")}");

        // v1.7.4 deletes the row Browser at the apply of a revision: Browser is then Blocked again.
        CategoryRepository.SetMode(AppCategory.Browser, CategoryMode.Allowed);
        Sql("DELETE FROM app_categories WHERE category = 'Browser'");
        Debug.Assert(CategoryRepository.GetModes()[AppCategory.Browser] == CategoryMode.Blocked, "2.3: without its row, Browser should be Blocked");
    }

    // ── 2.4: the Policy Revision ──

    private static void CheckApply()
    {
        const string device = "dev-cad";
        var sync = new ServerPolicySync(new BreakEnforcer(Logger), Logger);
        ServerLinkRepository.Save(new ServerLink("https://cad.test", device, new byte[] { 1 }, null));
        try
        {
            void Apply(long number, IReadOnlyList<PolicyAppCategory> categories, params PolicyAppRule[] rules) =>
                sync.Apply(new PolicyRevisionDocument(device, number, DateTimeOffset.UtcNow,
                    new PolicyContent([], categories, rules, new Dictionary<string, string>(), [])));

            Apply(1,
                [new PolicyAppCategory("Games", 60, 90, "blocked"), new PolicyAppCategory("Browser", 30, 40, "allowed"), new PolicyAppCategory("System", null, null, "allowed")],
                new PolicyAppRule("file", "cada.exe", "Games", null, null, false, false, "allow"),
                new PolicyAppRule("file", "cadb.exe", "Games", null, null, false, true, "inherit"),
                new PolicyAppRule("file", "chrome.exe", "Browser", null, null, true, false, "inherit"));
            var modes = CategoryRepository.GetModes();
            Debug.Assert(modes[AppCategory.Games] == CategoryMode.Blocked && modes[AppCategory.Browser] == CategoryMode.Allowed, "2.4: the modes of the revision should apply");
            Debug.Assert(CategoryRepository.GetLimits()[AppCategory.Browser] == new DailyLimit(30, 40), "2.4: the Category Limit of Browser should apply");
            Debug.Assert(Columns("cada.exe") == ("Games", 0, "Games", "allow") && Columns("cadb.exe") == ("Games", 1, "Games", "inherit")
                         && Columns("chrome.exe") == ("Unknown", 0, "Browser", "inherit"), "2.4: the four columns after the apply");

            var content = PolicyContentReader.Read(ControlTime.Current.Today);
            Debug.Assert(content.AppCategories.Single(c => c.Category == "Games").Mode == "blocked" && content.AppCategories.Single(c => c.Category == "Browser").Mode == "allowed"
                         && content.AppRules.Single(r => r.Pattern == "cada.exe") is { Exception: "allow", IsBlocked: false }
                         && content.AppRules.Single(r => r.Pattern == "cadb.exe") is { Exception: "inherit", IsBlocked: true }, "2.4: the reader should give the modes and the exceptions");

            // An older server: no mode, no exception, no category Browser. The stored modes and the limit of Browser stay.
            Apply(2, [new PolicyAppCategory("Games", 70, 100), new PolicyAppCategory("System", null, null)],
                new PolicyAppRule("file", "cada.exe", "Games", null, null, false, true), new PolicyAppRule("file", "cadb.exe", "Games", null, null, false, false));
            modes = CategoryRepository.GetModes();
            Debug.Assert(modes[AppCategory.Games] == CategoryMode.Blocked && modes[AppCategory.Browser] == CategoryMode.Allowed, "2.4: a revision without modes should keep the stored modes");
            Debug.Assert(CategoryRepository.GetLimits()[AppCategory.Games] == new DailyLimit(70, 100) && CategoryRepository.GetLimits()[AppCategory.Browser] == new DailyLimit(30, 40),
                "2.4: a revision without Browser should keep its Category Limit");
            Debug.Assert(Rule("cada.exe").Exception == RuleException.Block && Rule("cadb.exe").Exception == RuleException.Inherit,
                "2.4: isBlocked true should read as block and false as inherit");
        }
        finally
        {
            ServerLinkRepository.Delete();
        }
    }

    // ── 3.1, 3.3: the enforcement, on the database of the main checks ──

    private static void CheckEnforcement()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ParentalControlCad_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "cadgame.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        var ruleId = AppRuleRepository.Insert(RuleMatchType.File, "cadgame.exe", AppCategory.Games, new DailyLimit(60, 60));
        var limitBefore = CategoryRepository.GetLimits()[AppCategory.Games];
        var tracker = new SessionTracker(Logger);
        var enforcer = new CategoryEnforcer(tracker, new ForegroundHistory(), new TelegramBotService(Logger), Logger);
        using var blocks = new BlockEnforcer(enforcer, tracker, Logger);
        var started = new List<Process>();
        SessionProcess Start()
        {
            var process = Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
            started.Add(process);
            var (path, start) = ProcessControl.QueryPathAndStart(process.Id);
            return new SessionProcess(process.Id, start!.Value, path, 1, false);
        }
        try
        {
            var running = Start();
            Debug.Assert(blocks.Decide(running, true, CategoryConfigCache.Current) == BlockDecision.Ignore, "3.1: a game of an Allowed category should run");
            var resolution = CategoryConfigCache.Current.Resolver.Resolve(exe);
            var usage = new Dictionary<AppCategory, int> { [AppCategory.Games] = 56 };
            bool AppWarning() => CategoryConfigCache.Current.Calculator.Evaluate(ControlTime.Current.Today, usage, 0)
                .DueWarnings([CategoryConfigCache.Current.Resolver.Resolve(exe)]).Any(s => s.Rule?.Id == ruleId);
            Debug.Assert(resolution.Rule?.Id == ruleId && AppWarning(), "3.3: an App Limit with 4 minutes left should give a warning");

            Thread.Sleep(50);
            CategoryRepository.SetMode(AppCategory.Games, CategoryMode.Blocked);
            var config = CategoryConfigCache.Current;
            Debug.Assert(config.BuiltUtc > running.StartTimeUtc, "3.1: the mode change should move the block epoch");
            Debug.Assert(blocks.Decide(running, true, config) == BlockDecision.Suspend, "3.1: a running game should be suspended, never closed");
            Debug.Assert(!AppWarning(), "3.3: a blocked program should give no App Limit warning");

            Thread.Sleep(50);
            var second = Start();
            Debug.Assert(blocks.Decide(second, true, CategoryConfigCache.Current) == BlockDecision.Close, "3.1: a new start of the game should be closed");
            Debug.Assert(blocks.Decide(second, false, CategoryConfigCache.Current) == BlockDecision.Ignore, "3.1: the block should not apply to an adult");

            // The exception "allow" wins over the mode.
            AppRuleRepository.Update(ruleId, RuleMatchType.File, "cadgame.exe", AppCategory.Games, new DailyLimit(60, 60), RuleException.Allow);
            Debug.Assert(blocks.Decide(second, true, CategoryConfigCache.Current) == BlockDecision.Ignore && AppWarning(), "3.1: an allowed game of a Blocked category should run");
            Debug.Assert(started.All(p => !p.HasExited), "3.1: no check should close a program");
        }
        finally
        {
            foreach (var process in started)
            {
                try { process.Kill(); process.WaitForExit(5000); } catch (InvalidOperationException) { }
                process.Dispose();
            }
            CategoryRepository.SetMode(AppCategory.Games, CategoryMode.Allowed);
            Debug.Assert(CategoryRepository.GetLimits()[AppCategory.Games] == limitBefore, "3.1: a mode change should keep the Category Limit");
            AppRuleRepository.Delete(ruleId);
            try { Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // ── Helpers ──

    private static AppRule Rule(string pattern) =>
        AppRuleRepository.GetAll().Single(r => string.Equals(r.Pattern, pattern, StringComparison.OrdinalIgnoreCase));

    private static (string Category, long Blocked, string AppCategory, string Exception) Columns(string pattern)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT category, is_blocked, app_category, exception FROM app_rules WHERE pattern = @p";
        cmd.Parameters.AddWithValue("@p", pattern);
        using var reader = cmd.ExecuteReader();
        Debug.Assert(reader.Read(), $"The rule {pattern} should exist");
        return (reader.GetString(0), reader.GetInt64(1), reader.IsDBNull(2) ? "" : reader.GetString(2), reader.IsDBNull(3) ? "" : reader.GetString(3));
    }

    private static void Sql(string sql)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static long Scalar(string sql)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>The category tables of v1.7.4 with changed limits, two rules of the parent and the given browser rules.</summary>
    private static string V174Rows(params string[] browserRows) => $"""
        CREATE TABLE app_settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE app_categories (category TEXT PRIMARY KEY, weekday_minutes INTEGER NULL, weekend_minutes INTEGER NULL);
        CREATE TABLE app_rules (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            match_type TEXT NOT NULL CHECK (match_type IN ('file', 'folder', 'package')),
            pattern TEXT NOT NULL, category TEXT NOT NULL,
            weekday_minutes INTEGER NULL, weekend_minutes INTEGER NULL,
            is_default INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL, is_blocked INTEGER NOT NULL DEFAULT 0,
            UNIQUE (match_type, pattern COLLATE NOCASE));
        INSERT INTO app_settings (key, value) VALUES ('categories_seeded', @t), ('blocked_defaults_seeded', @t), ('package_defaults_seeded', @t);
        INSERT INTO app_categories VALUES ('Games', 90, 180), ('Video', NULL, NULL), ('Social', 30, 30), ('Study', NULL, NULL),
            ('Creative', NULL, NULL), ('System', NULL, NULL), ('Unknown', 45, 60);
        INSERT INTO app_rules (match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked) VALUES
            ('file', 'roblox.exe', 'Games', NULL, NULL, 0, @t, 1),
            ('file', 'minecraft.exe', 'Games', 30, 45, 0, @t, 0),
            {string.Join(",\n            ", browserRows)};
        """;

    /// <summary>Runs a check on its own data folder; <paramref name="seedSql"/> makes the database of an older version first.</summary>
    private static void WithDatabase(string? seedSql, Action check)
    {
        const string envName = "PARENTAL_CONTROL_DATA_DIR";
        var mainDir = Environment.GetEnvironmentVariable(envName);
        var dir = Path.Combine(Path.GetTempPath(), "ParentalControlModes_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Environment.SetEnvironmentVariable(envName, dir);
            if (seedSql is not null)
            {
                using var connection = new SqliteConnection($"Data Source={Path.Combine(dir, "data.db")};Pooling=False");
                connection.Open();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = seedSql;
                cmd.Parameters.AddWithValue("@t", "2026-12-01T00:00:00Z");
                cmd.ExecuteNonQuery();
            }
            DatabaseManager.Initialize();
            CategoryConfigCache.Invalidate();
            check();
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, mainDir);
            SqliteConnection.ClearAllPools();
            CategoryConfigCache.Invalidate();
            ServerMode.IsServerModeNow();
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
