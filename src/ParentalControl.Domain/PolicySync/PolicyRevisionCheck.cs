using System.Text.Json;

namespace ParentalControl.Domain.PolicySync;

/// <summary>The reason why the PC refuses a Policy Revision. The sync worker writes it in an event (design D9).</summary>
public enum PolicyRevisionRefusal
{
    None,

    /// <summary>The signature is not valid for the saved Server Signing Key, or the saved key is not a P-256 key.</summary>
    BadSignature,

    /// <summary>The signature is valid, but the bytes are not a valid Policy Revision document.</summary>
    Malformed,

    /// <summary>The revision names the Device ID of another PC.</summary>
    OtherDevice,

    /// <summary>The revision number is not higher than the applied one (a replay of an older revision).</summary>
    NotNewer,

    /// <summary>The settings contain a key outside the allowlist (<see cref="PolicySettings"/>).</summary>
    SettingNotAllowed,

    /// <summary>
    /// The guard key <see cref="PolicySettings.RequiresKey"/> names a policy feature that this PC does not know (ADR
    /// 0017): the revision needs a newer version of Parental Control on this PC.
    /// </summary>
    UnknownFeature,
}

/// <summary>The result of <see cref="PolicyRevisionCheck.Check"/>. <see cref="Document"/> is set only if valid.</summary>
/// <param name="Detail">A short English text for the event, or null if valid.</param>
public sealed record PolicyRevisionCheckResult(PolicyRevisionRefusal Refusal, PolicyRevisionDocument? Document, string? Detail)
{
    public bool IsValid => Refusal == PolicyRevisionRefusal.None && Document != null;

    internal static PolicyRevisionCheckResult Valid(PolicyRevisionDocument document) => new(PolicyRevisionRefusal.None, document, null);

    internal static PolicyRevisionCheckResult Refused(PolicyRevisionRefusal refusal, string detail) => new(refusal, null, detail);
}

/// <summary>
/// The check of a received Policy Revision on the PC (design D6, D8; spec "Only a valid and newer Policy Revision
/// applies", "Secrets are not in the policy"). The order is fixed:
/// <list type="number">
/// <item>The signature over the received bytes, before any parse.</item>
/// <item>The parse of the document.</item>
/// <item>The Device ID.</item>
/// <item>The revision number: it must be higher than the applied one. The check never uses a time.</item>
/// <item>The settings keys: one key outside the allowlist makes the whole revision invalid. The guard key
/// <see cref="PolicySettings.RequiresKey"/> is checked against <see cref="PolicyFeatures.Known"/> instead.</item>
/// </list>
/// The apply (design D8, step 1) checks the revision number again inside its transaction.
/// </summary>
public static class PolicyRevisionCheck
{
    /// <param name="document">The UTF-8 bytes of the document, exactly as received.</param>
    /// <param name="signature">The detached signature (IEEE P1363, 64 bytes).</param>
    /// <param name="serverSigningKey">The SubjectPublicKeyInfo of the Server Signing Key that the Pairing saved.</param>
    /// <param name="deviceId">The Device ID of this PC.</param>
    /// <param name="appliedRevision">The applied revision number (0 before the first apply).</param>
    /// <param name="knownFeatures">The policy features of this PC; null gives <see cref="PolicyFeatures.Known"/>. Tests only.</param>
    public static PolicyRevisionCheckResult Check(ReadOnlySpan<byte> document, ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> serverSigningKey, string deviceId, long appliedRevision, IReadOnlySet<string>? knownFeatures = null)
    {
        if (!P256Signature.Verify(serverSigningKey, document, signature))
            return PolicyRevisionCheckResult.Refused(PolicyRevisionRefusal.BadSignature,
                "The signature is not valid for the saved Server Signing Key.");

        PolicyRevisionDocument revision;
        try
        {
            revision = PolicyJson.Deserialize<PolicyRevisionDocument>(document);
        }
        catch (JsonException ex)
        {
            return PolicyRevisionCheckResult.Refused(PolicyRevisionRefusal.Malformed, $"The document is not valid JSON for a revision: {ex.Message}");
        }

        if (StructuralError(revision) is { } error)
            return PolicyRevisionCheckResult.Refused(PolicyRevisionRefusal.Malformed, error);

        if (!string.Equals(revision.DeviceId, deviceId, StringComparison.Ordinal))
            return PolicyRevisionCheckResult.Refused(PolicyRevisionRefusal.OtherDevice,
                $"The revision is for another Device ID ({revision.DeviceId}).");

        if (revision.Revision <= appliedRevision)
            return PolicyRevisionCheckResult.Refused(PolicyRevisionRefusal.NotNewer,
                $"Revision {revision.Revision} is not higher than the applied revision {appliedRevision}.");

        foreach (var (key, value) in revision.Policy.Settings)
        {
            if (key == PolicySettings.RequiresKey)
            {
                if (PolicyFeatures.Unknown(value, knownFeatures) is { Count: > 0 } unknown)
                    return PolicyRevisionCheckResult.Refused(PolicyRevisionRefusal.UnknownFeature,
                        $"The revision needs a newer version of Parental Control on this PC (unknown policy feature: {string.Join(", ", unknown)}).");
                continue;
            }
            if (!PolicySettings.IsAllowed(key))
                return PolicyRevisionCheckResult.Refused(PolicyRevisionRefusal.SettingNotAllowed,
                    $"The settings key '{key}' is not in the allowlist.");
        }

        return PolicyRevisionCheckResult.Valid(revision);
    }

    // The JSON parse refuses a null property, but not a null item in a list or a null value in the settings.
    private static string? StructuralError(PolicyRevisionDocument revision)
    {
        if (revision.Revision < 1)
            return "The revision number is lower than 1.";
        var policy = revision.Policy;
        if (policy.Users.Any(u => u == null || u.ScheduleDays.Any(d => d == null) || u.ScheduleExceptions.Any(e => e == null)))
            return "A user, a day schedule or a schedule exception is null.";
        if (policy.Users.Any(u => u.CategoryBreakRules?.Any(r => r == null) == true))
            return "A Category Break Rule is null.";
        if (policy.Users.Any(u => string.IsNullOrWhiteSpace(u.Sid)))
            return "A user has no SID.";
        if (policy.AppCategories.Any(c => c == null) || policy.AppRules.Any(r => r == null))
            return "An App Category or an App Rule is null.";
        if (policy.Settings.Values.Any(v => v == null))
            return "A settings value is null.";
        if (policy.BonusGrants.Any(g => g == null || string.IsNullOrWhiteSpace(g.Id) || string.IsNullOrWhiteSpace(g.Sid)))
            return "A Bonus Grant is null or has no id or SID.";
        return null;
    }
}
