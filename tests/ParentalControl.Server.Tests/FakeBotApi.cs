using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

namespace ParentalControl.Server.Tests;

/// <summary>One request to the fake Bot API.</summary>
public sealed record BotCall(string Token, string Method, JsonObject Body)
{
    public string Text => Body["text"]?.GetValue<string>() ?? "";
    public long? ChatId => Body["chat_id"]?.GetValue<long>();
    public string? ParseMode => Body["parse_mode"]?.GetValue<string>();

    /// <summary>The callback data of each button of the message, row by row.</summary>
    public List<(string Label, string Data)> Buttons => (Body["reply_markup"]?["inline_keyboard"] as JsonArray ?? [])
        .SelectMany(row => (JsonArray)row!)
        .Select(b => (b!["text"]!.GetValue<string>(), b["callback_data"]!.GetValue<string>()))
        .ToList();
}

/// <summary>
/// A fake Telegram Bot API for the server tests (server-telegram, design D2): no test reaches api.telegram.org and no
/// real token goes into CI. Each request is recorded. A request to another host fails the test.
/// </summary>
public sealed class FakeBotApi : HttpMessageHandler
{
    public const string Host = "bot.test";
    public const string BaseUrl = "https://" + Host + "/";

    private readonly ConcurrentDictionary<string, (long Id, string Username)> _bots = new();
    private readonly List<JsonObject> _updates = [];
    private readonly List<BotCall> _calls = [];
    private long _nextUpdateId = 1000;
    private long _nextMessageId = 1;

    /// <summary>The HTTP status that the next getUpdates calls get instead of an answer (for example 409), or null.</summary>
    public int? GetUpdatesStatus { get; set; }

    /// <summary>If true, each call throws an exception whose message names the URL with the token (a network error).</summary>
    public bool NetworkDown { get; set; }

    /// <summary>If true, sendMessage answers 403 (the chat blocked the bot).</summary>
    public bool ChatBlocked { get; set; }

    /// <summary>If true, sendMessage and editMessageText refuse each text with a parse mode (400).</summary>
    public bool RefuseHtml { get; set; }

    /// <summary>If true, setMyCommands answers 400 (telegram-menu: a failed list call).</summary>
    public bool RefuseCommands { get; set; }

    /// <summary>If true, editMessageText answers 400 "message is not modified".</summary>
    public bool NotModified { get; set; }

    public IReadOnlyList<BotCall> Calls
    {
        get { lock (_calls) return _calls.ToList(); }
    }

    public List<BotCall> CallsOf(string method) => Calls.Where(c => c.Method == method).ToList();

    public List<BotCall> Sent => CallsOf("sendMessage");

    public void ClearCalls()
    {
        lock (_calls) _calls.Clear();
    }

    public void AddBot(string token, long id, string username) => _bots[token] = (id, username);

    public long QueueMessage(long chatId, string text, string chatType = "private", string firstName = "Mama")
    {
        lock (_updates)
        {
            var id = _nextUpdateId++;
            _updates.Add(new JsonObject
            {
                ["update_id"] = id,
                ["message"] = new JsonObject
                {
                    ["message_id"] = id,
                    ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = chatType },
                    ["from"] = new JsonObject { ["id"] = chatId, ["first_name"] = firstName },
                    ["text"] = text,
                },
            });
            return id;
        }
    }

    public long QueueCallback(long chatId, long messageId, string data)
    {
        lock (_updates)
        {
            var id = _nextUpdateId++;
            _updates.Add(new JsonObject
            {
                ["update_id"] = id,
                ["callback_query"] = new JsonObject
                {
                    ["id"] = "cb" + id,
                    ["data"] = data,
                    ["message"] = new JsonObject { ["message_id"] = messageId, ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = "private" } },
                },
            });
            return id;
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is not { Host: Host } uri)
            throw new InvalidOperationException($"The server called a host other than the fake Bot API: {request.RequestUri?.Host}");
        var body = request.Content is null ? new JsonObject() : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken))!.AsObject();
        var segments = uri.AbsolutePath.Trim('/').Split('/');
        var token = segments[0]["bot".Length..];
        var method = segments[1];
        lock (_calls) _calls.Add(new BotCall(token, method, body));

        if (NetworkDown)
            throw new HttpRequestException($"Connection refused ({uri})");
        if (!_bots.TryGetValue(token, out var bot))
            return Json(HttpStatusCode.NotFound, new JsonObject { ["ok"] = false, ["error_code"] = 404, ["description"] = "Not Found" });

        switch (method)
        {
            case "getMe":
                return Ok(new JsonObject { ["id"] = bot.Id, ["is_bot"] = true, ["username"] = bot.Username });
            case "getUpdates":
                if (GetUpdatesStatus is { } status)
                    return Json((HttpStatusCode)status, new JsonObject
                    {
                        ["ok"] = false, ["error_code"] = status,
                        ["description"] = "Conflict: terminated by other getUpdates request; token " + token,
                    });
                var offset = body["offset"]?.GetValue<long>() ?? 0;
                lock (_updates)
                {
                    _updates.RemoveAll(u => u["update_id"]!.GetValue<long>() < offset);
                    return Ok(new JsonArray(_updates.Select(u => (JsonNode)u.DeepClone()).ToArray()));
                }
            case "sendMessage" when ChatBlocked:
                return Json(HttpStatusCode.Forbidden, new JsonObject { ["ok"] = false, ["error_code"] = 403, ["description"] = "Forbidden: bot was blocked by the user" });
            case "editMessageText" when NotModified:
                return Json(HttpStatusCode.BadRequest, new JsonObject
                {
                    ["ok"] = false, ["error_code"] = 400,
                    ["description"] = "Bad Request: message is not modified: specified new message content and reply markup are exactly the same",
                });
            case "sendMessage" or "editMessageText":
                if (RefuseHtml && body["parse_mode"] is not null)
                    return Json(HttpStatusCode.BadRequest, new JsonObject { ["ok"] = false, ["error_code"] = 400, ["description"] = "Bad Request: can't parse entities" });
                return Ok(new JsonObject
                {
                    ["message_id"] = method == "sendMessage" ? Interlocked.Increment(ref _nextMessageId) : body["message_id"]!.GetValue<long>(),
                    ["chat"] = new JsonObject { ["id"] = body["chat_id"]!.GetValue<long>() },
                });
            case "answerCallbackQuery":
                return Ok(JsonValue.Create(true));
            case "setMyCommands" when RefuseCommands:
                return Json(HttpStatusCode.BadRequest, new JsonObject { ["ok"] = false, ["error_code"] = 400, ["description"] = "Bad Request: BOT_COMMANDS_TOO_MUCH" });
            case "setMyCommands" or "deleteMyCommands" or "setChatMenuButton":
                return Ok(JsonValue.Create(true));
            default:
                return Json(HttpStatusCode.BadRequest, new JsonObject { ["ok"] = false, ["description"] = "Unknown method " + method });
        }
    }

    private static HttpResponseMessage Ok(JsonNode result) => Json(HttpStatusCode.OK, new JsonObject { ["ok"] = true, ["result"] = result });

    private static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}

/// <summary>Keeps each log line of the server, for the test that no line contains the bot token.</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyList<string> Lines => _lines.ToList();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _lines);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}
