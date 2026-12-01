using System.Text.Json;

namespace ParentalControl.Domain.PolicySync;

/// <summary>The reason why the PC refuses a Request Decision.</summary>
public enum RequestDecisionRefusal
{
    None,

    /// <summary>The signature is not valid for the saved Server Signing Key.</summary>
    BadSignature,

    /// <summary>The signature is valid, but the bytes are not a valid decision document.</summary>
    Malformed,

    /// <summary>The decision names the Device ID of another PC.</summary>
    OtherDevice,

    /// <summary>The kind is not known, or its fields do not fit it.</summary>
    BadShape,

    /// <summary>The PC has no server time yet (no valid server answer since the start).</summary>
    NoServerTime,

    /// <summary><c>notAfter</c> is past in server time.</summary>
    Expired,

    /// <summary><c>notAfter</c> is more than <see cref="RequestDecisionCheck.MaxLifetime"/> after the server time.</summary>
    ExpiryTooFar,
}

/// <summary>The result of <see cref="RequestDecisionCheck.Check"/>. <see cref="Decision"/> is set only if valid.</summary>
/// <param name="Detail">A short English text for the event, or null if valid.</param>
public sealed record RequestDecisionCheckResult(RequestDecisionRefusal Refusal, RequestDecision? Decision, string? Detail)
{
    public bool IsValid => Refusal == RequestDecisionRefusal.None && Decision != null;

    internal static RequestDecisionCheckResult Valid(RequestDecision decision) => new(RequestDecisionRefusal.None, decision, null);

    internal static RequestDecisionCheckResult Refused(RequestDecisionRefusal refusal, string detail) => new(refusal, null, detail);
}

/// <summary>
/// The check of a received Request Decision on the PC (server-telegram, design D8; spec "Request Decisions apply one
/// time"), with the rules of <see cref="ServerCommandCheck"/>: the signature over the received bytes, the parse, the
/// Device ID, the shape of the kind, and the expiry in server time. It does not check whether the PC applied the
/// decision before; <see cref="RequestDecisionPlan"/> decides that with the log of the PC.
/// </summary>
public static class RequestDecisionCheck
{
    /// <summary>The length of a decision id in bytes (128 random bits).</summary>
    public const int DecisionIdBytes = 16;

    /// <summary>The longest custom decline reason of the parent.</summary>
    public const int MaxCustomReasonLength = 200;

    /// <summary>The server sets <c>notAfter</c> to this time after the decision (design D8).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>The PC refuses a decision with a <c>notAfter</c> further than this after the server time.</summary>
    public static readonly TimeSpan MaxLifetime = Lifetime + TimeSpan.FromHours(1);

    /// <summary>Makes a new decision id: 16 random bytes as Base64url without padding.</summary>
    public static string NewDecisionId() => ServerCommandCheck.NewCommandId();

    /// <param name="document">The UTF-8 bytes of the document, exactly as received.</param>
    /// <param name="signature">The detached signature (IEEE P1363, 64 bytes).</param>
    /// <param name="serverSigningKey">The SubjectPublicKeyInfo of the Server Signing Key that the Pairing saved.</param>
    /// <param name="deviceId">The Device ID of this PC.</param>
    /// <param name="serverNow">The server time of <see cref="DeviceRequestClock.ServerNow"/>; null before the first answer.</param>
    public static RequestDecisionCheckResult Check(ReadOnlySpan<byte> document, ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> serverSigningKey, string deviceId, DateTimeOffset? serverNow)
    {
        if (!P256Signature.Verify(serverSigningKey, document, signature))
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.BadSignature,
                "The signature is not valid for the saved Server Signing Key.");

        RequestDecisionDocument doc;
        try
        {
            doc = PolicyJson.Deserialize<RequestDecisionDocument>(document);
        }
        catch (JsonException ex)
        {
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.Malformed, $"The document is not valid JSON for a decision: {ex.Message}");
        }

        if (CanonicalBase64Url.Decode(doc.DecisionId, DecisionIdBytes) is null)
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.Malformed, "The decision id is not 16 bytes of Base64url.");
        if (!string.Equals(doc.DeviceId, deviceId, StringComparison.Ordinal))
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.OtherDevice, $"The decision is for another Device ID ({doc.DeviceId}).");

        if (ShapeError(doc) is { } shape)
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.BadShape, shape);

        if (serverNow is not { } now)
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.NoServerTime, "The PC has no server time yet.");
        if (now > doc.NotAfter)
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.Expired, $"The decision expired at {doc.NotAfter:O} (server time {now:O}).");
        if (doc.NotAfter - now > MaxLifetime)
            return RequestDecisionCheckResult.Refused(RequestDecisionRefusal.ExpiryTooFar,
                $"The expiry {doc.NotAfter:O} is too far after the server time {now:O}.");

        return RequestDecisionCheckResult.Valid(new RequestDecision(doc.DecisionId, doc.LocalRequestId, doc.Kind, doc.Minutes, doc.Date,
            doc.DayOfWeek is { } d ? (DayOfWeek)d : null, TelegramWire.ParseTime(doc.Start), TelegramWire.ParseTime(doc.End),
            doc.PresetReason, string.IsNullOrWhiteSpace(doc.CustomReason) ? null : doc.CustomReason, doc.MinRevision, doc.NotAfter));
    }

    /// <summary>Null if the fields fit the kind; else the reason. The server checks its own documents with it too.</summary>
    public static string? ShapeError(RequestDecisionDocument doc)
    {
        if (doc.LocalRequestId <= 0)
            return "The local request id must be positive.";
        if (doc.MinRevision < 0)
            return "The minimum revision must not be negative.";
        var isWindow = doc.Minutes is >= 0 and <= Categories.DailyLimit.MaxMinutes
            && PolicyContentValidator.IsTimeOfDay(doc.Start) && PolicyContentValidator.IsTimeOfDay(doc.End);
        var noReason = doc.PresetReason is null && doc.CustomReason is null;
        return doc.Kind switch
        {
            RequestDecisionKinds.ApprovedMinutes when doc.Minutes is >= 1 and <= PolicyContentValidator.MaxBonusGrantMinutes
                && doc.Date is not null && doc.DayOfWeek is null && doc.Start is null && doc.End is null && noReason => null,
            RequestDecisionKinds.ApprovedException when isWindow && doc.Date is not null && doc.DayOfWeek is null && noReason => null,
            RequestDecisionKinds.ApprovedWeekly when isWindow && doc.DayOfWeek is >= 0 and <= 6 && doc.Date is null && noReason => null,
            RequestDecisionKinds.Declined when doc.Minutes is null && doc.Date is null && doc.DayOfWeek is null && doc.Start is null
                && doc.End is null && doc.MinRevision == 0
                && (doc.PresetReason is null or (>= 1 and <= 4)) && !(doc.PresetReason is not null && doc.CustomReason is not null)
                && doc.CustomReason is null or { Length: <= MaxCustomReasonLength } => null,
            RequestDecisionKinds.ApprovedMinutes or RequestDecisionKinds.ApprovedException or RequestDecisionKinds.ApprovedWeekly
                or RequestDecisionKinds.Declined => $"The fields do not fit the kind '{doc.Kind}'.",
            _ => $"The kind '{doc.Kind}' is not known.",
        };
    }
}

/// <summary>What the PC does with a valid Request Decision (design D8).</summary>
public enum RequestDecisionStep
{
    /// <summary>The PC did not apply the revision with the change yet: keep the decision for the next poll, no ack.</summary>
    WaitForRevision,

    /// <summary>The PC applied this decision before: only confirm it to the server again.</summary>
    AckOnly,

    /// <summary>The local request is not pending (or not known): record the decision and confirm it, with no message.</summary>
    RecordAndAck,

    /// <summary>Resolve the pending local request, record the decision and confirm it.</summary>
    Apply,
}

/// <summary>The plan for one valid Request Decision on the PC.</summary>
/// <param name="ResolveStatus">"APPROVED" or "DECLINED" for <see cref="RequestDecisionStep.Apply"/>, else null.</param>
/// <param name="ShowChildMessage">True if the PC shows the child the message of the answer (only for a request of today).</param>
public sealed record RequestDecisionPlan(RequestDecisionStep Step, string? ResolveStatus, bool ShowChildMessage)
{
    public const string Pending = "PENDING";

    /// <param name="decision">The checked decision.</param>
    /// <param name="appliedRevision">The revision that the PC applied, after the revision of the same poll answer.</param>
    /// <param name="alreadyApplied">True if the PC has the decision id in its log.</param>
    /// <param name="localStatus">The status of the local request, or null if the PC does not know the request.</param>
    /// <param name="requestDate">The day of the local request, or null if the PC does not know the request.</param>
    /// <param name="today">Today in the Control Time Zone of the PC.</param>
    public static RequestDecisionPlan For(RequestDecision decision, long appliedRevision, bool alreadyApplied, string? localStatus,
        DateOnly? requestDate, DateOnly today)
    {
        if (alreadyApplied)
            return new RequestDecisionPlan(RequestDecisionStep.AckOnly, null, false);
        if (decision.IsApproval && appliedRevision < decision.MinRevision)
            return new RequestDecisionPlan(RequestDecisionStep.WaitForRevision, null, false);
        if (!string.Equals(localStatus, Pending, StringComparison.Ordinal))
            return new RequestDecisionPlan(RequestDecisionStep.RecordAndAck, null, false);
        return new RequestDecisionPlan(RequestDecisionStep.Apply, decision.IsApproval ? "APPROVED" : "DECLINED", requestDate == today);
    }
}
