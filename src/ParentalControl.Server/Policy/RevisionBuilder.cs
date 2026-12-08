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

    /// <summary>The policy of the device for the day <paramref name="today"/> in its Control Time Zone.</summary>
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
        var categories = AppCategories.All
            .Select(c => new PolicyAppCategory(c.ToString(), limits[c].WeekdayMinutes, limits[c].WeekendMinutes)).ToList();

        var grants = PolicyRepository.Grants(db, deviceId, today.AddDays(-1), today)
            .Select(g => new PolicyBonusGrant(g.GrantId, g.Sid, g.Date, g.Minutes)).ToList();

        return new PolicyContent(users, categories, EffectiveRules(PolicyRepository.RulesForDevice(db, deviceId)),
            PolicyRepository.Settings(db), grants);
    }

    /// <summary>
    /// The App Rules of a device: the rules for all devices and the rules of this device, in the order of their ids. A
    /// rule of this device replaces a rule for all devices with the same match type and pattern (without letter case),
    /// because the PC refuses a revision with the same rule two times.
    /// </summary>
    public static List<PolicyAppRule> EffectiveRules(IEnumerable<AppRuleRow> rows)
    {
        var list = rows.ToList();
        var scopedKeys = list.Where(r => r.DeviceScope is not null).Select(Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return list
            .Where(r => r.DeviceScope is not null || !scopedKeys.Contains(Key(r)))
            .Select(r => new PolicyAppRule(r.MatchType, r.Pattern, r.Category, r.WeekdayMinutes, r.WeekendMinutes, r.IsDefault, r.IsBlocked))
            .ToList();

        static string Key(AppRuleRow r) => r.MatchType + "\n" + r.Pattern;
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
        // know category breaks refuses the whole revision and keeps its last policy (fail closed).
        content = PolicyFeatures.WithGuard(content);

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
