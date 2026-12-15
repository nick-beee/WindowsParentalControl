using ParentalControl.Domain.Categories;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Security;

namespace ParentalControl.Server.Policy;

/// <summary>The full policy of a device is not valid: the change rolls back and the admin route answers 400.</summary>
public sealed class PolicyRefusedException(string message) : Exception(message);

/// <summary>
/// Builds and signs the Policy Revision of one device (design D6, D8; spec "Each policy change makes a signed Policy
/// Revision"). The revision has the complete policy of the device: its users with their per-user policy (also the
/// Category Break Rules), the App Categories, the App Rules for all devices and for this device, the settings (with the
/// guard key <c>policy_requires</c> of ADR 0017 when a Category Break Rule is on) and the open Bonus Grants. The order of
/// each list is fixed, so the same policy gives the same document except the number and the time.
/// <para>
/// A device that does not report <c>category_modes</c> gets the Legacy Shape of the same policy (category-allow-deny,
/// design D9; ADR 0020), see <see cref="ShapeFor"/>.
/// </para>
/// </summary>
public static class RevisionBuilder
{
    /// <summary>The server keeps this many revisions per device. The newest one is always kept.</summary>
    public const int KeptRevisions = 20;

    /// <summary>
    /// A stand-in for the protected programs of a PC: the default Windows folder and the default install folder of
    /// Parental Control. The PC checks each revision with its own <c>ProtectedPrograms</c> and refuses the whole revision
    /// for a block on a protected folder. The server does not know the folders of the PC, so it refuses a block on the
    /// default folders before it signs; a PC with other folders can still refuse a revision (design notes, server routes).
    /// </summary>
    public static ProtectedPrograms ServerProtectedPrograms { get; } = new(
        @"C:\Windows",
        [@"C:\Program Files\ParentalControl"],
        new TrustedWebView2(@"C:\Program Files (x86)", @"C:\Program Files"));

    /// <summary>
    /// The policy of the device for the day <paramref name="today"/> in its Control Time Zone, in the full shape: with the
    /// Category Modes, the Rule Exceptions and the category Browser.
    /// </summary>
    public static PolicyContent BuildContent(DbSession db, string deviceId, DateOnly today)
    {
        var users = PolicyRepository.Users(db, deviceId).Select(u => new PolicyUser(
            u.Sid,
            u.DisplayName,
            u.IsRestricted,
            PolicyRepository.GetLimit(db, u.Id),
            PolicyRepository.ScheduleDays(db, u.Id),
            PolicyRepository.ScheduleExceptions(db, u.Id, today)
                .Select(e => new PolicyScheduleException(e.Date, e.DailyMinutes, e.ScheduleStart, e.ScheduleEnd)).ToList(),
            PolicyRepository.GetBreakRule(db, u.Id),
            u.Removed,
            // category-breaks: each user has the field, also as an empty list (ADR 0017, decision 6).
            PolicyRepository.CategoryBreakRules(db, u.Id),
            // bedtime-extension (design D4): only the day of today; a day before today is not in the revision.
            PolicyRepository.GetBreaksOffDate(db, u.Id) is { } off && off == today ? off : null)).ToList();

        var limits = PolicyRepository.CategoryLimits(db);
        var modes = PolicyRepository.Modes(db);
        var categories = AppCategories.All
            .Select(c => new PolicyAppCategory(c.ToString(), limits[c].WeekdayMinutes, limits[c].WeekendMinutes, CategoryModes.ToText(modes[c])))
            .ToList();
        var rules = EffectiveRules(PolicyRepository.RulesForDevice(db, deviceId))
            .Select(r => new PolicyAppRule(r.MatchType, r.Pattern, r.Category, r.WeekdayMinutes, r.WeekendMinutes, r.IsDefault,
                LegacyShape.OfRule(r.ToAppRule(), modes, ServerProtectedPrograms).IsBlocked, RuleExceptions.ToText(r.Exception)))
            .ToList();

        var grants = PolicyRepository.Grants(db, deviceId, today.AddDays(-1), today)
            .Select(g => new PolicyBonusGrant(g.GrantId, g.Sid, g.Date, g.Minutes)).ToList();

        return new PolicyContent(users, categories, rules,
            PolicyRepository.Settings(db), grants);
    }

    /// <summary>
    /// The App Rules of a device: the rules for all devices and the rules of this device, in the order of their ids. A
    /// rule of this device replaces a rule for all devices with the same match type and pattern (without letter case),
    /// because the PC refuses a revision with the same rule two times.
    /// </summary>
    public static List<AppRuleRow> EffectiveRules(IEnumerable<AppRuleRow> rows)
    {
        var list = rows.ToList();
        var scopedKeys = list.Where(r => r.DeviceScope is not null).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return list
            .Where(r => r.DeviceScope is not null || !scopedKeys.Contains(Key(r)))
            .ToList();

        static string Key(AppRuleRow r) => r.MatchType + "\n" + r.Pattern;
    }

    /// <summary>
    /// The shape of the policy for the device, with the guard key (category-allow-deny, design D9):
    /// <list type="number">
    /// <item>The device reports <c>category_modes</c>: the full shape.</item>
    /// <item>Else, if the Legacy Shape is exact: the Legacy Shape. The PC enforces the same with it.</item>
    /// <item>Else (a downgraded PC, or a race between a poll and a change): the full shape with <c>category_modes</c> in the
    /// guard key, so the PC refuses the whole revision and keeps its last policy (fail closed, ADR 0017).</item>
    /// </list>
    /// </summary>
    /// <param name="content">A policy in the full shape that <see cref="PolicyContentValidator"/> accepts.</param>
    public static PolicyContent ShapeFor(PolicyContent content, bool knowsCategoryModes)
    {
        if (knowsCategoryModes)
            return PolicyFeatures.WithGuard(content);
        var legacy = LegacyShape.Project(content, ServerProtectedPrograms);
        return legacy.Exact ? PolicyFeatures.WithGuard(legacy.Content) : PolicyFeatures.WithGuard(content, requireCategoryModes: true);
    }

    /// <summary>
    /// The active devices without the feature <c>category_modes</c> for which the Legacy Shape of the stored policy is not
    /// exact (design D10). The admin routes call it after their write, in the same transaction, and refuse the change if
    /// the list is not empty.
    /// </summary>
    /// <param name="deviceId">Only this device, or null for each device that is not removed.</param>
    public static List<DeviceRow> DevicesWithoutExactShape(DbSession db, string? deviceId, DateTimeOffset nowUtc)
    {
        var devices = deviceId is null ? DeviceRepository.All(db) : DeviceRepository.Get(db, deviceId) is { } one ? [one] : [];
        return devices
            .Where(d => !d.IsRemoved && !DeviceRepository.HasPolicyFeature(db, d.DeviceId, PolicyFeatures.CategoryModes)
                        && !LegacyShape.Project(BuildContent(db, d.DeviceId, DeviceClock.ZoneOf(d.ControlTimeZone).Today(nowUtc)), ServerProtectedPrograms).Exact)
            .ToList();
    }

    /// <summary>
    /// True if the newest revision has the wrong shape for what the device reports now: it knows <c>category_modes</c> and
    /// has the Legacy Shape (the PC got this version), or it does not know it and has the full shape without the guard key
    /// (the PC was downgraded). Then the poll builds a new revision; else the PC would wait for the next policy change.
    /// </summary>
    public static bool HasOtherShape(DbSession db, string deviceId)
    {
        if (NewestAfter(db, deviceId, 0) is not { } newest)
            return false;
        var policy = PolicyJson.Deserialize<PolicyRevisionDocument>(newest.Document).Policy;
        var hasModes = policy.AppCategories.Any(c => c.Mode is not null);
        if (DeviceRepository.HasPolicyFeature(db, deviceId, PolicyFeatures.CategoryModes))
            return !hasModes;
        return hasModes && !PolicyFeatures.ParseReported(policy.Settings.GetValueOrDefault(PolicySettings.RequiresKey))
            .Contains(PolicyFeatures.CategoryModes, StringComparer.Ordinal);
    }

    /// <summary>
    /// Builds the next revision of the device, checks it with the rules of the PC, signs its exact bytes and stores them.
    /// Throws <see cref="PolicyRefusedException"/> if the PC would refuse the policy. Returns the new number.
    /// </summary>
    public static long BuildAndStore(DbSession db, ServerSigningKey key, string deviceId, DateTimeOffset nowUtc)
    {
        var device = DeviceRepository.Get(db, deviceId) ?? throw new InvalidOperationException($"The device {deviceId} does not exist.");
        var today = DeviceClock.ZoneOf(device.ControlTimeZone).Today(nowUtc);
        var content = BuildContent(db, deviceId, today);

        var check = PolicyContentValidator.Validate(content, ServerProtectedPrograms);
        if (!check.IsValid)
            throw new PolicyRefusedException(check.Error!);
        var badKey = content.Settings.Keys.FirstOrDefault(k => !PolicySettings.IsAllowed(k));
        if (badKey is not null)
            throw new PolicyRefusedException($"The settings key '{badKey}' is not in the allowlist.");

        // ADR 0017, decision 1: a revision with a Category Break Rule that is on gets the guard key, so a PC that does not
        // know category breaks refuses the whole revision and keeps its last policy (fail closed). ADR 0020: the shape.
        content = ShapeFor(content, DeviceRepository.HasPolicyFeature(db, deviceId, PolicyFeatures.CategoryModes));

        var number = checked(DeviceRepository.NewestRevision(db, deviceId) + 1);
        var document = PolicyJson.Serialize(new PolicyRevisionDocument(deviceId, number, nowUtc, content));
        var signature = key.Sign(document);
        db.Execute(
            """
            INSERT INTO revisions (device_id, revision, document, signature, created_at_utc)
            VALUES ($device, $revision, $document, $signature, $now)
            """,
            ("$device", deviceId), ("$revision", number), ("$document", document), ("$signature", signature),
            ("$now", DbSession.Time(nowUtc)));
        db.Execute("DELETE FROM revisions WHERE device_id = $device AND revision <= $oldest",
            ("$device", deviceId), ("$oldest", number - KeptRevisions));
        return number;
    }

    /// <summary>The newest stored revision of the device with a number above <paramref name="after"/>, or null.</summary>
    public static SignedDocument? NewestAfter(DbSession db, string deviceId, long after) => db.QuerySingle(
        "SELECT document, signature FROM revisions WHERE device_id = $device AND revision > $after ORDER BY revision DESC LIMIT 1",
        r => new SignedDocument((byte[])r[0], (byte[])r[1]),
        ("$device", deviceId), ("$after", after));
}
