using System.Buffers.Text;
using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Data;
using ParentalControl.Server.Policy;
using ParentalControl.Server.Security;
using ParentalControl.Server.Web;

namespace ParentalControl.Server.Devices;

/// <summary>A new Pairing Code for the screen "PC hinzufügen".</summary>
/// <param name="Code">The code in the stored form (10 characters).</param>
/// <param name="DisplayCode">The code for the screen, for example <c>ABCDE-FGHJK</c>.</param>
public sealed record PairingCodeInfo(string Code, string DisplayCode, DateTimeOffset ExpiresUtc);

public enum PairOutcome
{
    Paired,

    /// <summary>The body is not a valid <see cref="PairRequest"/>, or the policy of the PC is not valid.</summary>
    Invalid,

    /// <summary>The code is wrong, expired, used, or it had <see cref="PairingCode.MaxWrongTries"/> wrong tries.</summary>
    CodeRefused,

    /// <summary>The server had <see cref="PairingService.MaxFailuresPerHour"/> wrong codes in the last hour.</summary>
    TooManyTries,
}

/// <param name="Error">An English detail for <see cref="PairOutcome.Invalid"/>, for the log and the answer.</param>
/// <param name="DeviceId">The new Device ID for <see cref="PairOutcome.Paired"/>.</param>
public sealed record PairResult(PairOutcome Outcome, PairResponse? Response = null, string? Error = null, string? DeviceId = null);

/// <summary>
/// The Pairing on the server (design D7; spec "One-time Pairing Codes", "The first policy comes from the PC").
/// <list type="bullet">
/// <item>A Pairing Code is valid one time and for <see cref="PairingCode.Lifetime"/>.</item>
/// <item>A wrong code cannot name the code that it tried to guess. So each wrong code counts as a wrong try of each
/// open code, and a code with <see cref="PairingCode.MaxWrongTries"/> wrong tries is refused, also when it is correct.</item>
/// <item>At most <see cref="MaxFailuresPerHour"/> wrong codes from all sources in one hour: then each Pairing gets 429,
/// also with a correct code, until the hour is over.</item>
/// </list>
/// A refusal commits its failure rows, so the limits count it. A valid Pairing saves the device, its users and its
/// first policy, uses up the code and makes revision 1, all in one transaction.
/// </summary>
public sealed class PairingService(ServerDatabase database, PolicyService policy, ServerSigningKey signingKey, TimeProvider time,
    ILogger<PairingService> logger)
{
    public const int MaxFailuresPerHour = 20;
    public static readonly TimeSpan FailureWindow = TimeSpan.FromHours(1);
    public const int MaxMachineNameLength = 100;
    public const int MaxUserNameLength = 256;
    public const int MaxSidLength = 184;

    /// <summary>Makes a new Pairing Code and writes the audit entry.</summary>
    public PairingCodeInfo CreateCode(string actor)
    {
        var now = time.GetUtcNow();
        var expires = now + PairingCode.Lifetime;
        return database.Write(db =>
        {
            db.Execute("DELETE FROM pairing_codes WHERE expires_at_utc < $old", ("$old", DbSession.Time(now - TimeSpan.FromDays(1))));
            string code;
            do
                code = PairingCode.Generate();
            while (db.ScalarLong("SELECT COUNT(*) FROM pairing_codes WHERE code = $code", ("$code", code)) > 0);
            db.Execute("INSERT INTO pairing_codes (code, created_at_utc, expires_at_utc) VALUES ($code, $now, $expires)",
                ("$code", code), ("$now", DbSession.Time(now)), ("$expires", DbSession.Time(expires)));
            AuditLog.Write(db, now, actor, "pairing.code");
            return new PairingCodeInfo(code, PairingCode.Display(code), expires);
        });
    }

    /// <summary>Runs <c>POST /api/pair</c>. <paramref name="source"/> is the client address for the log and the failure rows.</summary>
    public PairResult Pair(PairRequest request, string source)
    {
        if (ShapeError(request) is { } shapeError)
            return new PairResult(PairOutcome.Invalid, Error: shapeError);
        var check = PolicyContentValidator.Validate(request.Policy, RevisionBuilder.ServerProtectedPrograms);
        if (!check.IsValid)
            return new PairResult(PairOutcome.Invalid, Error: check.Error);

        var outcome = policy.Change<PairResult>((db, now) =>
        {
            var failures = db.ScalarLong("SELECT COUNT(*) FROM pairing_failures WHERE failed_at_utc > $since",
                ("$since", DbSession.Time(now - FailureWindow))) ?? 0;
            if (failures >= MaxFailuresPerHour)
                return PolicyChange.NoRevision(new PairResult(PairOutcome.TooManyTries));

            if (!TryUseCode(db, request.PairingCode, now, source))
                return PolicyChange.NoRevision(new PairResult(PairOutcome.CodeRefused));

            var deviceId = NewDeviceId(db);
            SaveDevice(db, deviceId, request, check, now);
            db.Execute("UPDATE pairing_codes SET used_at_utc = $now, device_id = $device WHERE code = $code",
                ("$now", DbSession.Time(now)), ("$device", deviceId), ("$code", Normalized(request.PairingCode)));
            AuditLog.Write(db, now, "pairing@" + source, "device.pair", deviceId, request.MachineName.Trim());
            return PolicyChange.ForDevice(deviceId, new PairResult(PairOutcome.Paired, DeviceId: deviceId));
        });

        if (outcome.InvalidPolicy is { } invalid)
            return new PairResult(PairOutcome.Invalid, Error: invalid);
        var result = outcome.Value!;
        if (result.Outcome != PairOutcome.Paired)
        {
            logger.LogWarning("Pairing from {Source} refused: {Outcome}", source, result.Outcome);
            return result;
        }

        var deviceId = result.DeviceId!;
        var first = database.Read(db => RevisionBuilder.NewestAfter(db, deviceId, 0))
                    ?? throw new InvalidOperationException("The first revision is missing.");
        logger.LogInformation("Device {DeviceId} ({Name}) paired from {Source}, revision {Revision}", deviceId, request.MachineName.Trim(),
            source, outcome.Revisions[deviceId]);
        return new PairResult(PairOutcome.Paired, new PairResponse(deviceId, signingKey.PublicKey, first));
    }

    /// <summary>
    /// Checks the code. A refusal adds a failure row and a wrong try to each open code. Returns true only for an open
    /// code with fewer than <see cref="PairingCode.MaxWrongTries"/> wrong tries.
    /// </summary>
    private static bool TryUseCode(DbSession db, string? typed, DateTimeOffset now, string source)
    {
        var code = Normalized(typed);
        var valid = code is not null && (db.ScalarLong(
            """
            SELECT COUNT(*) FROM pairing_codes WHERE code = $code AND used_at_utc IS NULL AND expires_at_utc > $now
                AND wrong_tries < $max
            """,
            ("$code", code), ("$now", DbSession.Time(now)), ("$max", PairingCode.MaxWrongTries)) ?? 0) > 0;
        if (valid)
            return true;

        db.Execute("DELETE FROM pairing_failures WHERE failed_at_utc <= $since", ("$since", DbSession.Time(now - FailureWindow)));
        db.Execute("INSERT INTO pairing_failures (source, failed_at_utc) VALUES ($source, $now)",
            ("$source", source), ("$now", DbSession.Time(now)));
        db.Execute("UPDATE pairing_codes SET wrong_tries = wrong_tries + 1 WHERE used_at_utc IS NULL AND expires_at_utc > $now",
            ("$now", DbSession.Time(now)));
        return false;
    }

    private static string? Normalized(string? typed) => PairingCode.TryNormalize(typed, out var code) ? code : null;

    /// <summary>Saves the device, its users and its policy (spec "The first policy comes from the PC").</summary>
    private static void SaveDevice(DbSession db, string deviceId, PairRequest request, PolicyValidationResult check, DateTimeOffset now)
    {
        var zone = string.IsNullOrWhiteSpace(request.ControlTimeZone) ? null : request.ControlTimeZone.Trim();
        DeviceRepository.Insert(db, deviceId, request.MachineName.Trim(), request.DevicePublicKey, zone, now);
        foreach (var user in request.Users)
            DeviceRepository.UpsertUser(db, deviceId, user, now);

        // The per-user policy per device and SID (design D11).
        foreach (var user in request.Policy.Users)
        {
            var userId = PolicyRepository.UpsertUser(db, deviceId, user.Sid, user.DisplayName, user.IsRestricted);
            if (user.Limit is { } limit)
                PolicyRepository.SetLimit(db, userId, limit);
            foreach (var day in user.ScheduleDays)
                PolicyRepository.SetScheduleDay(db, userId, day);
            foreach (var exception in user.ScheduleExceptions)
                PolicyRepository.UpsertScheduleException(db, userId, exception, now);
            if (user.BreakRule is { } rule)
                PolicyRepository.SetBreakRule(db, userId, rule, now);
            // bedtime-extension: the day of Breaks Off Today of the PC (only if the PC sends one).
            if (user.BreaksOffDate is { } off)
                PolicyRepository.SetBreaksOffDate(db, userId, off);
            // category-breaks: the Category Break Rules of the PC (the validator checked them; an older PC sends none).
            foreach (var cbr in user.CategoryBreakRules ?? [])
            {
                Domain.Categories.AppCategories.TryParse(cbr.Category, out var category);
                PolicyRepository.SetCategoryBreakRule(db, userId, category,
                    new Domain.Breaks.CategoryBreakRule(cbr.Enabled, cbr.UseMinutes, cbr.BreakMinutes));
            }
        }

        // The App Categories and the settings of the first PC; a later PC keeps the ones of the server.
        if (!PolicyRepository.HasCategories(db))
        {
            foreach (var category in request.Policy.AppCategories)
            {
                Domain.Categories.AppCategories.TryParse(category.Category, out var parsed);
                PolicyRepository.SetCategoryLimit(db, parsed, new Domain.Categories.DailyLimit(category.WeekdayMinutes, category.WeekendMinutes));
                if (check.CategoryModes.TryGetValue(parsed, out var mode))
                    PolicyRepository.SetMode(db, parsed, mode);
            }
            foreach (var (key, value) in Domain.Messages.RetiredPreset.NormalizeSettings(request.Policy.Settings))
                PolicyRepository.SetSetting(db, key, value);
        }

        // category-allow-deny (design D15): a PC of this version sends the Category Modes in its policy, and the poll that
        // names its features comes only after the Pairing. So the policy tells the shape of revision 1. Without the modes
        // it is a PC before this change, and its rules go through the migration of design D6.
        var rules = check.Rules.Select((r, i) => new Domain.Categories.AppRule(i, r.MatchType, r.Pattern, r.Category, r.AppLimit, r.Exception)).ToList();
        if (check.CategoryModes.Count > 0)
            DeviceRepository.SetPolicyFeatures(db, deviceId, [PolicyFeatures.CategoryModes]);
        else
            rules = [.. Domain.Categories.CategoryDefaults.PlanCategoryModeMigration(rules, PolicyRepository.Modes(db)[Domain.Categories.AppCategory.Browser])];

        // The App Rules of the PC are for this PC only (design D10): its folder rules name its own folders.
        foreach (var (rule, sent) in rules.Zip(check.Rules))
        {
            PolicyRepository.InsertRule(db, PolicyRepository.MatchTypeName(rule.MatchType), rule.Pattern, rule.Category, rule.AppLimit,
                sent.IsDefault, rule.Exception, deviceId, now);
        }
    }

    private static string? ShapeError(PairRequest request)
    {
        if (request is null || request.Users is null || request.Policy is null || request.Users.Any(u => u is null))
            return "The users or the policy are missing.";
        var name = request.MachineName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxMachineNameLength)
            return $"The machine name must have 1 to {MaxMachineNameLength} characters.";
        if (!P256Signature.IsValidPublicKey(request.DevicePublicKey))
            return "The device public key is not a P-256 SubjectPublicKeyInfo.";
        if (request.ControlTimeZone is { Length: > DeviceClock.MaxZoneIdLength })
            return "The Control Time Zone ID is too long.";
        if (request.Users.Any(u => string.IsNullOrWhiteSpace(u.Sid) || u.Sid.Length > MaxSidLength || u.DisplayName is null
                                   || u.DisplayName.Length > MaxUserNameLength))
            return "A user has no SID or a name that is too long.";
        // The JSON parse refuses a null property, but not a null item in a list (as PolicyRevisionCheck.StructuralError).
        if (request.Policy.Users is null
            || request.Policy.Users.Any(u => u is null || string.IsNullOrWhiteSpace(u.Sid) || u.Sid.Length > MaxSidLength
                                             || u.DisplayName is null || u.DisplayName.Length > MaxUserNameLength
                                             || u.ScheduleDays is null || u.ScheduleExceptions is null
                                             || u.ScheduleDays.Any(d => d is null) || u.ScheduleExceptions.Any(e => e is null)
                                             || u.CategoryBreakRules?.Any(r => r is null) == true))
            return "A user of the policy, a day schedule or a schedule exception is not valid.";
        if (request.Policy.Settings is null || request.Policy.Settings.Any(kv => kv.Value is null))
            return "The settings are not valid.";
        if (request.Policy.Settings.Keys.FirstOrDefault(k => !PolicySettings.IsAllowed(k)) is { } key)
            return $"The settings key '{key}' is not in the allowlist.";
        if (request.Policy.AppCategories is null || request.Policy.AppRules is null || request.Policy.BonusGrants is null
            || request.Policy.AppCategories.Any(c => c is null) || request.Policy.AppRules.Any(r => r is null)
            || request.Policy.BonusGrants.Any(g => g is null))
            return "The App Categories, the App Rules or the Bonus Grants are not valid.";
        return null;
    }

    /// <summary>A new Device ID: 16 random bytes as Base64url (22 characters of <see cref="DeviceIds"/>).</summary>
    private static string NewDeviceId(DbSession db)
    {
        while (true)
        {
            var id = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
            if (DeviceIds.IsValid(id) && DeviceRepository.Get(db, id) is null)
                return id;
        }
    }

    /// <summary>The German text of a refusal for the PC.</summary>
    public static string Message(PairResult result) => result.Outcome switch
    {
        PairOutcome.CodeRefused => ServerTexts.PairingCodeRefused,
        PairOutcome.TooManyTries => ServerTexts.PairingTooManyTries,
        _ => ServerTexts.PairingInvalidPolicy + result.Error,
    };
}
