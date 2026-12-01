using System.Net;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Tests;

/// <summary>The steps of the Telegram tests: a fake bot, the binding of the Parent Chat, and one round of the loops.</summary>
public static class TelegramSide
{
    /// <summary>A token in the form of a bot token. It is fake: only the fake Bot API knows it.</summary>
    public const string Token = "1234567890:TESTtokenTESTtokenTESTtokenTESTtoken12";
    public const string OtherToken = "9876543210:OTHERtokenOTHERtokenOTHERtokenOTHER9";
    public const long BotId = 1234567890;
    public const string BotName = "pc_test_bot";
    public const long ParentChat = 4242;
    public const string Path = "/api/admin/telegram";

    public static Task<HttpResponseMessage> PutTokenAsync(HttpClient admin, string token) =>
        admin.PutAsync(Path + "/token", ServerFixture.Json(new { token }));

    public static async Task<string> NewBindingCodeAsync(HttpClient admin)
    {
        var response = await admin.PostAsync(Path + "/binding-code", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ServerFixture.ReadJsonAsync(response)).GetProperty("code").GetString()!;
    }

    /// <summary>Sets the fake bot and binds the Parent Chat with a code.</summary>
    public static async Task SetUpBotAsync(ServerFixture server, HttpClient admin)
    {
        server.BotApi.AddBot(Token, BotId, BotName);
        Assert.Equal(HttpStatusCode.OK, (await PutTokenAsync(admin, Token)).StatusCode);
        var code = await NewBindingCodeAsync(admin);
        server.BotApi.QueueMessage(ParentChat, "/start " + code);
        await PollAsync(server);
        Assert.Equal(ParentChat, server.Database.Read(TelegramStore.Bot).ChatId);
        server.BotApi.ClearCalls();
    }

    public static Task<PollOutcome> PollAsync(ServerFixture server) => server.Bot.PollOnceAsync(0, CancellationToken.None);

    public static Task SendAsync(ServerFixture server) => server.Sender.SendPendingAsync(CancellationToken.None);

    public static async Task<JsonElement> StateAsync(HttpClient admin) => await AdminSide.GetJsonAsync(admin, Path);

    public static ParentAlert Alert(string kind, ParentAlertPayload payload, DateTimeOffset? at = null) =>
        new(ParentAlertCheck.NewAlertId(), kind, at ?? ServerFixture.Start, payload);

    public static async Task<ParentAlertBatchResult> PostAlertsAsync(FakePc pc, params ParentAlert[] alerts)
    {
        var response = await pc.PostAsync(TelegramRoutes.Alerts, new ParentAlertBatch(alerts));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return PolicyJson.Deserialize<ParentAlertBatchResult>(await response.Content.ReadAsByteArrayAsync());
    }

    public static DeviceGraceRequest Extension(long localId, int minutes = 30, string reason = "Bitte, nur noch das Level") =>
        new(localId, FakePc.KidSid, "Kid", DeviceGraceRequest.KindExtension, minutes, new DateOnly(2026, 12, 1), null, null, null, reason,
            ServerFixture.Start);

    public static DeviceGraceRequest ScheduleChange(long localId, DateOnly day) =>
        new(localId, FakePc.KidSid, "Kid", DeviceGraceRequest.KindScheduleChange, 150, new DateOnly(2026, 12, 1), day, "09:00", "21:00",
            "Geburtstag", ServerFixture.Start);

    public static async Task PostRequestAsync(FakePc pc, DeviceGraceRequest request)
    {
        var response = await pc.PostAsync(TelegramRoutes.GraceRequests, request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>The callback data of the button whose label contains <paramref name="label"/>.</summary>
    public static string Button(BotCall message, string label) => message.Buttons.First(b => b.Label.Contains(label, StringComparison.Ordinal)).Data;

    /// <summary>The message id that the fake Bot API gave to the sent message.</summary>
    public static long MessageId(ServerFixture server, BotCall message) =>
        server.Database.Read(db => db.ScalarLong("SELECT chat_message_id FROM telegram_tickets WHERE ticket_id = $id",
            ("$id", long.Parse(message.Buttons[0].Data.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture)))) ?? 1;

    /// <summary>Taps a button of a card of the Parent Chat and runs one poll.</summary>
    public static async Task TapAsync(ServerFixture server, BotCall card, string label, long chatId = ParentChat)
    {
        server.BotApi.QueueCallback(chatId, MessageId(server, card), Button(card, label));
        await PollAsync(server);
    }

    public static List<string> Answers(ServerFixture server) =>
        server.BotApi.CallsOf("answerCallbackQuery").Select(c => c.Text).ToList();

    public static List<string> Edits(ServerFixture server) =>
        server.BotApi.CallsOf("editMessageText").Select(c => c.Text).ToList();
}
