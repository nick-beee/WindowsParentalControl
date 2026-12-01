using System.Text;
using ParentalControl.Domain.PolicySync;
using static ParentalControl.Domain.Tests.PolicySync.PolicySyncTestData;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>server-telegram task 1.1: the wire records of the device routes and their round trips through PolicyJson.</summary>
public class TelegramProtocolTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 18, 0, 0, TimeSpan.FromHours(1));

    private static T RoundTrip<T>(T value)
    {
        var bytes = PolicyJson.Serialize(value);
        var parsed = PolicyJson.Deserialize<T>(bytes);
        Assert.Equal(bytes, PolicyJson.Serialize(parsed));
        return parsed;
    }

    private static string Json<T>(T value) => Encoding.UTF8.GetString(PolicyJson.Serialize(value));

    [Fact]
    public void Routes_have_the_paths_of_the_design()
    {
        Assert.Equal("/api/device/alerts", TelegramRoutes.Alerts);
        Assert.Equal("/api/device/grace-requests", TelegramRoutes.GraceRequests);
        Assert.Equal("/api/device/telegram-offer", TelegramRoutes.TelegramOffer);
        Assert.Equal("/api/device/decisions/AQIDBAUGBwgJCgsMDQ4PEA/ack", TelegramRoutes.DecisionAck("AQIDBAUGBwgJCgsMDQ4PEA"));
    }

    [Fact]
    public void Alert_batch_round_trips_with_its_wire_names()
    {
        var alert = new ParentAlert(ParentAlertCheck.NewAlertId(), ParentAlertKinds.UserSignIn, Now,
            new ParentAlertPayload(Username: "Kid", RemainingMinutes: 95, ScheduleStart: "08:00", ScheduleEnd: "20:00"));
        var batch = RoundTrip(new ParentAlertBatch([alert]));

        Assert.Equal(alert, Assert.Single(batch.Alerts));
        var json = Json(batch);
        Assert.Contains("\"alertId\":", json);
        Assert.Contains("\"eventTime\":\"2026-12-01T18:00:00+01:00\"", json);
        Assert.Contains("\"remainingMinutes\":95", json);
        Assert.Null(ParentAlertCheck.Error(alert));
    }

    [Fact]
    public void Alert_payload_fields_are_optional_on_the_wire()
    {
        var parsed = PolicyJson.Deserialize<ParentAlert>(Encoding.UTF8.GetBytes(
            "{\"alertId\":\"AQIDBAUGBwgJCgsMDQ4PEA\",\"kind\":\"text\",\"eventTime\":\"2026-12-01T18:00:00Z\",\"payload\":{\"text\":\"Hallo\"}}"));
        Assert.Equal("Hallo", parsed.Payload.Text);
        Assert.Null(parsed.Payload.Username);
    }

    [Theory]
    [InlineData("nope", "user_sign_in")]
    [InlineData(null, "unknown_kind")]
    public void Alert_check_refuses_a_bad_id_or_kind(string? id, string kind)
    {
        var alert = new ParentAlert(id ?? ParentAlertCheck.NewAlertId(), kind, Now, new ParentAlertPayload(Username: "Kid"));
        Assert.NotNull(ParentAlertCheck.Error(alert));
    }

    [Fact]
    public void Alert_check_needs_the_fields_of_the_kind()
    {
        static ParentAlert Of(string kind, ParentAlertPayload payload) => new(ParentAlertCheck.NewAlertId(), kind, Now, payload);

        Assert.NotNull(ParentAlertCheck.Error(Of(ParentAlertKinds.AdminSignIn, new ParentAlertPayload(Username: "Papa"))));
        Assert.Null(ParentAlertCheck.Error(Of(ParentAlertKinds.AdminSignIn, new ParentAlertPayload(Username: "Papa", Sid: "S-1", SessionId: 2))));
        Assert.NotNull(ParentAlertCheck.Error(Of(ParentAlertKinds.BreakStarted, new ParentAlertPayload(Sid: "S-1", BreakStartedUtc: Now))));
        Assert.Null(ParentAlertCheck.Error(Of(ParentAlertKinds.BreakStarted,
            new ParentAlertPayload(Username: "Kid", Sid: "S-1", BreakStartedUtc: Now, BreakEndsUtc: Now.AddMinutes(10)))));
        Assert.NotNull(ParentAlertCheck.Error(Of(ParentAlertKinds.Text, new ParentAlertPayload(Text: new string('a', 2001)))));
        Assert.NotNull(ParentAlertCheck.Error(Of(ParentAlertKinds.BlockedStart, new ParentAlertPayload(FileName: "x.exe"))));
        Assert.NotNull(ParentAlertCheck.Error(Of(ParentAlertKinds.UserSignIn, new ParentAlertPayload(Username: new string('a', 1025)))));
    }

    [Fact]
    public void Grace_request_round_trips_and_checks_its_shape()
    {
        var request = new DeviceGraceRequest(7, "S-1-5-21-1", "Kid", DeviceGraceRequest.KindScheduleChange, 120, new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 2), "08:00", "21:00", "Bitte", Now);
        Assert.Equal(request, RoundTrip(request));
        Assert.Null(request.Error);
        Assert.Contains("\"targetDate\":\"2026-12-02\"", Json(request));

        Assert.NotNull((request with { RequestedEnd = "25:00" }).Error);
        Assert.NotNull((request with { TargetDate = null }).Error);
        Assert.NotNull((request with { Reason = new string('x', 501) }).Error);
        Assert.NotNull((request with { Kind = "other" }).Error);
        Assert.NotNull((request with { LocalId = 0 }).Error);
        Assert.Null((request with { Kind = DeviceGraceRequest.KindExtension, Minutes = 30, TargetDate = null }).Error);
        Assert.NotNull((request with { Kind = DeviceGraceRequest.KindExtension, Minutes = 0 }).Error);
    }

    [Fact]
    public void Poll_answer_of_an_old_server_parses_without_the_new_fields()
    {
        var parsed = PolicyJson.Deserialize<PollResponse>(Encoding.UTF8.GetBytes("{\"revision\":null,\"commands\":[]}"));
        Assert.Null(parsed.Decisions);
        Assert.Null(parsed.Features);
    }

    [Fact]
    public void Poll_answer_carries_decisions_and_features()
    {
        var doc = new SignedDocument([1, 2], [3, 4]);
        var parsed = RoundTrip(new PollResponse(null, [], [doc], [TelegramRoutes.FeatureTelegram]));
        Assert.Equal(doc.Document, Assert.Single(parsed.Decisions!).Document);
        Assert.Equal("telegram", Assert.Single(parsed.Features!));
    }

    [Theory]
    [InlineData(null, new string[0])]
    [InlineData("telegram", new[] { "telegram" })]
    [InlineData(" telegram , live_actions ", new[] { "telegram", "live_actions" })]
    [InlineData("tele<gram>,ok", new[] { "ok" })]
    public void Features_header_parses_only_plain_names(string? header, string[] expected) =>
        Assert.Equal(expected, TelegramRoutes.ParseFeatures(header));

    [Fact]
    public void Offer_and_its_answer_round_trip()
    {
        Assert.Equal("123:abc", RoundTrip(new TelegramBotOffer("123:abc")).BotToken);
        var refused = RoundTrip(new TelegramBotOfferResult(false, TelegramBotOfferResult.ReasonServerHasBot));
        Assert.Equal("serverHasBot", refused.Reason);
    }

    [Fact]
    public void Decision_document_round_trips()
    {
        var doc = new RequestDecisionDocument(RequestDecisionCheck.NewDecisionId(), DeviceId, 7, RequestDecisionKinds.ApprovedMinutes, 30,
            new DateOnly(2026, 12, 1), null, null, null, null, null, 12, Now.AddDays(7));
        Assert.Equal(doc, RoundTrip(doc));
        Assert.Contains("\"minRevision\":12", Json(doc));
    }
}
