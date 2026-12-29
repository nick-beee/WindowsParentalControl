using System.Globalization;
using System.Text.Json;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.Schedule;
using ParentalControl.Server.Admin;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;

namespace ParentalControl.Server.Web;

/// <summary>
/// The policy routes of one device below <c>/api/admin/devices/{deviceId}/</c> (task 4.1; spec "The same Admin API as
/// the PC", design D16). Each route takes the request body of the PC route of the same name
/// (<c>ParentalControl.Service/Web/WebServerHost.cs</c>) and gives the same response shape, so the cards of the web
/// admin work on both hosts. The differences:
/// <list type="bullet">
/// <item>A <c>userId</c> is the id of a user of this device (<c>policy_users.id</c>); a user of another device gives 404.</item>
/// <item>App Categories and settings are global: a change makes a revision for each device. An App Rule has an
/// optional device scope (design D10): <c>deviceScope: true</c> in the body of a new rule limits it to this device.</item>
/// <item>The values that need the live PC (sessions, Continuous Use, the end of a running Break, the Telegram setup)
/// are empty, 0, null or false. The usage comes from the day summaries of the PC (design D14).</item>
/// <item>A grant makes a Bonus Grant (design D8), and the end of a Break sends the Server Command <c>end_break</c> (D18).</item>
/// <item>The texts for the parent are German.</item>
/// </list>
/// Each write runs in <see cref="PolicyService.Change{T}"/>: the change, its <c>audit_log</c> entry and the new revisions
/// of the affected devices commit together.
/// </summary>
public static class AdminPolicyApi
{
    public static void Map(ServerRouteGroups groups)
    {
        var g = groups.AdminDevice;
        g.MapGet("/dashboard", Dashboard);
        g.MapPost("/grant", GrantAsync);

        g.MapGet("/schedule", Schedule);
        g.MapPost("/schedule", SaveScheduleAsync);
        g.MapPost("/schedule-exception", AddExceptionAsync);
        g.MapDelete("/schedule-exception", DeleteException);

        g.MapGet("/settings", Settings);
        g.MapPost("/settings", SaveSettingsAsync);

        g.MapGet("/categories", Categories);
        g.MapPut("/categories", SetCategoryAsync);
        g.MapPut("/categories/{category}/mode", SetCategoryModeAsync);

        g.MapGet("/app-rules", AppRules);
        g.MapPost("/app-rules", AddRuleAsync);
        g.MapPut("/app-rules/{id:long}", UpdateRuleAsync);
        g.MapDelete("/app-rules/{id:long}", DeleteRule);
        g.MapGet("/blocked-starts", BlockedStarts);

        g.MapGet("/breaks", Breaks);
        g.MapPut("/breaks/{userId:long}", SetBreakRuleAsync);
        g.MapPost("/breaks/{userId:long}/end", EndBreak);

        // category-breaks (design D11): the same request and response shapes as on the PC.
        g.MapGet("/category-breaks", CategoryBreaks);
        g.MapPut("/category-breaks/{userId:long}/{category}", SetCategoryBreakRuleAsync);
        g.MapPost("/category-breaks/{userId:long}/{category}/end", EndCategoryBreak);

        // bedtime-extension (design D6): the commands for today; the same shapes as on the PC.
        g.MapGet("/today", Today);
        g.MapPost("/today/{userId:long}/bedtime", BedtimeAsync);
        g.MapPost("/today/{userId:long}/breaks", BreaksOffAsync);
    }

    // ── Helpers ──

    internal static string Actor(HttpContext ctx) => AuditLog.AdminActor(ServerAdminAccess.SourceOf(ctx.Connection.RemoteIpAddress));

    internal static IResult Error(int status, string message) => Results.Json(new { error = message }, statusCode: status);

    internal static IResult DeviceNotFound() => Error(StatusCodes.Status404NotFound, ServerTexts.DeviceNotFound);

    internal static IResult DeviceGone() => Error(StatusCodes.Status410Gone, ServerTexts.DeviceIsRemoved);

    internal static DeviceRow? Find(ServerDatabase database, string deviceId) => database.Read(db => DeviceRepository.Get(db, deviceId));

    internal static DeviceZone ZoneOf(DeviceRow device) => DeviceClock.ZoneOf(device.ControlTimeZone);

    /// <summary>Runs a policy change and maps an invalid full policy to 400 (nothing changed).</summary>
    private static IResult Run(PolicyService policy, Func<DbSession, DateTimeOffset, PolicyChange<IResult>> work)
    {
        var outcome = policy.Change(work);
        if (outcome.InvalidPolicy is { } error)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidPolicy + error);
        return outcome.Value!;
    }

    /// <summary>The user of this device, or null for an unknown user, a user of another device or a removed user.</summary>
    private static PolicyUserRow? UserOf(DbSession db, string deviceId, long userId) =>
        PolicyRepository.GetUser(db, userId) is { Removed: false } user && user.DeviceId == deviceId ? user : null;

    private static async Task<JsonElement?> ReadObjectAsync(HttpContext ctx)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult InvalidBody() => Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidBody);

    private static bool TryLong(JsonElement root, string name, out long value)
    {
        value = 0;
        return root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out value);
    }

    private static bool TryInt(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out value);
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    /// <summary>A time of day as the PC reads it (<c>TimeOnly.TryParse</c>), in the stored form "HH:mm".</summary>
    private static string? TimeOfDay(string? text) =>
        TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out var time) ? time.ToString("HH:mm", CultureInfo.InvariantCulture) : null;

    private static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact(text, PolicyRepository.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>
    /// An optional minute value as the PC reads it: missing, null or "" is no value; else a whole number from 0 to 1440.
    /// </summary>
    private static bool TryReadMinutes(JsonElement root, string name, out int? minutes)
    {
        minutes = null;
        if (!root.TryGetProperty(name, out var prop))
            return true;
        switch (prop.ValueKind)
        {
            case JsonValueKind.Null:
                return true;
            case JsonValueKind.String when string.IsNullOrWhiteSpace(prop.GetString()):
                return true;
            case JsonValueKind.String when int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var fromText):
                minutes = fromText;
                break;
            case JsonValueKind.Number when prop.TryGetInt32(out var number):
                minutes = number;
                break;
            default:
                return false;
        }
        return DailyLimit.IsValidMinutes(minutes);
    }

    // ── Dashboard (the usage of the day summaries; no live sessions on the server) ──

    private static IResult Dashboard(HttpContext ctx, string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        var today = ZoneOf(device).Today(time.GetUtcNow());
        var filterUser = ctx.Request.Query["user"].ToString();
        var range = ctx.Request.Query["range"].ToString();
        var week = string.Equals(range, "week", StringComparison.OrdinalIgnoreCase);
        var targetDate = DateOnly.TryParse(ctx.Request.Query["date"].ToString(), CultureInfo.InvariantCulture, out var parsed) ? parsed : today;
        var fromDate = week ? targetDate.AddDays(-6) : targetDate;

        return database.Read(db =>
        {
            var users = PolicyRepository.Users(db, deviceId).Where(u => !u.Removed).ToList();
            var restricted = users.Where(u => u.IsRestricted).ToList();
            var names = users.ToDictionary(u => u.Sid, u => u, StringComparer.OrdinalIgnoreCase);
            PolicyUserRow? target = null;
            if (!string.IsNullOrWhiteSpace(filterUser) && !string.Equals(filterUser, "all", StringComparison.OrdinalIgnoreCase))
                target = restricted.FirstOrDefault(u => string.Equals(u.DisplayName, filterUser, StringComparison.OrdinalIgnoreCase));

            var days = UsageRepository.Range(db, deviceId, fromDate, targetDate)
                .Where(d => target is null || string.Equals(d.Sid, target.Sid, StringComparison.OrdinalIgnoreCase))
                .Select(d => (Row: d, Day: d.Parse())).ToList();

            // app-identity, design D6: one row per SID, exe name (ignoring case) and App Name, with the last non-null path.
            var hourly = new int[24];
            var perApp = new Dictionary<(string Sid, string Process, string AppName), AppRow>(AppKeyComparer.Instance);
            foreach (var (_, day) in days.OrderBy(d => d.Row.Date))
            {
                foreach (var activity in day.AppActivity)
                {
                    if (activity.Hour is >= 0 and < 24)
                        hourly[activity.Hour] += activity.Minutes;
                    var key = (day.Sid, activity.ProcessName, activity.AppName ?? "");
                    if (!perApp.TryGetValue(key, out var row))
                        perApp[key] = row = new AppRow(activity.ProcessName, NullIfEmpty(activity.AppName));
                    row.Minutes += activity.Minutes;
                    if (!string.IsNullOrEmpty(activity.ExePath))
                        row.ExePath = activity.ExePath;
                }
            }
            var total = perApp.Values.Sum(r => r.Minutes);
            var rules = RuleObjects(db, deviceId);
            var appUsage = perApp.OrderByDescending(kv => kv.Value.Minutes).Select(kv =>
            {
                names.TryGetValue(kv.Key.Sid, out var user);
                var row = kv.Value;
                var target = AppRuleTarget.For(row.ProcessName, row.ExePath, AppFolders.Defaults, rules);
                return new
                {
                    userId = user?.Id ?? 0,
                    username = user?.DisplayName ?? kv.Key.Sid,
                    processName = row.ProcessName,
                    appName = row.AppName,
                    exePath = row.ExePath,
                    windowTitle = (string?)null,
                    minutes = row.Minutes,
                    percentage = total > 0 ? (int)Math.Round((double)row.Minutes / total * 100) : 0,
                    ruleTarget = new { matchType = target.MatchTypeName, pattern = target.Pattern },
                    ruleCategory = target.FindRule(rules)?.Category.ToString(),
                };
            }).ToList();

            var managedUsers = restricted.Select(u =>
            {
                var limit = PolicyRepository.GetLimit(db, u.Id);
                return new
                {
                    id = u.Id,
                    username = u.DisplayName,
                    baseMinutes = limit?.DailyMinutes ?? 120,
                    baseStart = limit?.ScheduleStart ?? "08:00",
                    baseEnd = limit?.ScheduleEnd ?? "22:00",
                    customCount = PolicyRepository.ScheduleDays(db, u.Id).Count,
                };
            }).ToList();

            return Results.Ok(new
            {
                sessions = Array.Empty<object>(),
                requests = Array.Empty<object>(),
                managedUsers,
                appUsage,
                hourlyTimeline = hourly,
                totalMinutes = total,
                availableUsers = restricted.Select(u => u.DisplayName).ToList(),
                selectedUser = string.IsNullOrWhiteSpace(filterUser) ? "all" : filterUser,
                selectedDate = PolicyRepository.Date(targetDate),
                selectedRange = week ? "week" : "day",
            });
        });
    }

    /// <summary>One row of the App Usage of the dashboard: the sum of its hours and its last exe path.</summary>
    private sealed class AppRow(string processName, string? appName)
    {
        public string ProcessName { get; } = processName;
        public string? AppName { get; } = appName;
        public string? ExePath { get; set; }
        public int Minutes { get; set; }
    }

    /// <summary>The SID and the exe name ignore case, the App Name does not (it is a display name).</summary>
    private sealed class AppKeyComparer : IEqualityComparer<(string Sid, string Process, string AppName)>
    {
        public static readonly AppKeyComparer Instance = new();

        public bool Equals((string Sid, string Process, string AppName) x, (string Sid, string Process, string AppName) y) =>
            string.Equals(x.Sid, y.Sid, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Process, y.Process, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.AppName, y.AppName, StringComparison.Ordinal);

        public int GetHashCode((string Sid, string Process, string AppName) key) => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(key.Sid), StringComparer.OrdinalIgnoreCase.GetHashCode(key.Process),
            StringComparer.Ordinal.GetHashCode(key.AppName));
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static List<AppRule> RuleObjects(DbSession db, string deviceId) =>
        RevisionBuilder.EffectiveRules(PolicyRepository.RulesForDevice(db, deviceId))
            .Select(r => r.ToAppRule())
            .ToList();

    // ── Grant: a Bonus Grant for today in the Control Time Zone (design D8, task 4.5) ──

    private static async Task<IResult> GrantAsync(HttpContext ctx, string deviceId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (await ReadObjectAsync(ctx) is not { } root || !TryLong(root, "userId", out var userId) || !TryInt(root, "minutes", out var minutes))
            return InvalidBody();
        if (minutes is < 1 or > PolicyContentValidator.MaxBonusGrantMinutes)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidGrantMinutes);

        return Run(policy, (db, now) =>
        {
            if (UserOf(db, deviceId, userId) is not { } user)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.UserNotFound));
            var date = ZoneOf(device).Today(now);
            // bonus-moves-today-end, design D1, D6: the grant moves today's end in the same revision when its time does not
            // fit; the answer names the moved end.
            var (grantId, movedEnd) = ServerToday.Grant(db, device, user, date, minutes, now);
            AuditLog.Write(db, now, Actor(ctx), "grant", deviceId, $"user {user.Id} +{minutes} min for {PolicyRepository.Date(date)} ({grantId})"
                + (movedEnd is { } end ? $", end {TodayEnd.Text(end)}" : ""));
            return PolicyChange.ForDevice(deviceId, movedEnd is { } moved
                ? Results.Ok(new { success = true, grantId, date = PolicyRepository.Date(date), todayEnd = TodayEnd.Text(moved) })
                : Results.Ok(new { success = true, grantId, date = PolicyRepository.Date(date) }));
        });
    }

    // ── Schedules ──

    // The German day names of the PC route (the SPA shows its own German names).
    private static readonly (DayOfWeek Day, string Name)[] DayNames =
    [
        (DayOfWeek.Monday, "Montag"), (DayOfWeek.Tuesday, "Dienstag"), (DayOfWeek.Wednesday, "Mittwoch"), (DayOfWeek.Thursday, "Donnerstag"),
        (DayOfWeek.Friday, "Freitag"), (DayOfWeek.Saturday, "Samstag"), (DayOfWeek.Sunday, "Sonntag"),
    ];

    private static IResult Schedule(HttpContext ctx, string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (!long.TryParse(ctx.Request.Query["userId"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var userId))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidUserId);
        var today = ZoneOf(device).Today(time.GetUtcNow());

        return database.Read(db =>
        {
            if (UserOf(db, deviceId, userId) is not { } user)
                return Error(StatusCodes.Status404NotFound, ServerTexts.UserNotFound);
            var limit = PolicyRepository.GetLimit(db, user.Id);
            var custom = PolicyRepository.ScheduleDays(db, user.Id);
            var baseMinutes = limit?.DailyMinutes ?? 120;
            var baseStart = limit?.ScheduleStart ?? "08:00";
            var baseEnd = limit?.ScheduleEnd ?? "22:00";
            var days = DayNames.Select(dn =>
            {
                var day = custom.FirstOrDefault(s => s.DayOfWeek == (int)dn.Day);
                return new
                {
                    dayOfWeek = (int)dn.Day,
                    dayName = dn.Name,
                    isCustom = day is not null,
                    dailyMinutes = day?.DailyMinutes ?? baseMinutes,
                    scheduleStart = day?.ScheduleStart ?? baseStart,
                    scheduleEnd = day?.ScheduleEnd ?? baseEnd,
                };
            }).ToList();
            var upcoming = PolicyRepository.ScheduleExceptions(db, user.Id, today).Select(e => new
            {
                id = e.Id,
                date = PolicyRepository.Date(e.Date),
                dailyMinutes = e.DailyMinutes,
                scheduleStart = e.ScheduleStart,
                scheduleEnd = e.ScheduleEnd,
            }).ToList();
            return Results.Ok(new
            {
                userId = user.Id,
                username = user.DisplayName,
                baseDailyMinutes = baseMinutes,
                baseScheduleStart = baseStart,
                baseScheduleEnd = baseEnd,
                days,
                upcomingExceptions = upcoming,
            });
        });
    }

    private static async Task<IResult> SaveScheduleAsync(HttpContext ctx, string deviceId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (await ReadObjectAsync(ctx) is not { } root || !TryLong(root, "userId", out var userId) || !TryInt(root, "baseDailyMinutes", out var baseMinutes))
            return InvalidBody();
        var baseStart = TimeOfDay(Text(root, "baseScheduleStart") ?? "08:00");
        var baseEnd = TimeOfDay(Text(root, "baseScheduleEnd") ?? "22:00");
        if (baseStart is null || baseEnd is null || string.CompareOrdinal(baseStart, baseEnd) >= 0)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidTimes);
        if (baseMinutes is < 1 or > DailyLimit.MaxMinutes)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidDailyMinutes);

        // The same rules as the PC route: a custom day with bad times is skipped, its minutes are clamped to 1..1440.
        var custom = new List<PolicyScheduleDay>();
        var cleared = new List<int>();
        if (root.TryGetProperty("days", out var daysElement) && daysElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in daysElement.EnumerateArray())
            {
                if (d.ValueKind != JsonValueKind.Object || !TryInt(d, "dayOfWeek", out var dayOfWeek) || dayOfWeek is < 0 or > 6
                    || !d.TryGetProperty("isCustom", out var isCustom) || isCustom.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    return InvalidBody();
                if (!isCustom.GetBoolean())
                {
                    cleared.Add(dayOfWeek);
                    continue;
                }
                if (!TryInt(d, "dailyMinutes", out var minutes))
                    return InvalidBody();
                var start = TimeOfDay(Text(d, "scheduleStart") ?? "08:00");
                var end = TimeOfDay(Text(d, "scheduleEnd") ?? "22:00");
                if (start is not null && end is not null && string.CompareOrdinal(start, end) < 0)
                    custom.Add(new PolicyScheduleDay(dayOfWeek, Math.Clamp(minutes, 1, DailyLimit.MaxMinutes), start, end));
            }
        }

        return Run(policy, (db, now) =>
        {
            if (UserOf(db, deviceId, userId) is not { } user)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.UserNotFound));
            PolicyRepository.SetLimit(db, user.Id, new PolicyLimit(baseMinutes, baseStart, baseEnd));
            foreach (var day in custom)
                PolicyRepository.SetScheduleDay(db, user.Id, day);
            foreach (var day in cleared)
                PolicyRepository.DeleteScheduleDay(db, user.Id, day);
            AuditLog.Write(db, now, Actor(ctx), "schedule", deviceId,
                $"user {user.Id}: {baseMinutes} min {baseStart}-{baseEnd}, {custom.Count} custom days");
            return PolicyChange.ForDevice(deviceId, Results.Ok(new { success = true, message = ServerTexts.ScheduleSaved }));
        });
    }

    private static async Task<IResult> AddExceptionAsync(HttpContext ctx, string deviceId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (await ReadObjectAsync(ctx) is not { } root || !TryLong(root, "userId", out var userId) || !TryInt(root, "dailyMinutes", out var minutes))
            return InvalidBody();
        if (ParseDate(Text(root, "date")) is not { } date)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidDate);
        var start = TimeOfDay(Text(root, "scheduleStart") ?? "08:00");
        var end = TimeOfDay(Text(root, "scheduleEnd") ?? "22:00");
        if (start is null || end is null || string.CompareOrdinal(start, end) >= 0)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidTimes);
        if (minutes is < 1 or > DailyLimit.MaxMinutes)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidDailyMinutes);

        return Run(policy, (db, now) =>
        {
            if (UserOf(db, deviceId, userId) is not { } user)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.UserNotFound));
            PolicyRepository.UpsertScheduleException(db, user.Id, new PolicyScheduleException(date, minutes, start, end), now);
            AuditLog.Write(db, now, Actor(ctx), "schedule_exception", deviceId,
                $"user {user.Id}: {PolicyRepository.Date(date)} {minutes} min {start}-{end}");
            return PolicyChange.ForDevice(deviceId, Results.Ok(new { success = true }));
        });
    }

    private static IResult DeleteException(HttpContext ctx, string deviceId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (!long.TryParse(ctx.Request.Query["id"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidId);

        return Run(policy, (db, now) =>
        {
            if (PolicyRepository.GetScheduleException(db, id) is not { } exception || UserOf(db, deviceId, exception.UserId) is null)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.ExceptionNotFound));
            PolicyRepository.DeleteScheduleException(db, id);
            AuditLog.Write(db, now, Actor(ctx), "schedule_exception.delete", deviceId,
                $"user {exception.UserId}: {PolicyRepository.Date(exception.Date)}");
            return PolicyChange.ForDevice(deviceId, Results.Ok(new { success = true }));
        });
    }

    // ── Settings (global, the allowlist of PolicySettings; the string forms of the PC) ──

    private const string True = "true";
    private const string False = "false";

    private static bool TelegramConfigured(ServerDatabase database) => database.Read(Telegram.TelegramStore.Bot).IsReady;

    private static IResult Settings(string deviceId, ServerDatabase database)
    {
        if (Find(database, deviceId) is null)
            return DeviceNotFound();
        var settings = database.Read(PolicyRepository.Settings);
        var defaults = MessageCatalog.Defaults(settings.GetValueOrDefault("language_preset"));
        string Get(string key, string fallback) => settings.TryGetValue(key, out var value) ? value : fallback;
        string Message(string key) => settings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : defaults[key];

        return Results.Ok(new
        {
            // server-telegram task 7.3: the bot of the server with a token and a Parent Chat.
            telegramConfigured = TelegramConfigured(database),
            telegramNotifySignIn = Get("telegram_notify_sign_in", True) == True,
            telegramNotifySignOut = Get("telegram_notify_sign_out", True) == True,
            telegramNotifyAdminLogon = Get("telegram_notify_admin_logon", True) == True,
            promptResponsePresets = Message(ChildMessageKeys.PromptResponsePresets),
            msgCategoryWarn = Message(ChildMessageKeys.CategoryWarn),
            msgCategorySuspended = Message(ChildMessageKeys.CategorySuspended),
            telegramNotifyBreak = Get("telegram_notify_break", False) == True,
            msgBreakWarn = Message(ChildMessageKeys.BreakWarn),
            msgBreakStart = Message(ChildMessageKeys.BreakStart),
            msgBreakRunning = Message(ChildMessageKeys.BreakRunning),
            msgProgramBlocked = Message(ChildMessageKeys.ProgramBlocked),
            notifyBlockedTelegram = Get("notify_blocked_telegram", "1") is not ("0" or False),
            probeLocksEnforced = Get("probe_locks_enforced", "0") == "1",
            probeWouldLockEvents = 0, // the events are on the PC
            // server-settings-editor: the same forms and the same values for a missing key as the PC route.
            maxDailyRequests = PolicySettingValues.MaxDailyRequestsForDisplay(settings.GetValueOrDefault(PolicySettingValues.MaxDailyRequestsKey)),
            alertIntervals = PolicySettingValues.AlertIntervalsForDisplay(settings.GetValueOrDefault(PolicySettingValues.AlertIntervalsKey)),
            languagePreset = LanguagePreset.Normalize(settings.GetValueOrDefault(PolicySettingValues.LanguagePresetKey)),
        });
    }

    private static async Task<IResult> SaveSettingsAsync(HttpContext ctx, string deviceId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is null)
            return DeviceNotFound();
        if (await ReadObjectAsync(ctx) is not { } root)
            return InvalidBody();

        // The guard key of ADR 0017 is never a setting of the parent: the revision builder adds it (category-breaks D10).
        if (root.TryGetProperty(PolicySettings.RequiresKey, out _) || root.TryGetProperty("policyRequires", out _))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.RequiresKeyRefused);

        // The same fields and stored forms as the PC route. The three values of server-settings-editor are checked
        // before any change.
        var values = PolicySettingValues.Read(root);
        if (values.Error is { } valueError)
            return Error(StatusCodes.Status400BadRequest, valueError);
        var changes = new List<(string Key, string Value)>();
        try
        {
            void Flag(string field, string key, string on, string off)
            {
                if (root.TryGetProperty(field, out var value))
                    changes.Add((key, value.GetBoolean() ? on : off));
            }
            void Message(string field, string key)
            {
                if (root.TryGetProperty(field, out var value) && !string.IsNullOrWhiteSpace(value.GetString()))
                    changes.Add((key, value.GetString()!.Trim()));
            }

            Flag("telegramNotifySignIn", "telegram_notify_sign_in", True, False);
            Flag("telegramNotifySignOut", "telegram_notify_sign_out", True, False);
            Flag("telegramNotifyAdminLogon", "telegram_notify_admin_logon", True, False);
            if (root.TryGetProperty("promptResponsePresets", out var presets))
                changes.Add((ChildMessageKeys.PromptResponsePresets, presets.GetString() ?? string.Empty));
            Message("msgCategoryWarn", ChildMessageKeys.CategoryWarn);
            Message("msgCategorySuspended", ChildMessageKeys.CategorySuspended);
            Flag("telegramNotifyBreak", "telegram_notify_break", True, False);
            Message("msgBreakWarn", ChildMessageKeys.BreakWarn);
            Message("msgBreakStart", ChildMessageKeys.BreakStart);
            Message("msgBreakRunning", ChildMessageKeys.BreakRunning);
            Message("msgProgramBlocked", ChildMessageKeys.ProgramBlocked);
            Flag("notifyBlockedTelegram", "notify_blocked_telegram", "1", "0");
            Flag("probeLocksEnforced", "probe_locks_enforced", "1", "0");
            if (values.MaxDailyRequests is { } maxRequests)
                changes.Add((PolicySettingValues.MaxDailyRequestsKey, maxRequests.ToString(CultureInfo.InvariantCulture)));
            if (values.AlertIntervals is { } alertIntervals)
                changes.Add((PolicySettingValues.AlertIntervalsKey, alertIntervals));
        }
        catch (InvalidOperationException)
        {
            return InvalidBody();
        }

        return Run(policy, (db, now) =>
        {
            var written = new List<string>();
            foreach (var (key, value) in changes)
            {
                PolicyRepository.SetSetting(db, key, value);
                written.Add(key);
            }
            // The preset switch runs after the texts of the body, as on the PC (SettingsRepository.ApplyLanguagePreset):
            // each unedited child text gets the default of the new preset, and each edited text stays.
            if (values.LanguagePreset is { } preset)
            {
                var stored = PolicyRepository.Settings(db);
                if (preset != LanguagePreset.Normalize(stored.GetValueOrDefault(PolicySettingValues.LanguagePresetKey)))
                {
                    var texts = ChildMessageKeys.All.ToDictionary(k => k, k => (string?)stored.GetValueOrDefault(k), StringComparer.Ordinal);
                    var plan = PresetSwitch.Plan(texts, preset);
                    PolicyRepository.SetSetting(db, PolicySettingValues.LanguagePresetKey, preset);
                    written.Add(PolicySettingValues.LanguagePresetKey);
                    foreach (var (key, text) in plan.Writes)
                    {
                        PolicyRepository.SetSetting(db, key, text);
                        if (!written.Contains(key))
                            written.Add(key);
                    }
                }
            }
            AuditLog.Write(db, now, Actor(ctx), "settings", null, string.Join(", ", written));
            return written.Count == 0
                ? PolicyChange.NoRevision(Results.Ok(new { success = true }))
                : PolicyChange.ForAll(Results.Ok(new { success = true }));
        });
    }

    // ── App Categories (global) ──

    private static IResult Categories(string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        var today = ZoneOf(device).Today(time.GetUtcNow());
        return database.Read(db =>
        {
            var limits = PolicyRepository.CategoryLimits(db);
            var modes = PolicyRepository.Modes(db);
            var names = PolicyRepository.Users(db, deviceId).ToDictionary(u => u.Sid, u => u, StringComparer.OrdinalIgnoreCase);
            var usageToday = UsageRepository.Range(db, deviceId, today, today)
                .Where(d => names.TryGetValue(d.Sid, out var u) && u.IsRestricted && !u.Removed)
                .SelectMany(d => d.Parse().CategoryUsage.Select(kv => new { username = names[d.Sid].DisplayName, category = kv.Key, minutes = kv.Value }))
                .ToList();
            return Results.Ok(new
            {
                categories = AppCategories.All.Select(c => new
                {
                    category = c.ToString(),
                    weekdayMinutes = limits[c].WeekdayMinutes,
                    weekendMinutes = limits[c].WeekendMinutes,
                    editable = c != AppCategory.System,
                    mode = CategoryModes.ToText(modes[c]),
                    modeEditable = CategoryModes.IsEditable(c),
                }),
                usageToday,
                maxMinutes = DailyLimit.MaxMinutes,
            });
        });
    }

    private static async Task<IResult> SetCategoryAsync(HttpContext ctx, string deviceId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is null)
            return DeviceNotFound();
        if (await ReadObjectAsync(ctx) is not { } root)
            return InvalidBody();
        if (!AppCategories.TryParse(Text(root, "category"), out var category))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.UnknownCategory);
        if (!TryReadMinutes(root, "weekdayMinutes", out var weekday) || !TryReadMinutes(root, "weekendMinutes", out var weekend))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidCategoryLimit);
        var limit = new DailyLimit(weekday, weekend);
        if (category == AppCategory.System && !limit.IsNone)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.SystemNoLimit);

        return Run(policy, (db, now) =>
        {
            PolicyRepository.SetCategoryLimit(db, category, limit);
            AuditLog.Write(db, now, Actor(ctx), "category", null,
                $"{category} {weekday?.ToString(CultureInfo.InvariantCulture) ?? "none"}/{weekend?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
            return PolicyChange.ForAll(Results.Ok(new { success = true }));
        });
    }

    /// <summary>
    /// Sets the Category Mode of one App Category for all devices (category-allow-deny, design D12). 409 if a PC without
    /// the feature <c>category_modes</c> cannot enforce the policy after the change (design D10).
    /// </summary>
    private static async Task<IResult> SetCategoryModeAsync(HttpContext ctx, string deviceId, string category, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is null)
            return DeviceNotFound();
        if (!AppCategories.TryParse(category, out var parsed))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.UnknownCategory);
        if (await ReadObjectAsync(ctx) is not { } root)
            return InvalidBody();
        if (!CategoryModes.TryParse(Text(root, "mode"), out var mode))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidMode);
        if (!CategoryModes.IsAllowed(parsed, mode))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.ModeNotAllowed);

        return Run(policy, (db, now) =>
        {
            PolicyRepository.SetMode(db, parsed, mode);
            if (OlderDeviceRefusal(db, null, now) is { } refusal)
                return PolicyChange.Refuse(refusal);
            AuditLog.Write(db, now, Actor(ctx), "category_mode", null, $"{parsed}: {CategoryModes.ToText(mode)}");
            return PolicyChange.ForAll(Results.Ok(new { success = true }));
        });
    }

    /// <summary>
    /// The 409 of design D10 (ADR 0017, decision 3) after the write of a change, or null: the Legacy Shape of the policy is
    /// not exact for a PC without <c>category_modes</c>. The caller returns it with <see cref="PolicyChange.Refuse"/>, which
    /// rolls the write back.
    /// </summary>
    /// <param name="deviceScope">The device of a change for one device, or null for a change for all devices.</param>
    private static IResult? OlderDeviceRefusal(DbSession db, string? deviceScope, DateTimeOffset now)
    {
        var devices = RevisionBuilder.DevicesWithoutExactShape(db, deviceScope, now);
        return devices.Count == 0 ? null : Error(StatusCodes.Status409Conflict, ServerTexts.CategoryModesUnsupported(devices.Select(d => d.Name)));
    }

    // ── App Rules (global or device-scoped, design D10) ──

    private static IResult AppRules(string deviceId, ServerDatabase database)
    {
        if (Find(database, deviceId) is null)
            return DeviceNotFound();
        var (rules, modes) = database.Read(db => (PolicyRepository.RulesForDevice(db, deviceId), PolicyRepository.Modes(db)));
        return Results.Ok(new
        {
            rules = rules.Select(r => new
            {
                id = r.Id,
                matchType = r.MatchType,
                pattern = r.Pattern,
                category = r.Category,
                weekdayMinutes = r.WeekdayMinutes,
                weekendMinutes = r.WeekendMinutes,
                isDefault = r.IsDefault,
                // The Effective Block (read only); the Rule Exception is the stored value.
                blocked = EffectiveBlock.Of(r.ToAppRule(), modes),
                exception = RuleExceptions.ToText(r.Exception),
                defaultBrowser = PolicyRepository.ParseMatchType(r.MatchType) is { } type && CategoryDefaults.IsBlockedBrowser(type, r.Pattern),
                // Server only: the Device ID of a rule for this device, or null for a rule for all devices.
                deviceScope = r.DeviceScope,
            }),
        });
    }

    private sealed record RuleInput(RuleMatchType MatchType, string Pattern, AppCategory Category, DailyLimit? AppLimit, RuleException? Exception, bool DeviceScope);

    /// <summary>Reads an App Rule as the PC route does. <c>deviceScope</c> (server only) is optional.</summary>
    private static async Task<(RuleInput? Rule, string? Error)> ReadRuleAsync(HttpContext ctx)
    {
        if (await ReadObjectAsync(ctx) is not { } root)
            return (null, ServerTexts.InvalidBody);
        if (PolicyRepository.ParseMatchType(Text(root, "matchType")) is not { } matchType)
            return (null, ServerTexts.InvalidMatchType);
        var pattern = Text(root, "pattern") ?? "";
        if (!AppCategories.TryParse(Text(root, "category"), out var category))
            return (null, ServerTexts.UnknownCategory);
        if (!TryReadMinutes(root, "weekdayMinutes", out var weekday) || !TryReadMinutes(root, "weekendMinutes", out var weekend))
            return (null, ServerTexts.InvalidAppLimit);
        RuleException? exception = null;
        if (root.TryGetProperty("exception", out var e) && e.ValueKind != JsonValueKind.Null)
        {
            if (e.ValueKind != JsonValueKind.String || !RuleExceptions.TryParse(e.GetString(), out var parsed))
                return (null, ServerTexts.InvalidException);
            exception = parsed;
        }
        // An open page of the version before category-allow-deny sends only the block switch. The server never drops it
        // silently (design D12).
        else if (root.TryGetProperty("blocked", out var b) && b.ValueKind != JsonValueKind.Null)
        {
            return (null, ServerTexts.ReloadPage);
        }
        var deviceScope = root.TryGetProperty("deviceScope", out var s) && s.ValueKind == JsonValueKind.True;
        var appLimit = weekday is null && weekend is null ? null : new DailyLimit(weekday, weekend);
        return (new RuleInput(matchType, pattern, category, appLimit, exception, deviceScope), null);
    }

    private static async Task<IResult> AddRuleAsync(HttpContext ctx, string deviceId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        var (rule, error) = await ReadRuleAsync(ctx);
        if (rule is null)
            return Error(StatusCodes.Status400BadRequest, error!);
        if (rule.DeviceScope && device.IsRemoved)
            return DeviceGone();
        var exception = rule.Exception ?? RuleException.Inherit;
        if (AppRule.Validate(rule.MatchType, rule.Pattern, rule.Category, rule.AppLimit, exception, RevisionBuilder.ServerProtectedPrograms) is { } invalid)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidRule + invalid);
        var pattern = AppRule.NormalizePattern(rule.MatchType, rule.Pattern)!;
        var type = PolicyRepository.MatchTypeName(rule.MatchType);
        var scope = rule.DeviceScope ? deviceId : null;

        return Run(policy, (db, now) =>
        {
            if (PolicyRepository.RuleKeyExists(db, type, pattern, scope, null))
                return PolicyChange.Refuse(Error(StatusCodes.Status409Conflict, ServerTexts.RuleExists));
            var id = PolicyRepository.InsertRule(db, type, pattern, rule.Category, rule.AppLimit, false, exception, scope, now);
            if (OlderDeviceRefusal(db, scope, now) is { } refusal)
                return PolicyChange.Refuse(refusal);
            AuditLog.Write(db, now, Actor(ctx), "app_rule.add", scope, $"{id}: {type} {pattern} -> {rule.Category}, exception {RuleExceptions.ToText(exception)}");
            var result = Results.Ok(new { success = true, id });
            return scope is null ? PolicyChange.ForAll(result) : PolicyChange.ForDevice(deviceId, result);
        });
    }

    private static async Task<IResult> UpdateRuleAsync(HttpContext ctx, string deviceId, long id, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is null)
            return DeviceNotFound();
        var (rule, error) = await ReadRuleAsync(ctx);
        if (rule is null)
            return Error(StatusCodes.Status400BadRequest, error!);
        var pattern = AppRule.NormalizePattern(rule.MatchType, rule.Pattern);
        var type = PolicyRepository.MatchTypeName(rule.MatchType);

        return Run(policy, (db, now) =>
        {
            if (PolicyRepository.GetRule(db, id) is not { } stored || (stored.DeviceScope is not null && stored.DeviceScope != deviceId))
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.RuleNotFound));
            // A missing "exception" keeps the stored one, as on the PC.
            var exception = rule.Exception ?? stored.Exception;
            if (AppRule.Validate(rule.MatchType, rule.Pattern, rule.Category, rule.AppLimit, exception, RevisionBuilder.ServerProtectedPrograms) is { } invalid)
                return PolicyChange.Refuse(Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidRule + invalid));
            if (PolicyRepository.RuleKeyExists(db, type, pattern!, stored.DeviceScope, id))
                return PolicyChange.Refuse(Error(StatusCodes.Status409Conflict, ServerTexts.RuleExists));
            PolicyRepository.UpdateRule(db, id, type, pattern!, rule.Category, rule.AppLimit, exception);
            if (OlderDeviceRefusal(db, stored.DeviceScope, now) is { } refusal)
                return PolicyChange.Refuse(refusal);
            AuditLog.Write(db, now, Actor(ctx), "app_rule.change", stored.DeviceScope, $"{id}: {type} {pattern} -> {rule.Category}, exception {RuleExceptions.ToText(exception)}");
            var result = Results.Ok(new { success = true });
            return stored.DeviceScope is null ? PolicyChange.ForAll(result) : PolicyChange.ForDevice(deviceId, result);
        });
    }

    private static IResult DeleteRule(HttpContext ctx, string deviceId, long id, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is null)
            return DeviceNotFound();
        return Run(policy, (db, now) =>
        {
            if (PolicyRepository.GetRule(db, id) is not { } stored || (stored.DeviceScope is not null && stored.DeviceScope != deviceId))
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.RuleNotFound));
            PolicyRepository.DeleteRule(db, id);
            if (OlderDeviceRefusal(db, stored.DeviceScope, now) is { } refusal)
                return PolicyChange.Refuse(refusal);
            AuditLog.Write(db, now, Actor(ctx), "app_rule.delete", stored.DeviceScope, $"{id}: {stored.MatchType} {stored.Pattern}");
            var result = Results.Ok(new { success = true });
            return stored.DeviceScope is null ? PolicyChange.ForAll(result) : PolicyChange.ForDevice(deviceId, result);
        });
    }

    // ── Blocked starts (from the day summaries; the names and paths are untrusted text) ──

    private static IResult BlockedStarts(HttpContext ctx, string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        var dateText = ctx.Request.Query["date"].ToString();
        DateOnly date;
        if (string.IsNullOrWhiteSpace(dateText))
            date = ZoneOf(device).Today(time.GetUtcNow());
        else if (ParseDate(dateText) is { } parsed)
            date = parsed;
        else
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidDate);

        return database.Read(db =>
        {
            var names = PolicyRepository.Users(db, deviceId).ToDictionary(u => u.Sid, u => u.DisplayName, StringComparer.OrdinalIgnoreCase);
            var starts = UsageRepository.Range(db, deviceId, date, date).SelectMany(d => d.Parse().BlockedStarts.Select(s => new
            {
                username = names.GetValueOrDefault(d.Sid, d.Sid),
                fileName = s.FileName,
                exePath = s.ExePath,
                closedCount = s.ClosedCount,
                suspendedCount = s.SuspendedCount,
                firstAt = s.FirstAt,
                lastAt = s.LastAt,
            })).ToList();
            return Results.Ok(new { date = PolicyRepository.Date(date), starts });
        });
    }

    // ── Breaks ──

    /// <param name="plan">The Break Plan of today (even-break-pacing, design D8), from the policy and the usage of today.</param>
    /// <param name="offToday">True on a day with Breaks Off Today (bedtime-extension, design D6).</param>
    private static object BreakItem(PolicyUserRow user, PolicyBreakRule rule, BreakPace? plan, bool offToday) => new
    {
        userId = user.Id,
        username = user.DisplayName,
        enabled = rule.Enabled,
        useMinutes = rule.UseMinutes,
        breakMinutes = rule.BreakMinutes,
        continuousUseMinutes = 0, // live state of the PC
        breakEndsAt = (string?)null,
        breakPointMinutes = (int?)null, // live state of the PC
        todayPlan = PlanItem(plan),
        offToday,
    };

    /// <summary>The field <c>todayPlan</c>: the same shape as on the PC, null without a plan.</summary>
    private static object? PlanItem(BreakPace? pace) => pace is null ? null : new
    {
        blocks = pace.Blocks,
        blockMinutes = pace.BlockMinutes,
        breaks = pace.Breaks,
        // bonus-into-current-block, design D5: the minutes of the day with the Bonus Minutes; the bonus adds no block.
        playMinutes = pace.DayMinutes,
        bonusMinutes = pace.BonusMinutes,
    };

    private static BreakPace? SessionPlan(DbSession db, string deviceId, PolicyUserRow user, PolicyBreakRule rule, DateOnly today) =>
        TodayBreakPlans.Session(db, deviceId, user, new BreakRule(rule.Enabled, rule.UseMinutes, rule.BreakMinutes), today);

    private static IResult Breaks(string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        var today = ZoneOf(device).Today(time.GetUtcNow());
        return database.Read(db => Results.Ok(PolicyRepository.Users(db, deviceId)
            .Where(u => u.IsRestricted && !u.Removed)
            .Select(u =>
            {
                var rule = PolicyRepository.EffectiveBreakRule(db, u.Id);
                return BreakItem(u, rule, SessionPlan(db, deviceId, u, rule, today), ServerToday.IsBreaksOff(db, u.Id, today));
            })
            .ToList()));
    }

    private static async Task<IResult> SetBreakRuleAsync(HttpContext ctx, string deviceId, long userId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (await ReadObjectAsync(ctx) is not { } root
            || !root.TryGetProperty("enabled", out var enabled) || enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !TryInt(root, "useMinutes", out var useMinutes) || !TryInt(root, "breakMinutes", out var breakMinutes))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.BreakFieldsRequired);
        var rule = new BreakRule(enabled.GetBoolean(), useMinutes, breakMinutes);
        if (!rule.IsValid)
            return Error(StatusCodes.Status400BadRequest,
                ServerTexts.InvalidBreakRule(BreakRule.MinUseMinutes, BreakRule.MaxUseMinutes, BreakRule.MinBreakMinutes, BreakRule.MaxBreakMinutes));

        return Run(policy, (db, now) =>
        {
            if (UserOf(db, deviceId, userId) is not { IsRestricted: true } user)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser));
            var stored = new PolicyBreakRule(rule.Enabled, rule.UseMinutes, rule.BreakMinutes);
            PolicyRepository.SetBreakRule(db, user.Id, stored, now);
            AuditLog.Write(db, now, Actor(ctx), "break_rule", deviceId, $"user {user.Id}: {rule}");
            var today = ZoneOf(device).Today(now);
            return PolicyChange.ForDevice(deviceId,
                Results.Ok(BreakItem(user, stored, SessionPlan(db, deviceId, user, stored, today), ServerToday.IsBreaksOff(db, user.Id, today))));
        });
    }

    // ── Category Breaks (category-breaks, design D10, D11) ──

    private static object CategoryBreakItem(AppCategory category, PolicyCategoryBreakRule? rule, BreakPace? plan) => new
    {
        category = category.ToString(),
        enabled = rule?.Enabled ?? false,
        useMinutes = rule?.UseMinutes ?? CategoryBreakRule.FormDefault.UseMinutes,
        breakMinutes = rule?.BreakMinutes ?? CategoryBreakRule.FormDefault.BreakMinutes,
        playMinutes = 0, // live state of the PC
        breakEndsAt = (string?)null,
        breakPointMinutes = (int?)null, // live state of the PC
        todayPlan = PlanItem(plan),
    };

    /// <summary>The Break Plan of today of a category of the user (even-break-pacing, design D8), or null.</summary>
    private static BreakPace? CategoryPlan(DbSession db, string deviceId, PolicyUserRow user, AppCategory category,
        PolicyCategoryBreakRule? rule, DateOnly today) =>
        rule is null
            ? null
            : TodayBreakPlans.Category(PolicyRepository.CategoryLimits(db).GetValueOrDefault(category),
                new CategoryBreakRule(rule.Enabled, rule.UseMinutes, rule.BreakMinutes),
                TodayBreakPlans.TodayBonus(db, deviceId, user.Sid, user.Id, today), today);

    private static object CategoryBreakUser(DbSession db, string deviceId, PolicyUserRow user, bool deviceSupported, DateOnly today)
    {
        var rules = PolicyRepository.CategoryBreakRules(db, user.Id)
            .ToDictionary(r => AppCategories.TryParse(r.Category, out var c) ? c : AppCategory.System, r => r);
        return new
        {
            userId = user.Id,
            username = user.DisplayName,
            deviceSupported,
            categories = CategoryBreakRule.AllowedCategories.Select(c =>
            {
                var rule = rules.GetValueOrDefault(c);
                return CategoryBreakItem(c, rule, CategoryPlan(db, deviceId, user, c, rule, today));
            }).ToList(),
            offToday = ServerToday.IsBreaksOff(db, user.Id, today),
        };
    }

    private static IResult CategoryBreaks(string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        var today = ZoneOf(device).Today(time.GetUtcNow());
        return database.Read(db =>
        {
            var supported = DeviceRepository.HasPolicyFeature(db, deviceId, PolicyFeatures.CategoryBreaks);
            return Results.Ok(PolicyRepository.Users(db, deviceId)
                .Where(u => u.IsRestricted && !u.Removed)
                .Select(u => CategoryBreakUser(db, deviceId, u, supported, today))
                .ToList());
        });
    }

    private static IResult? CategoryError(string text, out AppCategory category)
    {
        if (!AppCategories.TryParse(text, out category))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.CategoryBreakUnknownCategory);
        if (!CategoryBreakRule.IsAllowedCategory(category))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.CategoryBreakSystem);
        return null;
    }

    /// <summary>
    /// Stores a Category Break Rule of one user and category. A rule that is on needs a device with the feature
    /// <c>category_breaks</c> (409, ADR 0017 decision 3); a rule that is off is always accepted. The change makes a new
    /// revision for this device only.
    /// </summary>
    private static async Task<IResult> SetCategoryBreakRuleAsync(HttpContext ctx, string deviceId, long userId, string category,
        ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (CategoryError(category, out var parsed) is { } categoryError)
            return categoryError;
        // The order of the checks of the PC: the user (404) before the body (400).
        if (database.Read(db => UserOf(db, deviceId, userId)) is not { IsRestricted: true })
            return Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser);
        if (await ReadObjectAsync(ctx) is not { } root
            || !root.TryGetProperty("enabled", out var enabled) || enabled.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !TryInt(root, "useMinutes", out var useMinutes) || !TryInt(root, "breakMinutes", out var breakMinutes))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.BreakFieldsRequired);
        var rule = new CategoryBreakRule(enabled.GetBoolean(), useMinutes, breakMinutes);
        if (!rule.IsValid)
            return Error(StatusCodes.Status400BadRequest, ServerTexts.InvalidCategoryBreakRule(
                CategoryBreakRule.MinUseMinutes, CategoryBreakRule.MaxUseMinutes, CategoryBreakRule.MinBreakMinutes, CategoryBreakRule.MaxBreakMinutes));

        return Run(policy, (db, now) =>
        {
            if (UserOf(db, deviceId, userId) is not { IsRestricted: true } user)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser));
            if (rule.Enabled && !DeviceRepository.HasPolicyFeature(db, deviceId, PolicyFeatures.CategoryBreaks))
                return PolicyChange.Refuse(Error(StatusCodes.Status409Conflict, ServerTexts.CategoryBreaksUnsupported));
            PolicyRepository.SetCategoryBreakRule(db, user.Id, parsed, rule);
            if (OlderDeviceRefusal(db, deviceId, now) is { } refusal)
                return PolicyChange.Refuse(refusal);
            AuditLog.Write(db, now, Actor(ctx), "category_break_rule", deviceId, $"user {user.Id} {parsed}: {rule}");
            var stored = new PolicyCategoryBreakRule(parsed.ToString(), rule.Enabled, rule.UseMinutes, rule.BreakMinutes);
            var today = ZoneOf(device).Today(now);
            return PolicyChange.ForDevice(deviceId, Results.Ok(CategoryBreakItem(parsed, stored, CategoryPlan(db, deviceId, user, parsed, stored, today))));
        });
    }

    /// <summary>
    /// The end of a Category Break reaches the PC as the Server Command <c>end_category_break</c> (design D8). The server
    /// does not know if a Category Break runs: it answers 202 with the command, as the end of a Break; the PC answers
    /// <c>no_break</c> if none runs. Only a device with the feature <c>category_breaks</c> gets the command (409 else).
    /// </summary>
    private static IResult EndCategoryBreak(HttpContext ctx, string deviceId, long userId, string category, ServerDatabase database,
        CommandService commands)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (CategoryError(category, out var parsed) is { } categoryError)
            return categoryError;
        if (database.Read(db => UserOf(db, deviceId, userId)) is not { IsRestricted: true } user)
            return Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser);
        CommandRow command;
        try
        {
            command = commands.Send(deviceId, ServerCommandKind.EndCategoryBreak, user.Sid,
                new ServerCommandParameters(Category: parsed.ToString()), Actor(ctx));
        }
        catch (FeatureMissingException)
        {
            return Error(StatusCodes.Status409Conflict, ServerTexts.CategoryBreaksUnsupported);
        }
        return Results.Json(new { ended = false, queued = true, commandId = command.CommandId, state = command.State },
            statusCode: StatusCodes.Status202Accepted);
    }

    /// <summary>
    /// The end of a Break reaches the PC as the Server Command <c>end_break</c> (spec usage-breaks, design D18). The server
    /// does not know if a Break runs: it answers 202 with the command; the PC answers <c>no_break</c> if none runs.
    /// </summary>
    private static IResult EndBreak(HttpContext ctx, string deviceId, long userId, ServerDatabase database, CommandService commands)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (database.Read(db => UserOf(db, deviceId, userId)) is not { IsRestricted: true } user)
            return Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser);
        var command = commands.Send(deviceId, ServerCommandKind.EndBreak, user.Sid, null, Actor(ctx));
        return Results.Json(new { ended = false, queued = true, commandId = command.CommandId, state = command.State },
            statusCode: StatusCodes.Status202Accepted);
    }

    // ── Today (bedtime-extension, design D3, D4, D6) ──

    /// <summary>One item of the today routes: the same shape as on the PC.</summary>
    internal static object TodayJson(ServerTodayItem item) => new
    {
        userId = item.UserId,
        username = item.Username,
        date = PolicyRepository.Date(item.Date),
        scheduleStart = item.Start is { } start ? TodayEnd.Text(start) : null,
        scheduleEnd = item.End is { } end ? TodayEnd.Text(end) : null,
        normalEnd = item.NormalEnd is { } normal ? TodayEnd.Text(normal) : null,
        extended = item.Extended,
        breaksOff = item.BreaksOff,
        breaksFeature = item.BreaksFeature,
    };

    private static IResult Today(string deviceId, ServerDatabase database, TimeProvider time)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        var today = ZoneOf(device).Today(time.GetUtcNow());
        return database.Read(db => Results.Ok(PolicyRepository.Users(db, deviceId)
            .Where(u => u.IsRestricted && !u.Removed)
            .OrderBy(u => u.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(u => TodayJson(ServerToday.Item(db, deviceId, u, today)))
            .ToList()));
    }

    /// <summary>
    /// The Bedtime Extension: <c>{"addMinutes":30|60}</c> or <c>{"noEnd":true}</c>. It writes the exception of today and
    /// makes a revision for this device; a refusal (no schedule, already 23:59) answers 409 and changes nothing.
    /// </summary>
    private static async Task<IResult> BedtimeAsync(HttpContext ctx, string deviceId, long userId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (database.Read(db => UserOf(db, deviceId, userId)) is not { IsRestricted: true })
            return Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser);
        if (await ReadObjectAsync(ctx) is not { } root)
            return InvalidBody();
        int? add = null;
        if (!(root.TryGetProperty("noEnd", out var noEnd) && noEnd.ValueKind == JsonValueKind.True))
        {
            if (!TryInt(root, "addMinutes", out var minutes) || !TodayEnd.IsValidAddMinutes(minutes))
                return Error(StatusCodes.Status400BadRequest, ServerTexts.BedtimeFieldsRequired);
            add = minutes;
        }

        return Run(policy, (db, now) =>
        {
            if (UserOf(db, deviceId, userId) is not { IsRestricted: true } user)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser));
            var today = ZoneOf(device).Today(now);
            var refusal = ServerToday.Bedtime(db, user, today, add, now);
            if (refusal != ServerTodayRefusal.None)
                return PolicyChange.Refuse(Error(StatusCodes.Status409Conflict, ServerToday.Text(refusal)));
            var item = ServerToday.Item(db, deviceId, user, today);
            AuditLog.Write(db, now, Actor(ctx), "bedtime", deviceId,
                $"user {user.Id}: end {PolicyRepository.Date(today)} {(item.End is { } e ? TodayEnd.Text(e) : "-")}");
            return PolicyChange.ForDevice(deviceId, Results.Ok(TodayJson(item)));
        });
    }

    /// <summary>
    /// Breaks Off Today: <c>{"off":true|false}</c>. On needs a PC with the feature <c>breaks_off_today</c> (409 else);
    /// the change makes a revision for this device.
    /// </summary>
    private static async Task<IResult> BreaksOffAsync(HttpContext ctx, string deviceId, long userId, ServerDatabase database, PolicyService policy)
    {
        if (Find(database, deviceId) is not { } device)
            return DeviceNotFound();
        if (device.IsRemoved)
            return DeviceGone();
        if (database.Read(db => UserOf(db, deviceId, userId)) is not { IsRestricted: true })
            return Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser);
        if (await ReadObjectAsync(ctx) is not { } root || !root.TryGetProperty("off", out var offProp)
            || offProp.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return Error(StatusCodes.Status400BadRequest, ServerTexts.BreaksOffFieldRequired);
        var off = offProp.GetBoolean();

        return Run(policy, (db, now) =>
        {
            if (UserOf(db, deviceId, userId) is not { IsRestricted: true } user)
                return PolicyChange.Refuse(Error(StatusCodes.Status404NotFound, ServerTexts.NoRestrictedUser));
            var today = ZoneOf(device).Today(now);
            var refusal = ServerToday.SetBreaksOff(db, deviceId, user, today, off);
            if (refusal != ServerTodayRefusal.None)
                return PolicyChange.Refuse(Error(StatusCodes.Status409Conflict, ServerToday.Text(refusal)));
            AuditLog.Write(db, now, Actor(ctx), "breaks_off_today", deviceId, $"user {user.Id}: {(off ? "off" : "on")} {PolicyRepository.Date(today)}");
            return PolicyChange.ForDevice(deviceId, Results.Ok(TodayJson(ServerToday.Item(db, deviceId, user, today))));
        });
    }
}
