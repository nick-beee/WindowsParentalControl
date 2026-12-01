using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ParentalControl.Core.Data;
using ParentalControl.Service;

/// <summary>
/// Self-checks of change app-identity (tasks 2.1, 2.2 and 2.3): the new App Usage tables and their one-time copy, the
/// rows per exe name and App Name, the retention and the user delete, and the App Name lookup of the service.
/// Program.cs calls them; a failed Debug.Assert stops the run.
/// </summary>
internal static class AppIdentityChecks
{
    private const string BeachBuggy = @"C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe";
    private const string OtherGame = @"C:\Program Files\Epic Games\OtherGame\Game_x64.exe";

    public static void Run()
    {
        CheckTwoGamesWithTheSameExeName();
        CheckRetentionAndUserDelete();
        CheckLookup();
        CheckUpgrade();
        Console.WriteLine("✅ App Name and App Usage per App Name (app-identity) Passed.");
    }

    // Task 2.2, scenario "Two games with the same exe name".
    private static void CheckTwoGamesWithTheSameExeName()
    {
        var kid = UserRepository.Upsert("S-1-5-21-424242-1-1-1001", "IdentityKid", true);
        var day = new DateOnly(2031, 3, 4);
        AppUsageRepository.ResetAccumulators();
        // 20 minutes and 10 minutes in 20-second samples, mixed: each pair has its own accumulator.
        for (var i = 0; i < 60; i++)
        {
            AppUsageRepository.AddSeconds(kid.Id, day, "Game_x64.exe", "Beach Buggy Racing 2", BeachBuggy, "Beach Buggy Racing 2: Island Adventure", 20, hour: 15);
            if (i % 2 == 0)
                AppUsageRepository.AddSeconds(kid.Id, day, "game_x64.exe", "OtherGame", OtherGame, "Other", 20, hour: 15);
        }

        var rows = AppUsageRepository.GetForUserAndDate(kid.Id, day);
        Debug.Assert(rows.Count == 2, $"2.2: two games with the same exe name should give two rows, got {rows.Count}");
        var beach = rows.Single(r => r.AppName == "Beach Buggy Racing 2");
        var other = rows.Single(r => r.AppName == "OtherGame");
        Debug.Assert(beach.Minutes == 20 && beach.ProcessName == "Game_x64.exe" && beach.ExePath == BeachBuggy
                     && beach.WindowTitle == "Beach Buggy Racing 2: Island Adventure", "2.2: the Beach Buggy row should have 20 minutes, its path and its title");
        Debug.Assert(other.Minutes == 10 && other.ExePath == OtherGame, "2.2: the OtherGame row should have 10 minutes and its path");

        var range = AppUsageRepository.GetUsageForRange(kid.Id, day.AddDays(-6), day);
        Debug.Assert(range.Count == 2 && range[0].AppName == "Beach Buggy Racing 2" && range[0].Minutes == 20 && range[0].ExePath == BeachBuggy
                     && range[1].AppName == "OtherGame" && range[1].Minutes == 10, "2.2: the range should keep the two rows, the largest first");
        Debug.Assert(AppUsageRepository.GetHourlyDistribution(kid.Id, day, day)[15] == 30, "2.2: the hour should have the 30 minutes of both games");

        // An empty path never replaces a known one; the exe name ignores case.
        AppUsageRepository.AddMinutes(kid.Id, day, "GAME_X64.EXE", "Beach Buggy Racing 2", "", "", 1, hour: 16);
        var after = AppUsageRepository.GetForUserAndDate(kid.Id, day).Single(r => r.AppName == "Beach Buggy Racing 2");
        Debug.Assert(after.Minutes == 21 && after.ExePath == BeachBuggy, "2.2: an empty path should keep the last known path");
    }

    // Task 2.2: the retention of 30 days and the user delete clean the new and the old tables.
    private static void CheckRetentionAndUserDelete()
    {
        var sid = "S-1-5-21-424242-1-1-1002";
        var kid = UserRepository.Upsert(sid, "RetentionKid", true);
        var today = new DateOnly(2031, 3, 10);
        var old = today.AddDays(-DatabaseManager.RetentionDays - 1);
        AppUsageRepository.AddMinutes(kid.Id, old, "old.exe", "Old Game", @"C:\Games\Old\old.exe", "", 5, hour: 10);
        AppUsageRepository.AddMinutes(kid.Id, today, "new.exe", "New Game", @"C:\Games\New\new.exe", "", 7, hour: 10);
        Sql("INSERT INTO app_usage (user_id, date, process_name, window_title, minutes) VALUES (@u, @d, 'legacy.exe', '', 3)", ("@u", kid.Id), ("@d", Date(old)));
        Sql("INSERT INTO app_activity_hourly (user_id, date, hour, process_name, minutes) VALUES (@u, @d, 9, 'legacy.exe', 3)", ("@u", kid.Id), ("@d", Date(old)));

        var deleted = AppUsageRepository.DeleteOlderThan(today.AddDays(-DatabaseManager.RetentionDays));
        Debug.Assert(deleted >= 2, $"2.2: the retention should delete the old day rows of both tables, deleted {deleted}");
        foreach (var table in new[] { "app_usage_named", "app_activity_named", "app_usage", "app_activity_hourly" })
            Debug.Assert(Count(table, kid.Id, Date(old)) == 0, $"2.2: the retention should clean {table}");
        Debug.Assert(AppUsageRepository.GetForUserAndDate(kid.Id, today).Single().Minutes == 7, "2.2: the retention should keep the rows of today");

        Sql("INSERT INTO app_usage (user_id, date, process_name, window_title, minutes) VALUES (@u, @d, 'legacy.exe', '', 3)", ("@u", kid.Id), ("@d", Date(today)));
        UserRepository.DeleteBySid(sid);
        foreach (var table in new[] { "app_usage_named", "app_activity_named", "app_usage", "app_activity_hourly" })
            Debug.Assert(Count(table, kid.Id, null) == 0, $"2.2: the user delete should clean {table}");
    }

    // Task 2.3: the App Name lookup of the service against real files.
    private static void CheckLookup()
    {
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
        var product = FileVersionInfo.GetVersionInfo(notepad).ProductName;
        var notepadName = AppNameLookup.Get(notepad);
        Debug.Assert(!string.IsNullOrWhiteSpace(product) && notepadName == ParentalControl.Domain.Categories.AppNameResolver.Clean(product),
            $"2.3: notepad.exe should get its ProductName '{product}', got '{notepadName}'");
        Debug.Assert(AppNameLookup.Get(notepad.ToUpperInvariant()) == notepadName, "2.3: the cache key should ignore case");

        var root = Path.Combine(Path.GetTempPath(), "ParentalControlAppName_" + Guid.NewGuid().ToString("N"));
        try
        {
            var gameFolder = Path.Combine(root, "steamapps", "common", "Test Game");
            Directory.CreateDirectory(gameFolder);
            var copy = Path.Combine(gameFolder, "Game_x64.exe");
            File.Copy(notepad, copy);
            var watch = Stopwatch.StartNew();
            var name = AppNameLookup.Get(copy);
            watch.Stop();
            Debug.Assert(name == "Test Game", $"2.3: the folder name should win over the ProductName, got '{name}'");
            Console.WriteLine($"App Name lookup of a new exe: {watch.Elapsed.TotalMilliseconds:F1} ms");

            var missing = Path.Combine(root, "missing", "nothing.exe");
            var missingName = "x";
            var threw = false;
            try { missingName = AppNameLookup.Get(missing); }
            catch (Exception) { threw = true; }
            Debug.Assert(!threw && missingName == "", "2.3: a path that does not exist should give no App Name and no exception");
            Debug.Assert(AppNameLookup.Get(null) == "" && AppNameLookup.Get("relative.exe") == "", "2.3: a null or relative path should give no App Name");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (Exception) { }
        }

        var uris = AppNameLookup.ResourceUris("ms-resource:AppStoreName", "Microsoft.WindowsCalculator").ToList();
        Debug.Assert(uris.SequenceEqual(["ms-resource:AppStoreName", "ms-resource://Microsoft.WindowsCalculator/Resources/AppStoreName"]),
            "2.3: a bare resource key should also be tried in the full form: " + string.Join(", ", uris));
        Debug.Assert(AppNameLookup.ResourceUris("ms-resource://X/Resources/Y", "X").Count() == 1, "2.3: a full resource URI should be tried as it is only");
    }

    // Task 2.1: the old rows go one time into the new tables, after the repair of the inflated rows.
    private static void CheckUpgrade()
    {
        const string envName = "PARENTAL_CONTROL_DATA_DIR";
        var mainDir = Environment.GetEnvironmentVariable(envName);
        var oldDir = Path.Combine(Path.GetTempPath(), "ParentalControlAppUsage_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(oldDir);
        try
        {
            Environment.SetEnvironmentVariable(envName, oldDir);
            DatabaseManager.Initialize();
            var kid = UserRepository.Upsert("S-1-5-21-424242-1-1-1003", "UpgradeKid", true);
            var day = "2031-03-05";

            // The state of a database of the previous version: rows in the old tables only, and no copy mark.
            Sql("""
                DELETE FROM app_settings WHERE key = 'app_usage_named_copied';
                DELETE FROM app_usage_named; DELETE FROM app_activity_named;
                INSERT INTO app_usage (user_id, date, process_name, window_title, minutes) VALUES
                    (@u, @d, 'Minecraft.exe', 'Minecraft', 30),
                    (@u, @d, 'minecraft.exe', '', 12),
                    (@u, @d, 'legacy_inflated.exe', 'Legacy Game', 180);
                INSERT INTO app_activity_hourly (user_id, date, hour, process_name, minutes) VALUES
                    (@u, @d, 14, 'Minecraft.exe', 30),
                    (@u, @d, 14, 'minecraft.exe', 12),
                    (@u, @d, 9, 'legacy_inflated.exe', 180);
                """, ("@u", kid.Id), ("@d", day));

            DatabaseManager.Initialize();
            DatabaseManager.Initialize(); // a second start copies nothing again

            var date = DateOnly.Parse(day);
            var rows = AppUsageRepository.GetForUserAndDate(kid.Id, date);
            Debug.Assert(rows.Count == 2, $"2.1: the case pair should become one row, got {rows.Count} rows");
            var minecraft = rows.Single(r => r.ProcessName.Equals("minecraft.exe", StringComparison.OrdinalIgnoreCase));
            Debug.Assert(minecraft.Minutes == 42 && minecraft.AppName == "" && minecraft.ExePath == "" && minecraft.WindowTitle == "Minecraft",
                $"2.1: each minute of the case pair should be in the new table one time (42), got {minecraft.Minutes}");
            var inflated = rows.Single(r => r.ProcessName == "legacy_inflated.exe");
            Debug.Assert(inflated.Minutes == 60, $"2.1: the repair of the inflated rows should run before the copy (60), got {inflated.Minutes}");
            var hours = AppUsageRepository.GetHourlyDistribution(kid.Id, date, date);
            Debug.Assert(hours[14] == 42 && hours[9] == 60, $"2.1: the hourly rows should be copied one time (42 and 60), got {hours[14]} and {hours[9]}");
            Debug.Assert(Count("app_usage", kid.Id, day) == 3 && Count("app_activity_hourly", kid.Id, day) == 3,
                "2.1: the old tables should stay unchanged for a downgrade");
            Debug.Assert(SettingsRepository.Get(DatabaseManager.AppUsageNamedCopiedKey) != "", "2.1: the copy should be marked as done");

            // A new write after the copy adds to the copied row of the same exe name and no App Name.
            AppUsageRepository.AddMinutes(kid.Id, date, "MINECRAFT.EXE", "", @"C:\Games\Minecraft.exe", "", 3, hour: 14);
            Debug.Assert(AppUsageRepository.GetForUserAndDate(kid.Id, date).Single(r => r.ProcessName.Equals("minecraft.exe", StringComparison.OrdinalIgnoreCase)).Minutes == 45,
                "2.1: a new write should add to the copied row");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, mainDir);
            SqliteConnection.ClearAllPools();
            CategoryConfigCache.Invalidate();
            try { Directory.Delete(oldDir, recursive: true); } catch (Exception) { }
        }
    }

    private static string Date(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static long Count(string table, int userId, string? date)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table} WHERE user_id = @u" + (date is null ? "" : " AND date = @d");
        cmd.Parameters.AddWithValue("@u", userId);
        if (date is not null)
            cmd.Parameters.AddWithValue("@d", date);
        return (long)cmd.ExecuteScalar()!;
    }

    private static void Sql(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }
}
