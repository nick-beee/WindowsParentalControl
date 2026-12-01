using System.Security.Cryptography;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>server-telegram task 1.2; spec server-mode "Request Decisions apply one time".</summary>
public class RequestDecisionCheckTests
{
    private static readonly DateTimeOffset DecidedAt = new(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

    private readonly ECDsa _server = NewP256Key();
    private byte[] ServerKey => _server.ExportSubjectPublicKeyInfo();

    private static RequestDecisionDocument Minutes(int minutes = 30, string deviceId = DeviceId, long minRevision = 5) =>
        new(RequestDecisionCheck.NewDecisionId(), deviceId, 7, RequestDecisionKinds.ApprovedMinutes, minutes, new DateOnly(2026, 12, 1),
            null, null, null, null, null, minRevision, DecidedAt + RequestDecisionCheck.Lifetime);

    private static RequestDecisionDocument Decline(int? preset = 1, string? custom = null) =>
        new(RequestDecisionCheck.NewDecisionId(), DeviceId, 7, RequestDecisionKinds.Declined, null, null, null, null, null, preset, custom, 0,
            DecidedAt + RequestDecisionCheck.Lifetime);

    private RequestDecisionCheckResult Check(RequestDecisionDocument doc, DateTimeOffset? serverNow, ECDsa? signer = null)
    {
        var bytes = PolicyJson.Serialize(doc);
        return RequestDecisionCheck.Check(bytes, Sign(signer ?? _server, bytes), ServerKey, DeviceId, serverNow);
    }

    [Fact]
    public void Valid_approval_passes()
    {
        var doc = Minutes();

        var result = Check(doc, DecidedAt.AddMinutes(5));

        Assert.True(result.IsValid);
        Assert.Equal(30, result.Decision!.Minutes);
        Assert.Equal(5, result.Decision.MinRevision);
        Assert.True(result.Decision.IsApproval);
    }

    [Fact]
    public void Bad_signature_is_refused()
    {
        using var other = NewP256Key();
        Assert.Equal(RequestDecisionRefusal.BadSignature, Check(Minutes(), DecidedAt, other).Refusal);
    }

    [Fact]
    public void Decision_of_another_device_is_refused() =>
        Assert.Equal(RequestDecisionRefusal.OtherDevice, Check(Minutes(deviceId: "dev-other"), DecidedAt).Refusal);

    [Fact]
    public void Expired_decision_is_refused() =>
        Assert.Equal(RequestDecisionRefusal.Expired, Check(Minutes(), DecidedAt + TimeSpan.FromDays(8)).Refusal);

    [Fact]
    public void Expiry_too_far_ahead_is_refused() =>
        Assert.Equal(RequestDecisionRefusal.ExpiryTooFar, Check(Minutes(), DecidedAt - TimeSpan.FromDays(2)).Refusal);

    [Fact]
    public void No_server_time_is_refused() =>
        Assert.Equal(RequestDecisionRefusal.NoServerTime, Check(Minutes(), null).Refusal);

    [Fact]
    public void Malformed_bytes_are_refused()
    {
        var bytes = Utf8("{\"decisionId\":1}");
        Assert.Equal(RequestDecisionRefusal.Malformed,
            RequestDecisionCheck.Check(bytes, Sign(_server, bytes), ServerKey, DeviceId, DecidedAt).Refusal);
    }

    [Fact]
    public void Bad_shapes_are_refused()
    {
        Assert.Equal(RequestDecisionRefusal.BadShape, Check(Minutes(0), DecidedAt).Refusal);
        Assert.Equal(RequestDecisionRefusal.BadShape, Check(Minutes() with { Kind = "maybe" }, DecidedAt).Refusal);
        Assert.Equal(RequestDecisionRefusal.BadShape, Check(Minutes() with { PresetReason = 1 }, DecidedAt).Refusal);
        Assert.Equal(RequestDecisionRefusal.BadShape, Check(Decline(5), DecidedAt).Refusal);
        Assert.Equal(RequestDecisionRefusal.BadShape, Check(Decline(1, "Nein"), DecidedAt).Refusal);
        Assert.Equal(RequestDecisionRefusal.BadShape, Check(Decline(null, new string('x', 201)), DecidedAt).Refusal);
        var weekly = Minutes() with { Kind = RequestDecisionKinds.ApprovedWeekly, Date = null, DayOfWeek = 7, Start = "08:00", End = "20:00" };
        Assert.Equal(RequestDecisionRefusal.BadShape, Check(weekly, DecidedAt).Refusal);
        Assert.True(Check(weekly with { DayOfWeek = 6 }, DecidedAt).IsValid);
    }

    [Fact]
    public void Custom_reason_of_200_characters_passes()
    {
        var result = Check(Decline(null, new string('x', 200)), DecidedAt);
        Assert.True(result.IsValid);
        Assert.False(result.Decision!.IsApproval);
        Assert.Equal(200, result.Decision.CustomReason!.Length);
    }

    [Fact]
    public void Exception_carries_its_window()
    {
        var doc = Minutes() with { Kind = RequestDecisionKinds.ApprovedException, Minutes = 90, Start = "09:00", End = "21:30" };
        var decision = Check(doc, DecidedAt).Decision!;
        Assert.Equal(new TimeOnly(9, 0), decision.Start);
        Assert.Equal(new TimeOnly(21, 30), decision.End);
    }

    // ── The plan on the PC ──

    private static readonly DateOnly Today = new(2026, 12, 1);

    private RequestDecision Valid(RequestDecisionDocument doc) => Check(doc, DecidedAt).Decision!;

    [Fact]
    public void Approval_waits_for_its_revision()
    {
        var plan = RequestDecisionPlan.For(Valid(Minutes(minRevision: 9)), appliedRevision: 8, alreadyApplied: false, "PENDING", Today, Today);
        Assert.Equal(RequestDecisionStep.WaitForRevision, plan.Step);
    }

    [Fact]
    public void Approval_applies_after_its_revision_and_shows_the_message_today()
    {
        var plan = RequestDecisionPlan.For(Valid(Minutes(minRevision: 9)), 9, false, "PENDING", Today, Today);
        Assert.Equal(new RequestDecisionPlan(RequestDecisionStep.Apply, "APPROVED", true), plan);
    }

    [Fact]
    public void Second_delivery_only_acks()
    {
        var plan = RequestDecisionPlan.For(Valid(Minutes()), 9, alreadyApplied: true, "APPROVED", Today, Today);
        Assert.Equal(RequestDecisionStep.AckOnly, plan.Step);
        Assert.False(plan.ShowChildMessage);
    }

    [Fact]
    public void Request_that_is_not_pending_is_only_recorded()
    {
        Assert.Equal(RequestDecisionStep.RecordAndAck, RequestDecisionPlan.For(Valid(Decline()), 0, false, "DECLINED", Today, Today).Step);
        Assert.Equal(RequestDecisionStep.RecordAndAck, RequestDecisionPlan.For(Valid(Decline()), 0, false, null, null, Today).Step);
    }

    [Fact]
    public void Request_of_an_earlier_day_shows_no_message()
    {
        var plan = RequestDecisionPlan.For(Valid(Decline()), 0, false, "PENDING", Today.AddDays(-1), Today);
        Assert.Equal(new RequestDecisionPlan(RequestDecisionStep.Apply, "DECLINED", false), plan);
    }
}
