using System.Globalization;
using Microsoft.Data.Sqlite;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.Data;

/// <summary>A Break Rule that the apply changed. The service runs the break rule path for it after the commit.</summary>
public sealed record BreakRuleChange(int UserId, BreakRule OldRule, BreakRule NewRule);

/// <summary>The result of <see cref="PolicyRevisionStore.Apply"/>.</summary>
/// <param name="GrantsApplied">The number of Bonus Grants that went into <c>bonus_grants</c> for the first time.</param>
/// <param name="SkippedGrants">The ids of the Bonus Grants for a SID that has no user row.</param>
/// <param name="NoticeErrors">
/// The errors of the in-process notices after the commit (a handler of <see cref="CategoryConfigCache.Changed"/> that
/// threw, for example). The revision is committed in any case; the caller logs them.
/// </param>
public sealed record PolicyApplyResult(long Revision, IReadOnlyList<BreakRuleChange> BreakRuleChanges, int GrantsApplied,
    IReadOnlyList<string> SkippedGrants, IReadOnlyList<string> NoticeErrors);

public enum PolicyApplyRefusal
{
    /// <summary>A value of the policy is not valid (<see cref="PolicyContentValidator"/>).</summary>
    InvalidContent,

    /// <summary>The PC has no <c>server_link</c> row (Local Mode).</summary>
    NotPaired,

    /// <summary>The revision names another Device ID than the row.</summary>
    OtherDevice,

    /// <summary>The revision number is not higher than <c>applied_revision</c> (checked inside the transaction).</summary>
    NotNewer,
}

/// <summary>The apply refused the revision before it changed a table.</summary>
public sealed class PolicyApplyException(PolicyApplyRefusal refusal, string message) : Exception(message)
{
    public PolicyApplyRefusal Refusal { get; } = refusal;
}

/// <summary>
/// Writes a checked Policy Revision into the policy tables in one SQLite transaction (central-policy-server, design D8).
/// The enforcement keeps its reads of these tables (design D2). The apply writes only policy data: users and their
/// restricted flag, <c>limits</c>, <c>schedule_days</c>, <c>schedule_exceptions</c>, <c>break_rules</c>,
/// <c>app_categories</c>, <c>app_rules</c>, the allowlisted keys of <c>app_settings</c>, <c>bonus_grants</c>, the
/// column <c>usage.bonus_minutes</c> (it only adds) and the revision columns of <c>server_link</c>. It never writes
/// <c>usage.minutes_used</c>, the Category Usage, the App Usage, the events, the captures, the runtime state of the
/// enforcement or another key of <c>app_settings</c>.
/// </summary>
public static class PolicyRevisionStore
{
    /// <summary>
    /// A test hook: it runs inside the transaction, after all writes and before the commit. An exception in it rolls
    /// the apply back (the console tests). The VM build of the service uses it for the wait of task 6.5.
    /// </summary>
    public static Action? InsideTransactionForTest;

    /// <summary>
    /// Applies <paramref name="revision"/>, which <see cref="PolicyRevisionCheck"/> accepted. Throws
    /// <see cref="PolicyApplyException"/> for a refusal and the database exception for a failure; in both cases no table
    /// changed. After the commit it resets <see cref="CategoryConfigCache"/> and raises the bonus event. The caller runs
    /// the break rule path for <see cref="PolicyApplyResult.BreakRuleChanges"/>.
    /// </summary>
    /// <param name="protectedPrograms">The protected programs of this PC; null uses <see cref="CategoryRepository.LocalProtectedPrograms"/>.</param>
    public static PolicyApplyResult Apply(PolicyRevisionDocument revision, ProtectedPrograms? protectedPrograms = null)
    {
        ArgumentNullException.ThrowIfNull(revision);
        var policy = revision.Policy;
        var valid = PolicyContentValidator.Validate(policy, protectedPrograms ?? CategoryRepository.LocalProtectedPrograms());
        if (!valid.IsValid)
            throw new PolicyApplyException(PolicyApplyRefusal.InvalidContent, valid.Error!);

        var nowUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        var breakChanges = new List<BreakRuleChange>();
        var skippedGrants = new List<string>();
        var grantsApplied = 0;

        using (var connection = DatabaseManager.CreateConnection())
        {
            // BEGIN IMMEDIATE takes the write lock at the start, so no other writer changes the row of server_link between
            // the check of the revision number and the commit (design D8). The statements run without a SqliteTransaction
            // object, so the text of the BEGIN is exactly this one.
            Execute(connection, "BEGIN IMMEDIATE;");
            try
            {
                // Step 1: the revision number, again inside the transaction.
                var link = ServerLinkRepository.Get(connection, null)
                    ?? throw new PolicyApplyException(PolicyApplyRefusal.NotPaired, "The PC has no server_link row.");
                if (!string.Equals(link.DeviceId, revision.DeviceId, StringComparison.Ordinal))
                    throw new PolicyApplyException(PolicyApplyRefusal.OtherDevice, $"The revision is for another Device ID ({revision.DeviceId}).");
                if (revision.Revision <= link.AppliedRevision)
                    throw new PolicyApplyException(PolicyApplyRefusal.NotNewer,
                        $"Revision {revision.Revision} is not higher than the applied revision {link.AppliedRevision}.");

                // Step 2 and the per-user part of step 3.
                foreach (var user in policy.Users)
                {
                    var userId = FindUser(connection, user.Sid);
                    if (user.Removed)
                    {
                        // Only an explicit "removed" ends the restriction, never an omission. The rows of the user stay.
                        if (userId is { } removedId)
                            Execute(connection, "UPDATE users SET is_restricted = 0 WHERE id = @id", ("@id", removedId));
                        continue;
                    }

                    int id;
                    if (userId is { } existing)
                    {
                        // The display name comes from the PC (design D11): an existing row keeps its name.
                        Execute(connection, "UPDATE users SET is_restricted = @r WHERE id = @id", ("@r", user.IsRestricted ? 1 : 0), ("@id", existing));
                        id = existing;
                    }
                    else
                    {
                        id = Convert.ToInt32(Scalar(connection,
                            "INSERT INTO users (sid, username, is_restricted) VALUES (@sid, @name, @r) RETURNING id",
                            ("@sid", user.Sid), ("@name", user.DisplayName), ("@r", user.IsRestricted ? 1 : 0)));
                    }
                    ReplaceUserPolicy(connection, id, user, nowUtc, breakChanges);
                }

                // Step 3: the App Categories (a row for each category, so the seed of a start never adds a default limit),
                // the App Rules and the allowlisted settings. A category without a mode in the revision keeps its stored
                // mode, and a revision without Browser keeps the stored limit of Browser (category-allow-deny, design D9).
                var storedLimits = CategoryRepository.GetLimits(connection, null);
                var modes = CategoryRepository.GetModes(connection, null);
                foreach (var (category, mode) in valid.CategoryModes)
                    modes[category] = mode;
                Execute(connection, "DELETE FROM app_categories");
                foreach (var category in AppCategories.All)
                {
                    var limit = valid.CategoryLimits.TryGetValue(category, out var sent) ? sent : storedLimits[category];
                    Execute(connection, "INSERT INTO app_categories (category, weekday_minutes, weekend_minutes, mode) VALUES (@c, @wd, @we, @mode)",
                        ("@c", category.ToString()), ("@wd", limit.WeekdayMinutes), ("@we", limit.WeekendMinutes),
                        ("@mode", CategoryModes.ToText(modes[category])));
                }
                ReplaceAppRules(connection, valid.Rules, modes, protectedPrograms ?? CategoryRepository.LocalProtectedPrograms(), nowUtc);
                foreach (var (key, value) in policy.Settings)
                {
                    // The guard key of ADR 0017 is checked before the apply (PolicyRevisionCheck) and never stored.
                    if (key == PolicySettings.RequiresKey)
                        continue;
                    if (!PolicySettings.IsAllowed(key))
                        throw new PolicyApplyException(PolicyApplyRefusal.InvalidContent, $"The settings key '{key}' is not in the allowlist.");
                    Execute(connection, "INSERT INTO app_settings (key, value) VALUES (@k, @v) ON CONFLICT(key) DO UPDATE SET value = excluded.value",
                        ("@k", key), ("@v", value));
                }

                // Step 4: each Bonus Grant one time only, by its server id. The minutes add to the Bonus Minutes of the
                // PC (the local ones stay).
                foreach (var grant in policy.BonusGrants)
                {
                    if (FindUser(connection, grant.Sid) is not { } grantUser)
                    {
                        skippedGrants.Add(grant.Id);
                        continue;
                    }
                    var date = grant.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var inserted = Execute(connection, """
                        INSERT OR IGNORE INTO bonus_grants (grant_id, user_id, date, minutes, applied_at_utc)
                        VALUES (@id, @user, @date, @minutes, @now)
                        """, ("@id", grant.Id), ("@user", grantUser), ("@date", date), ("@minutes", grant.Minutes), ("@now", nowUtc));
                    if (inserted == 1)
                    {
                        Execute(connection, """
                            INSERT INTO usage (user_id, date, minutes_used, bonus_minutes) VALUES (@user, @date, 0, @minutes)
                            ON CONFLICT(user_id, date) DO UPDATE SET bonus_minutes = bonus_minutes + @minutes
                            """, ("@user", grantUser), ("@date", date), ("@minutes", grant.Minutes));
                        grantsApplied++;
                    }
                }

                // Step 5.
                Execute(connection, "UPDATE server_link SET applied_revision = @rev, applied_at_utc = @now WHERE id = 1",
                    ("@rev", revision.Revision), ("@now", nowUtc));

                InsideTransactionForTest?.Invoke();
                Execute(connection, "COMMIT;");
            }
            catch
            {
                try { Execute(connection, "ROLLBACK;"); }
                catch (SqliteException) { } // SQLite already rolled back (for example after a full disk)
                throw;
            }
        }

        // After the commit: the in-process notices (design D2). The category enforcer and the block enforcer read the
        // new rules at once; the category enforcer checks the new Bonus Minutes at once. The revision is committed, so
        // a failed notice never throws: the caller must still run the break rule path and must not report a rollback.
        var noticeErrors = new List<string>();
        Notify(CategoryConfigCache.Invalidate, "category cache", noticeErrors);
        if (grantsApplied > 0)
            Notify(UsageRepository.NotifyBonusMinutesAdded, "bonus event", noticeErrors);
        Notify(() => ServerMode.Refresh(), "server mode read", noticeErrors);
        return new PolicyApplyResult(revision.Revision, breakChanges, grantsApplied, skippedGrants, noticeErrors);
    }

    private static void Notify(Action notice, string name, List<string> errors)
    {
        try { notice(); }
        catch (Exception ex) { errors.Add($"{name}: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>Deletes the Bonus Grants older than <paramref name="cutoff"/> (the retention of the usage rows).</summary>
    public static int DeleteGrantsOlderThan(DateOnly cutoff)
    {
        using var connection = DatabaseManager.CreateConnection();
        return Execute(connection, "DELETE FROM bonus_grants WHERE date < @cutoff", ("@cutoff", cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    private static void ReplaceUserPolicy(SqliteConnection connection, int userId, PolicyUser user, string nowUtc, List<BreakRuleChange> breakChanges)
    {
        Execute(connection, "DELETE FROM limits WHERE user_id = @u", ("@u", userId));
        if (user.Limit is { } limit)
            Execute(connection, "INSERT INTO limits (user_id, daily_minutes, schedule_start, schedule_end) VALUES (@u, @m, @s, @e)",
                ("@u", userId), ("@m", limit.DailyMinutes), ("@s", limit.ScheduleStart), ("@e", limit.ScheduleEnd));

        // day_of_week has the value of System.DayOfWeek (0 = Sunday), as ScheduleRepository stores it.
        Execute(connection, "DELETE FROM schedule_days WHERE user_id = @u", ("@u", userId));
        foreach (var day in user.ScheduleDays)
            Execute(connection, """
                INSERT INTO schedule_days (user_id, day_of_week, daily_minutes, schedule_start, schedule_end) VALUES (@u, @d, @m, @s, @e)
                """, ("@u", userId), ("@d", day.DayOfWeek), ("@m", day.DailyMinutes), ("@s", day.ScheduleStart), ("@e", day.ScheduleEnd));

        // The revision has the exceptions from today on; an older row has no effect on the limits.
        var createdAt = DateTime.Now.ToString("o", CultureInfo.InvariantCulture);
        Execute(connection, "DELETE FROM schedule_exceptions WHERE user_id = @u", ("@u", userId));
        foreach (var exception in user.ScheduleExceptions)
            Execute(connection, """
                INSERT INTO schedule_exceptions (user_id, exception_date, daily_minutes, schedule_start, schedule_end, created_at)
                VALUES (@u, @d, @m, @s, @e, @c)
                """, ("@u", userId), ("@d", exception.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("@m", exception.DailyMinutes),
                ("@s", exception.ScheduleStart), ("@e", exception.ScheduleEnd), ("@c", createdAt));

        // The old rule before the write, so the break rule path compares the old and the new rule (design D11 of
        // add-usage-breaks). No row means BreakRule.Default, as BreakRepository reads it.
        var oldRule = ReadBreakRule(connection, userId);
        Execute(connection, "DELETE FROM break_rules WHERE user_id = @u", ("@u", userId));
        var newRule = BreakRule.Default;
        if (user.BreakRule is { } rule)
        {
            newRule = new BreakRule(rule.Enabled, rule.UseMinutes, rule.BreakMinutes);
            Execute(connection, """
                INSERT INTO break_rules (user_id, enabled, use_minutes, break_minutes, updated_at) VALUES (@u, @en, @use, @br, @now)
                """, ("@u", userId), ("@en", rule.Enabled ? 1 : 0), ("@use", rule.UseMinutes), ("@br", rule.BreakMinutes), ("@now", nowUtc));
        }
        if (oldRule != newRule)
            breakChanges.Add(new BreakRuleChange(userId, oldRule, newRule));

        // bedtime-extension (design D4): the day of Breaks Off Today; a revision without the field clears it. The break
        // enforcers see the change at their next step and end a running Break.
        TodayOverrideRepository.SetBreaksOffDate(connection, null, userId, user.BreaksOffDate);

        // category-breaks (design D10, D12): a list replaces the Category Break Rules of the user, an empty list removes
        // them, and null (a server that does not know the field) keeps them. The validator checked each rule. The
        // Category Break enforcer finds the change at its next step and runs the change step (a removed rule ends its
        // running Category Break); the Category Play Time and a running Category Break are runtime state and stay.
        if (user.CategoryBreakRules is { } categoryRules)
        {
            var rules = categoryRules.Select(r =>
            {
                AppCategories.TryParse(r.Category, out var category);
                return (category, new CategoryBreakRule(r.Enabled, r.UseMinutes, r.BreakMinutes));
            }).ToList();
            CategoryBreakRepository.ReplaceRules(connection, null, userId, rules, DateTime.UtcNow);
        }
    }

    /// <summary>
    /// Makes <c>app_rules</c> equal to the rules of the revision. A rule with the same match type and pattern (without
    /// letter case) keeps its row and its id, because the daily warning keys use the id (<c>rule:{id}</c>). The other
    /// rows go, and each new rule gets a row.
    /// </summary>
    private static void ReplaceAppRules(SqliteConnection connection, IReadOnlyList<ValidPolicyRule> rules,
        IReadOnlyDictionary<AppCategory, CategoryMode> modes, ProtectedPrograms protectedPrograms, string nowUtc)
    {
        var existing = new List<(long Id, string Type, string Pattern)>();
        using (var read = connection.CreateCommand())
        {
            read.CommandText = "SELECT id, match_type, pattern FROM app_rules ORDER BY id";
            using var reader = read.ExecuteReader();
            while (reader.Read())
                existing.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        }

        var kept = new Dictionary<long, ValidPolicyRule>();
        var added = new List<ValidPolicyRule>();
        foreach (var rule in rules)
        {
            var type = AppRuleRepository.ToDb(rule.MatchType);
            var match = existing.FirstOrDefault(row => !kept.ContainsKey(row.Id) && row.Type == type
                && string.Equals(row.Pattern, rule.Pattern, StringComparison.OrdinalIgnoreCase));
            if (match.Pattern is not null)
                kept[match.Id] = rule;
            else
                added.Add(rule);
        }

        // First the deletes, so an update or an insert never meets an old row with the same key.
        foreach (var row in existing.Where(row => !kept.ContainsKey(row.Id)))
            Execute(connection, "DELETE FROM app_rules WHERE id = @id", ("@id", row.Id));
        // Each write stores the truth columns and the Legacy Shape (category-allow-deny, design D8).
        foreach (var (id, rule) in kept)
            Write("""
                UPDATE app_rules SET pattern = @pattern, category = @category, weekday_minutes = @weekday, weekend_minutes = @weekend,
                    is_default = @default, is_blocked = @blocked, app_category = @appCategory, exception = @exception
                WHERE id = @id
                """, id, rule);
        foreach (var rule in added)
            Write(AppRuleRepository.InsertSql, 0, rule);

        void Write(string sql, long id, ValidPolicyRule rule)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            AppRuleRepository.AddRuleParameters(cmd, new AppRule(id, rule.MatchType, rule.Pattern, rule.Category, rule.AppLimit, rule.Exception),
                modes, protectedPrograms);
            cmd.Parameters.AddWithValue("@default", rule.IsDefault ? 1 : 0);
            cmd.Parameters.AddWithValue("@now", nowUtc);
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }
    }

    private static BreakRule ReadBreakRule(SqliteConnection connection, int userId)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT enabled, use_minutes, break_minutes FROM break_rules WHERE user_id = @u";
        cmd.Parameters.AddWithValue("@u", userId);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new BreakRule(reader.GetInt32(0) != 0, reader.GetInt32(1), reader.GetInt32(2)) : BreakRule.Default;
    }

    /// <summary>The id of the user with this SID. A SID has no letter case meaning, so the compare ignores it.</summary>
    private static int? FindUser(SqliteConnection connection, string sid)
    {
        var id = Scalar(connection, "SELECT id FROM users WHERE sid = @sid COLLATE NOCASE ORDER BY id LIMIT 1", ("@sid", sid));
        return id is null ? null : Convert.ToInt32(id);
    }

    private static int Execute(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using var cmd = Command(connection, sql, parameters);
        return cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        using var cmd = Command(connection, sql, parameters);
        var value = cmd.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, (string Name, object? Value)[] parameters)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }
}
