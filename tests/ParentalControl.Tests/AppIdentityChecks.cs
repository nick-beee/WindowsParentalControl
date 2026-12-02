using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ParentalControl.Core.Data;
using ParentalControl.Domain.PolicySync;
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
        CheckCopyRace();
        CheckUploadCap();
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

        // 6.6: as SYSTEM only the resources.pri form resolves, so it comes after the forms with the full package name.
        const string folder = @"C:\Program Files\WindowsApps\Microsoft.Paint_11.1_x64__8wekyb3d8bbwe\";
        var sources = AppNameLookup.IndirectSources(folder, "ms-resource:AppName", "Microsoft.Paint", _ => true).ToList();
        Debug.Assert(sources.SequenceEqual([
                "@{Microsoft.Paint_11.1_x64__8wekyb3d8bbwe?ms-resource:AppName}",
                "@{Microsoft.Paint_11.1_x64__8wekyb3d8bbwe?ms-resource://Microsoft.Paint/Resources/AppName}",
                @"@{C:\Program Files\WindowsApps\Microsoft.Paint_11.1_x64__8wekyb3d8bbwe\resources.pri?ms-resource:AppName}",
                @"@{C:\Program Files\WindowsApps\Microsoft.Paint_11.1_x64__8wekyb3d8bbwe\resources.pri?ms-resource://Microsoft.Paint/Resources/AppName}"]),
            "6.6: the resources.pri sources should follow the full-name sources: " + string.Join(", ", sources));
        Debug.Assert(AppNameLookup.IndirectSources(folder, "ms-resource:AppName", "Microsoft.Paint", _ => false).Count() == 2,
            "6.6: without a resources.pri file only the full-name sources should be tried");

        // 6.6: a real Store package of the VM resolves through its resources.pri (the form that works as SYSTEM).
        CheckStorePackageThroughPri();
    }

    private static void CheckStorePackageThroughPri()
    {
        var apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
        string[] packages;
        try { packages = Directory.GetDirectories(apps, "Microsoft.WindowsCalculator_*"); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { Console.WriteLine("  6.6: WindowsApps not readable, the resources.pri check is skipped"); return; }
        // A main package has an empty resource id ("__" in the name); a resource or bundle folder has its own resources.pri.
        var package = packages.FirstOrDefault(p => Path.GetFileName(p).Contains("__", StringComparison.Ordinal) && File.Exists(Path.Combine(p, "resources.pri")) && File.Exists(Path.Combine(p, "AppxManifest.xml")));
        if (package is null) { Console.WriteLine("  6.6: no Calculator package with resources.pri, the check is skipped"); return; }
        var pri = Path.Combine(package, "resources.pri");
        var name = AppNameLookup.LoadIndirectString($"@{{{pri}?ms-resource://Microsoft.WindowsCalculator/Resources/AppStoreName}}");
        Debug.Assert(!string.IsNullOrWhiteSpace(name) && !name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase),
            "6.6: the resources.pri form should resolve the Calculator name, got: " + (name ?? "null"));
        Console.WriteLine($"  6.6: Calculator through resources.pri: {name}");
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

    // Review of app-identity: the one-time copy and its mark are in one BEGIN IMMEDIATE transaction. Two processes that
    // start at the same time (the Admin app and the service at install) copy one time, and neither throws.
    private static void CheckCopyRace()
    {
        const string envName = "PARENTAL_CONTROL_DATA_DIR";
        var mainDir = Environment.GetEnvironmentVariable(envName);
        var raceDir = Path.Combine(Path.GetTempPath(), "ParentalControlCopyRace_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(raceDir);
        try
        {
            Environment.SetEnvironmentVariable(envName, raceDir);
            DatabaseManager.Initialize();
            var kid = UserRepository.Upsert("S-1-5-21-424242-1-1-1004", "RaceKid", true);
            var day = "2031-03-06";
            var date = DateOnly.Parse(day);
            void OldState() => Sql("""
                DELETE FROM app_settings WHERE key = 'app_usage_named_copied';
                DELETE FROM app_usage_named; DELETE FROM app_activity_named;
                DELETE FROM app_usage; DELETE FROM app_activity_hourly;
                INSERT INTO app_usage (user_id, date, process_name, window_title, minutes) VALUES
                    (@u, @d, 'Minecraft.exe', 'Minecraft', 30), (@u, @d, 'minecraft.exe', '', 12);
                INSERT INTO app_activity_hourly (user_id, date, hour, process_name, minutes) VALUES
                    (@u, @d, 14, 'Minecraft.exe', 30), (@u, @d, 14, 'minecraft.exe', 12);
                """, ("@u", kid.Id), ("@d", day));

            // 1. Another process holds the write lock and adds the mark after both calls passed the check without a
            //    lock. Both calls wait for the lock, find the mark, and copy nothing.
            OldState();
            using (var other = DatabaseManager.CreateConnection())
            {
                using var holder = other.BeginTransaction(deferred: false);
                using (var mark = other.CreateCommand())
                {
                    mark.Transaction = holder;
                    mark.CommandText = "INSERT INTO app_settings (key, value) VALUES (@key, 'other process')";
                    mark.Parameters.AddWithValue("@key", DatabaseManager.AppUsageNamedCopiedKey);
                    mark.ExecuteNonQuery();
                }
                var waiting = CopyInParallel(2);
                Thread.Sleep(500); // the two calls pass the check and wait for the lock (busy_timeout 5000 ms)
                holder.Commit();
                var results = Results(waiting);
                Debug.Assert(results.All(r => r == false), "review: a call that finds the mark of another process should copy nothing");
            }
            Debug.Assert(Count("app_usage_named", kid.Id, day) == 0, "review: the copy should not run after another process set the mark");

            // 2. Two calls at the same time without a mark: exactly one copies, each minute is copied one time.
            OldState();
            var copied = Results(CopyInParallel(2));
            Debug.Assert(copied.Count(r => r) == 1, $"review: exactly one of two parallel calls should copy, got {copied.Count(r => r)}");
            Debug.Assert(AppUsageRepository.GetForUserAndDate(kid.Id, date).Single().Minutes == 42,
                "review: two parallel calls should copy each minute one time (42)");
            Debug.Assert(AppUsageRepository.GetHourlyDistribution(kid.Id, date, date)[14] == 42, "review: the hourly rows should be copied one time (42)");

            // 3. Initialize two times more: no throw, nothing copied again.
            DatabaseManager.Initialize();
            DatabaseManager.Initialize();
            Debug.Assert(AppUsageRepository.GetForUserAndDate(kid.Id, date).Single().Minutes == 42, "review: a later start should copy nothing again");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, mainDir);
            SqliteConnection.ClearAllPools();
            CategoryConfigCache.Invalidate();
            try { Directory.Delete(raceDir, recursive: true); } catch (Exception) { }
        }

        static Task<bool>[] CopyInParallel(int count)
        {
            var barrier = new Barrier(count);
            return Enumerable.Range(0, count).Select(_ => Task.Factory.StartNew(() =>
            {
                using var connection = DatabaseManager.CreateConnection();
                barrier.SignalAndWait();
                return DatabaseManager.CopyAppUsageToNamedTablesIfNeeded(connection);
            }, TaskCreationOptions.LongRunning)).ToArray();
        }

        static bool[] Results(Task<bool>[] tasks)
        {
            try
            {
                Task.WaitAll(tasks, TimeSpan.FromSeconds(30));
            }
            catch (AggregateException e)
            {
                Debug.Assert(false, "review: a parallel copy should not throw: " + e.InnerException?.Message);
            }
            Debug.Assert(tasks.All(t => t.IsCompletedSuccessfully), "review: each parallel copy should end without an error");
            return tasks.Select(t => t.Result).ToArray();
        }
    }

    // Review of app-identity: the PC never sends a path over the server limit, so the server never refuses the whole batch.
    private static void CheckUploadCap()
    {
        var sid = "S-1-5-21-424242-1-1-1005";
        var kid = UserRepository.Upsert(sid, "CapKid", true);
        var day = new DateOnly(2031, 3, 7);
        var longPath = @"C:\Games\" + new string('a', AppActivityHour.MaxExePathLength) + @"\long.exe";
        var longName = new string('N', AppActivityHour.MaxAppNameLength + 40);
        AppUsageRepository.AddMinutes(kid.Id, day, "long.exe", longName, longPath, "", 5, hour: 10);
        AppUsageRepository.AddMinutes(kid.Id, day, "short.exe", "Short Game", @"C:\Games\Short\short.exe", "", 4, hour: 11);

        var summary = UsageSummaryReader.Read([day]).Single(d => d.Sid == sid);
        var longRow = summary.AppActivity.Single(a => a.ProcessName == "long.exe");
        Debug.Assert(longRow.ExePath is null && longRow.Minutes == 5, "review: a path over 1024 characters should go up as null, with its minutes");
        Debug.Assert(longRow.AppName is { Length: AppActivityHour.MaxAppNameLength }, $"review: the App Name should go up with at most 128 characters, got {longRow.AppName?.Length}");
        var shortRow = summary.AppActivity.Single(a => a.ProcessName == "short.exe");
        Debug.Assert(shortRow.ExePath == @"C:\Games\Short\short.exe" && shortRow.AppName == "Short Game", "review: a short path and App Name should go up unchanged");
        Debug.Assert(summary.AppActivity.All(a => a.ExePath is null or { Length: <= AppActivityHour.MaxExePathLength }
                                                  && a.AppName is null or { Length: <= AppActivityHour.MaxAppNameLength }),
            "review: no row of the summary should be over the limits of the server");

        // #128: a Blocked Start with a path over 1024 characters goes up with the end of its path.
        BlockedStartRepository.Record(kid.Id, day, "long.exe", longPath, closed: true, counted: true, DateTime.UtcNow);
        var blocked = UsageSummaryReader.Read([day]).Single(d => d.Sid == sid).BlockedStarts.Single(b => b.FileName == "long.exe");
        Debug.Assert(blocked.ExePath.Length == AppActivityHour.MaxExePathLength && blocked.ExePath.StartsWith('…')
                     && blocked.ExePath.EndsWith(@"\long.exe", StringComparison.Ordinal) && blocked.ClosedCount == 1,
            $"#128: a long Blocked Start path should go up cut to its end, got {blocked.ExePath.Length} characters");
        using (var connection = DatabaseManager.CreateConnection())
        using (var delete = connection.CreateCommand())
        {
            // UserRepository.DeleteBySid keeps the Blocked Starts of the user (#131), so the check deletes its row.
            delete.CommandText = "DELETE FROM blocked_starts WHERE user_id = @u";
            delete.Parameters.AddWithValue("@u", kid.Id);
            delete.ExecuteNonQuery();
        }
        UserRepository.DeleteBySid(sid);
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
