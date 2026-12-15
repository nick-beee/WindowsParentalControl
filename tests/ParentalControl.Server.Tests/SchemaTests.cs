using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Categories;
using ParentalControl.Server.Data;
using ParentalControl.Server.Hosting;

namespace ParentalControl.Server.Tests;

/// <summary>Task 2.2: the schema of server.db with PRAGMA user_version.</summary>
public class SchemaTests
{
    private static readonly string[] Tables =
    [
        "devices", "device_users", "policy_users", "limits", "schedule_days", "schedule_exceptions", "break_rules",
        "app_categories", "app_rules", "settings", "bonus_grants", "revisions", "commands", "pairing_codes",
        "pairing_failures", "seen_nonces", "usage_days", "admin", "admin_login_failures", "audit_log",
        // Version 2: server-telegram.
        "telegram_bot", "telegram_binding_codes", "telegram_binding_failures", "telegram_bot_offers", "telegram_tickets", "parent_alerts",
        "alert_rate", "grace_requests", "request_decisions", "break_notices",
        // Version 3: category-breaks.
        "category_break_rules",
    ];

    [Fact]
    public async Task A_fresh_start_creates_the_current_version_with_all_tables()
    {
        await using var server = await ServerFixture.StartAsync();

        Assert.True(File.Exists(Path.Combine(server.DataDir, "server.db")));
        var (version, tables) = server.Database.Read(db => (
            db.ScalarLong("PRAGMA user_version;"),
            db.Query("SELECT name FROM sqlite_master WHERE type = 'table'", r => r.GetString(0))));
        Assert.Equal(6, version);
        Assert.Equal(6, ServerSchema.CurrentVersion);
        foreach (var table in Tables)
            Assert.Contains(table, tables);
    }

    [Fact]
    public async Task A_second_start_keeps_the_data()
    {
        await using var server = await ServerFixture.StartAsync();
        server.Database.Write(db =>
        {
            db.Execute("INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'Kinder-PC', x'01', '2026-12-01T10:00:00.0000000Z')");
            db.Execute("INSERT INTO settings (key, value) VALUES ('language_preset', 'de')");
        });

        await server.RestartAsync();

        var (version, name, preset) = server.Database.Read(db => (
            db.ScalarLong("PRAGMA user_version;"),
            db.Scalar("SELECT name FROM devices WHERE device_id = 'dev-1'"),
            db.Scalar("SELECT value FROM settings WHERE key = 'language_preset'")));
        Assert.Equal(6, version);
        Assert.Equal("Kinder-PC", name);
        Assert.Equal("de", preset);
    }

    [Fact]
    public void Step_2_keeps_the_commands_of_version_1_and_allows_security_lock()
    {
        var dir = TempFolder.Create();
        var path = Path.Combine(dir, "server.db");
        var cs = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString();
        using (var connection = new SqliteConnection(cs))
        {
            connection.Open();
            ServerSchema.Migrate(connection, targetVersion: 1);
            using var insert = connection.CreateCommand();
            insert.CommandText =
                """
                INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'PC', x'01', '2026-12-01T10:00:00.0000000Z');
                INSERT INTO commands (command_id, device_id, kind, sid, document, signature, created_at_utc, not_after_utc, state, result)
                VALUES ('c1', 'dev-1', 'lock', 'S-1', x'01', x'02', '2026-12-01T10:00:00.0000000Z', '2026-12-01T10:02:00.0000000Z', 'done', 'done');
                """;
            insert.ExecuteNonQuery();
            Assert.Equal(1, ServerSchema.ReadVersion(connection));
            using var refused = connection.CreateCommand();
            refused.CommandText = "INSERT INTO commands (command_id, device_id, kind, sid, document, signature, created_at_utc, not_after_utc) " +
                                  "VALUES ('c2', 'dev-1', 'security_lock', 'S-1', x'01', x'02', 'x', 'x')";
            Assert.Throws<SqliteException>(() => refused.ExecuteNonQuery());

            ServerSchema.Migrate(connection, targetVersion: 2);

            Assert.Equal(2, ServerSchema.ReadVersion(connection));
            using var read = connection.CreateCommand();
            read.CommandText = "SELECT kind, state, result FROM commands WHERE command_id = 'c1'";
            using (var reader = read.ExecuteReader())
            {
                Assert.True(reader.Read());
                Assert.Equal(("lock", "done", "done"), (reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
            refused.ExecuteNonQuery();
            using var index = connection.CreateCommand();
            index.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_commands_device_state'";
            Assert.Equal(1L, (long)index.ExecuteScalar()!);
        }
    }

    [Fact]
    public void Step_3_keeps_the_commands_and_tickets_of_version_2_and_allows_the_category_break_kinds()
    {
        // category-breaks 6.1: the rebuild of commands and telegram_tickets keeps each row, and a new ticket never gets the
        // id of an old one (an old button must not reach a new ticket).
        var dir = TempFolder.Create();
        var path = Path.Combine(dir, "server.db");
        var cs = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        ServerSchema.Migrate(connection, targetVersion: 2);
        void Execute(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        object? Scalar(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }
        Execute("""
            INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'PC', x'01', '2026-12-01T10:00:00.0000000Z');
            INSERT INTO commands (command_id, device_id, kind, sid, document, signature, created_at_utc, not_after_utc, state, result)
            VALUES ('c1', 'dev-1', 'end_break', 'S-1', x'01', x'02', '2026-12-01T10:00:00.0000000Z', '2026-12-01T10:02:00.0000000Z', 'done', 'no_break');
            INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'break', 'r1', 'x', 'y');
            INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'break', 'r2', 'x', 'y');
            DELETE FROM telegram_tickets WHERE ref_id = 'r2';
            """);
        Assert.Throws<SqliteException>(() => Execute(
            "INSERT INTO commands (command_id, device_id, kind, sid, document, signature, created_at_utc, not_after_utc) " +
            "VALUES ('c2', 'dev-1', 'end_category_break', 'S-1', x'01', x'02', 'x', 'x')"));

        ServerSchema.Migrate(connection, targetVersion: 3);

        Assert.Equal(3, ServerSchema.ReadVersion(connection));
        Assert.Equal("no_break", Scalar("SELECT result FROM commands WHERE command_id = 'c1'"));
        Assert.Equal("r1", Scalar("SELECT ref_id FROM telegram_tickets WHERE ticket_id = 1"));
        Execute("INSERT INTO commands (command_id, device_id, kind, sid, document, signature, created_at_utc, not_after_utc) " +
                "VALUES ('c2', 'dev-1', 'end_category_break', 'S-1', x'01', x'02', 'x', 'x')");
        Execute("INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'category_break', 'r3', 'x', 'y')");
        Assert.Equal(3L, Scalar("SELECT ticket_id FROM telegram_tickets WHERE ref_id = 'r3'"));
        Assert.Null(Scalar("SELECT policy_features FROM devices WHERE device_id = 'dev-1'") is DBNull ? null : "x");
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_telegram_tickets_state'"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_commands_device_state'"));
    }

    [Fact]
    public void Step_4_keeps_the_tickets_and_users_and_allows_the_today_kind()
    {
        // bedtime-extension 3.1: the column breaks_off_date and the ticket kind today; the rebuild keeps each ticket and
        // the AUTOINCREMENT counter.
        var dir = TempFolder.Create();
        var path = Path.Combine(dir, "server.db");
        var cs = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        ServerSchema.Migrate(connection, targetVersion: 3);
        void Execute(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        object? Scalar(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }
        Execute("""
            INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'PC', x'01', '2026-12-01T10:00:00.0000000Z');
            INSERT INTO policy_users (device_id, sid, display_name, is_restricted) VALUES ('dev-1', 'S-1', 'Kid', 1);
            INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'category_break', 'r1', 'x', 'y');
            INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'break', 'r2', 'x', 'y');
            DELETE FROM telegram_tickets WHERE ref_id = 'r2';
            """);
        Assert.Throws<SqliteException>(() => Execute(
            "INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'today', 'S-1', 'x', 'y')"));

        ServerSchema.Migrate(connection, targetVersion: 4);

        Assert.Equal(4, ServerSchema.ReadVersion(connection));
        Assert.Equal("r1", Scalar("SELECT ref_id FROM telegram_tickets WHERE ticket_id = 1"));
        Assert.Equal(DBNull.Value, Scalar("SELECT breaks_off_date FROM policy_users WHERE sid = 'S-1'"));
        Execute("UPDATE policy_users SET breaks_off_date = '2026-12-08' WHERE sid = 'S-1'");
        Execute("INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'today', 'S-1', 'x', 'y')");
        Assert.Equal(3L, Scalar("SELECT ticket_id FROM telegram_tickets WHERE kind = 'today'"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_telegram_tickets_state'"));
    }

    [Fact]
    public void Step_5_keeps_the_tickets_and_the_counter_and_allows_the_menu_kind()
    {
        // telegram-menu 2.1: the ticket kind menu; the rebuild keeps each ticket and the AUTOINCREMENT counter.
        var dir = TempFolder.Create();
        var path = Path.Combine(dir, "server.db");
        var cs = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString();
        using var connection = new SqliteConnection(cs);
        connection.Open();
        ServerSchema.Migrate(connection, targetVersion: 4);
        void Execute(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        object? Scalar(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }
        Execute("""
            INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'PC', x'01', '2026-12-01T10:00:00.0000000Z');
            INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'today', 'r1', 'x', 'y');
            INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, created_at_utc, expires_at_utc) VALUES ('dev-1', 'S-1', 'break', 'r2', 'x', 'y');
            DELETE FROM telegram_tickets WHERE ref_id = 'r2';
            """);
        Assert.Throws<SqliteException>(() => Execute(
            "INSERT INTO telegram_tickets (kind, ref_id, created_at_utc, expires_at_utc) VALUES ('menu', '{}', 'x', 'y')"));

        ServerSchema.Migrate(connection, targetVersion: 5);

        Assert.Equal(5, ServerSchema.ReadVersion(connection));
        Assert.Equal("r1", Scalar("SELECT ref_id FROM telegram_tickets WHERE ticket_id = 1"));
        Execute("INSERT INTO telegram_tickets (kind, ref_id, created_at_utc, expires_at_utc) VALUES ('menu', '{}', 'x', 'y')");
        Assert.Equal(3L, Scalar("SELECT ticket_id FROM telegram_tickets WHERE kind = 'menu'"));
        Assert.Equal(1L, Scalar("SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name = 'ix_telegram_tickets_state'"));
    }

    [Fact]
    public void Step_6_migrates_the_block_switch_and_the_default_browsers()
    {
        // category-allow-deny 4.1: a database of server-v0.2.3 (schema version 5) with the 15 default browser rules of a PC.
        using var connection = OpenNew();
        ServerSchema.Migrate(connection, targetVersion: 5);
        Execute(connection, """
            INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'PC', x'01', '2026-12-01T10:00:00.0000000Z');
            INSERT INTO app_categories (category, weekday_minutes, weekend_minutes) VALUES ('Games', 60, 90), ('Unknown', 120, 180);
            """);
        foreach (var name in CategoryDefaults.BlockedBrowsers.Where(n => n is not ("firefox.exe" or "opera.exe" or "brave.exe")))
            Insert("file", name, "Unknown", blocked: true);
        Insert("file", "firefox.exe", "Unknown", blocked: false); // the parent unblocked it
        Insert("file", "opera.exe", "Video", blocked: true); // the parent moved it
        Insert("file", "BRAVE.EXE", "Unknown", blocked: true, weekday: 30); // with an App Limit
        Insert("file", "CHROME.EXE", "Unknown", blocked: true, scope: null); // a rule for all devices, other letter case
        Insert("file", "game2.exe", "Games", blocked: true);
        Insert("folder", @"C:\chrome.exe\", "Unknown", blocked: true);
        Insert("file", "tool.exe", "Unknown", blocked: true);
        Insert("file", "game.exe", "Games", blocked: false, weekday: 20);
        void Insert(string type, string pattern, string category, bool blocked, int? weekday = null, string? scope = "dev-1")
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO app_rules (match_type, pattern, category, weekday_minutes, created_at, is_blocked, device_scope) VALUES ($t, $p, $c, $w, 'x', $b, $s)";
            foreach (var (name, value) in new (string, object?)[] { ("$t", type), ("$p", pattern), ("$c", category), ("$w", weekday), ("$b", blocked ? 1 : 0), ("$s", scope) })
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            command.ExecuteNonQuery();
        }
        var before = Rules("SELECT pattern, category, is_blocked, weekday_minutes FROM app_rules ORDER BY id");

        ServerSchema.Migrate(connection);

        Assert.Equal(6, ServerSchema.ReadVersion(connection));
        var after = Rules("SELECT pattern, category, exception, weekday_minutes FROM app_rules ORDER BY id");
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(13, after.Count(r => r is (_, "Browser", "inherit", "")));
        Assert.Contains(("CHROME.EXE", "Browser", "inherit", ""), after);
        Assert.Contains(("firefox.exe", "Unknown", "inherit", ""), after);
        Assert.Contains(("opera.exe", "Video", "block", ""), after);
        Assert.Contains(("BRAVE.EXE", "Unknown", "block", "30"), after);
        Assert.Contains(("game2.exe", "Games", "block", ""), after);
        Assert.Contains((@"C:\chrome.exe\", "Unknown", "block", ""), after);
        Assert.Contains(("tool.exe", "Unknown", "block", ""), after);
        Assert.Contains(("game.exe", "Games", "inherit", "20"), after);
        // No rule loses its block or its App Limit: Browser is Blocked.
        foreach (var (old, now) in before.Zip(after))
            Assert.Equal((old.Item3 == "1", old.Item4), (now.Item3 == "block" || now.Item2 == "Browser", now.Item4));
        Assert.Equal([("Browser", "blocked", "", ""), ("Games", "allowed", "60", "90"), ("Unknown", "allowed", "120", "180")],
            Rules("SELECT category, mode, weekday_minutes, weekend_minutes FROM app_categories ORDER BY category"));

        // The plan of the PC gives the same result (design D6).
        var plan = CategoryDefaults.PlanCategoryModeMigration(before.Select((r, i) => new AppRule(i,
            r.Item1.EndsWith('\\') ? RuleMatchType.Folder : RuleMatchType.File, r.Item1, Enum.Parse<AppCategory>(r.Item2),
            r.Item4 == "" ? null : new DailyLimit(int.Parse(r.Item4), null), RuleExceptions.FromBlockSwitch(r.Item3 == "1"))));
        Assert.Equal(plan.Select(r => (r.Category.ToString(), RuleExceptions.ToText(r.Exception))), after.Select(r => (r.Item2, r.Item3)));

        List<(string, string, string, string)> Rules(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = command.ExecuteReader();
            var rows = new List<(string, string, string, string)>();
            while (reader.Read())
                rows.Add((Text(0), Text(1), Text(2), Text(3)));
            return rows;
            string Text(int i) => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)!;
        }
    }

    [Fact]
    public void Step_6_on_an_empty_server_adds_no_category()
    {
        // HasCategories decides if the first Pairing gives the categories and the settings. A row Browser would lose them.
        using var connection = OpenNew();
        ServerSchema.Migrate(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM app_categories";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    private static SqliteConnection OpenNew()
    {
        var path = Path.Combine(TempFolder.Create(), "server.db");
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void A_database_of_a_newer_server_stops_the_start()
    {
        var dir = TempFolder.Create();
        var database = new ServerDatabase(new ServerOptions { DataDir = dir, SpaDir = dir });
        database.Initialize();
        database.Write(db => db.Execute("PRAGMA user_version = 99;"));
        SqliteConnection.ClearAllPools();

        var error = Assert.Throws<InvalidOperationException>(database.Initialize);
        Assert.Contains("99", error.Message);
    }

    [Fact]
    public async Task A_global_App_Rule_is_unique_but_a_device_rule_can_have_the_same_pattern()
    {
        await using var server = await ServerFixture.StartAsync();
        const string insert = "INSERT INTO app_rules (match_type, pattern, category, created_at, device_scope) VALUES ('file', $pattern, 'Games', 'x', $scope)";
        server.Database.Write(db =>
        {
            db.Execute("INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'PC', x'01', 'x')");
            db.Execute(insert, ("$pattern", "minecraft.exe"), ("$scope", null));
            db.Execute(insert, ("$pattern", "minecraft.exe"), ("$scope", "dev-1"));
        });

        var error = Assert.Throws<SqliteException>(() =>
            server.Database.Write(db => db.Execute(insert, ("$pattern", "MINECRAFT.EXE"), ("$scope", null))));
        Assert.Contains("UNIQUE", error.Message);
    }

    [Fact]
    public async Task The_per_user_tables_follow_the_user_of_a_device()
    {
        await using var server = await ServerFixture.StartAsync();
        server.Database.Write(db =>
        {
            db.Execute("INSERT INTO devices (device_id, name, public_key, paired_at_utc) VALUES ('dev-1', 'PC', x'01', 'x')");
            db.Execute("INSERT INTO policy_users (device_id, sid, display_name, is_restricted) VALUES ('dev-1', 'S-1-5-21-1', 'Kid', 1)");
            var userId = db.ScalarLong("SELECT id FROM policy_users WHERE sid = 'S-1-5-21-1'");
            db.Execute("INSERT INTO limits (user_id, daily_minutes) VALUES ($id, 90)", ("$id", userId));
            db.Execute("INSERT INTO break_rules (user_id, enabled, use_minutes, break_minutes, updated_at) VALUES ($id, 1, 45, 10, 'x')", ("$id", userId));
        });

        // The removal of a device removes its users and their policy (ON DELETE CASCADE with foreign keys on).
        server.Database.Write(db => db.Execute("DELETE FROM devices WHERE device_id = 'dev-1'"));
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM limits")));
        Assert.Equal(0, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM break_rules")));
    }

    [Fact]
    public async Task The_data_files_are_private()
    {
        if (OperatingSystem.IsWindows())
            return;
        await using var server = await ServerFixture.StartAsync();

        Assert.Equal(PrivateFiles.PrivateFileMode, File.GetUnixFileMode(Path.Combine(server.DataDir, "server.db")));
        Assert.Equal(PrivateFiles.PrivateFolderMode, File.GetUnixFileMode(Path.Combine(server.DataDir, "keys")));
        Assert.Equal(PrivateFiles.PrivateFileMode, File.GetUnixFileMode(Path.Combine(server.DataDir, "keys", "signing.pem")));
        Assert.Equal(PrivateFiles.PrivateFileMode, File.GetUnixFileMode(Path.Combine(server.DataDir, "keys", "tls-key.pem")));
    }
}
