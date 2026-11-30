using Microsoft.Data.Sqlite;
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
    ];

    [Fact]
    public async Task A_fresh_start_creates_version_1_with_all_tables()
    {
        await using var server = await ServerFixture.StartAsync();

        Assert.True(File.Exists(Path.Combine(server.DataDir, "server.db")));
        var (version, tables) = server.Database.Read(db => (
            db.ScalarLong("PRAGMA user_version;"),
            db.Query("SELECT name FROM sqlite_master WHERE type = 'table'", r => r.GetString(0))));
        Assert.Equal(1, version);
        Assert.Equal(1, ServerSchema.CurrentVersion);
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
        Assert.Equal(1, version);
        Assert.Equal("Kinder-PC", name);
        Assert.Equal("de", preset);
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
