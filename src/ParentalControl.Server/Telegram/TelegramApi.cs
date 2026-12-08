using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ParentalControl.Server.Telegram;

/// <summary>
/// The HTTP transport of the Bot API. Production uses a plain <see cref="SocketsHttpHandler"/>; a test registers a fake
/// Bot API. The client is not made with <c>IHttpClientFactory</c>: its logging handlers would write the request URL,
/// and the URL of the Bot API contains the token (server-telegram, design D2).
/// </summary>
public sealed class TelegramTransport(HttpMessageHandler handler)
{
    public HttpMessageHandler Handler { get; } = handler;

    public static TelegramTransport Default() => new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        ConnectTimeout = TimeSpan.FromSeconds(15),
    });
}

/// <summary>Replaces each bot token in a text with <c>&lt;token&gt;</c> (design D2).</summary>
public static partial class TelegramRedaction
{
    [GeneratedRegex(@"\d{5,16}:[A-Za-z0-9_-]{30,64}")]
    private static partial Regex TokenPattern();

    /// <summary>The text without <paramref name="token"/> and without any other text in the form of a bot token.</summary>
    public static string Redact(string? text, string? token = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        if (!string.IsNullOrEmpty(token))
            text = text.Replace(token, "<token>", StringComparison.Ordinal);
        return TokenPattern().Replace(text, "<token>");
    }

    /// <summary>
    /// True if the text has the form of a bot token: the bot id, a colon and the secret. Only such a text goes into the
    /// path of a Bot API URL, so a token can never change the path or the host.
    /// </summary>
    public static bool IsTokenShape(string? token) => token is not null && TokenPattern().Match(token) is { Success: true } m
        && m.Index == 0 && m.Length == token.Length;
}

/// <summary>The kind of a failed Bot API call.</summary>
public enum TelegramFailure
{
    None,

    /// <summary>Telegram refused the request (400), for example an HTML parse error.</summary>
    BadRequest,

    /// <summary>The token is not valid (401, or 404 for a token that Telegram does not know).</summary>
    Unauthorized,

    /// <summary>The chat blocked the bot or does not exist any more (403). The token is still valid.</summary>
    ChatUnreachable,

    /// <summary>Another <c>getUpdates</c> or a webhook uses the token (409).</summary>
    Conflict,

    /// <summary>Too many requests (429), or an error of Telegram (5xx).</summary>
    Busy,

    /// <summary>No answer: a network error or a timeout.</summary>
    Network,
}

/// <summary>The answer of one Bot API call. <see cref="Description"/> never contains the token.</summary>
public sealed record TelegramResult(TelegramFailure Failure, JsonNode? Result, string? Description, int? RetryAfterSeconds = null)
{
    public bool Ok => Failure == TelegramFailure.None;
}

/// <summary>
/// The calls of the Bot API that the server uses. The base URL is <c>PCS_TELEGRAM_API_BASE</c> (default
/// <c>https://api.telegram.org</c>). It never logs a URL, and each text that it returns or logs goes through
/// <see cref="TelegramRedaction.Redact"/>.
/// </summary>
public sealed class TelegramApi
{
    /// <summary>The long poll of <c>getUpdates</c> in seconds (design D4).</summary>
    public const int PollTimeoutSeconds = 50;

    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly ILogger<TelegramApi> _logger;

    public TelegramApi(TelegramTransport transport, Hosting.ServerOptions options, ILogger<TelegramApi> logger)
    {
        _http = new HttpClient(transport.Handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(PollTimeoutSeconds + 20) };
        _base = options.TelegramApiBase;
        _logger = logger;
    }

    public Task<TelegramResult> GetMeAsync(string token, CancellationToken ct) => CallAsync(token, "getMe", new JsonObject(), ct);

    public Task<TelegramResult> GetUpdatesAsync(string token, long offset, int timeoutSeconds, CancellationToken ct) =>
        CallAsync(token, "getUpdates", new JsonObject
        {
            ["offset"] = offset,
            ["timeout"] = timeoutSeconds,
            ["allowed_updates"] = new JsonArray("message", "callback_query"),
        }, ct);

    /// <param name="keyboard">The <c>reply_markup</c> object, or null.</param>
    public Task<TelegramResult> SendMessageAsync(string token, long chatId, string text, string? parseMode, JsonNode? keyboard, CancellationToken ct)
    {
        var body = new JsonObject { ["chat_id"] = chatId, ["text"] = text, ["link_preview_options"] = new JsonObject { ["is_disabled"] = true } };
        if (parseMode is not null) body["parse_mode"] = parseMode;
        if (keyboard is not null) body["reply_markup"] = keyboard.DeepClone();
        return CallAsync(token, "sendMessage", body, ct);
    }

    public Task<TelegramResult> EditMessageTextAsync(string token, long chatId, long messageId, string text, string? parseMode, JsonNode? keyboard,
        CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["chat_id"] = chatId, ["message_id"] = messageId, ["text"] = text,
            ["link_preview_options"] = new JsonObject { ["is_disabled"] = true },
        };
        if (parseMode is not null) body["parse_mode"] = parseMode;
        if (keyboard is not null) body["reply_markup"] = keyboard.DeepClone();
        return CallAsync(token, "editMessageText", body, ct);
    }

    public Task<TelegramResult> AnswerCallbackQueryAsync(string token, string callbackId, string text, CancellationToken ct) =>
        CallAsync(token, "answerCallbackQuery", new JsonObject { ["callback_query_id"] = callbackId, ["text"] = text }, ct);

    /// <summary>The command list for the scope of one chat (telegram-menu, design D2).</summary>
    public Task<TelegramResult> SetMyCommandsAsync(string token, IEnumerable<Domain.ParentMenu.BotCommandItem> commands, long chatId,
        CancellationToken ct) =>
        CallAsync(token, "setMyCommands", new JsonObject
        {
            ["commands"] = new JsonArray(commands.Select(c => (JsonNode)new JsonObject { ["command"] = c.Command, ["description"] = c.Description }).ToArray()),
            ["scope"] = ChatScope(chatId),
        }, ct);

    /// <summary>Removes the command list of the scope of one chat.</summary>
    public Task<TelegramResult> DeleteMyCommandsAsync(string token, long chatId, CancellationToken ct) =>
        CallAsync(token, "deleteMyCommands", new JsonObject { ["scope"] = ChatScope(chatId) }, ct);

    /// <summary>Sets the menu button of one private chat to the command list.</summary>
    public Task<TelegramResult> SetChatMenuButtonAsync(string token, long chatId, CancellationToken ct) =>
        CallAsync(token, "setChatMenuButton", new JsonObject { ["chat_id"] = chatId, ["menu_button"] = new JsonObject { ["type"] = "commands" } }, ct);

    private static JsonObject ChatScope(long chatId) => new() { ["type"] = "chat", ["chat_id"] = chatId };

    private async Task<TelegramResult> CallAsync(string token, string method, JsonObject body, CancellationToken ct)
    {
        if (!TelegramRedaction.IsTokenShape(token))
            return new TelegramResult(TelegramFailure.Unauthorized, null, "The bot token has no valid form.");

        // Not new Uri(base, relative): "bot123:abc" would parse as a URI with the scheme "bot123".
        var uri = new Uri(_base.AbsoluteUri + "bot" + token + "/" + method);
        HttpResponseMessage response;
        string text;
        try
        {
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            response = await _http.PostAsync(uri, content, ct);
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The message of an HTTP exception can name the URL; only the redacted type and message go anywhere.
            var detail = TelegramRedaction.Redact($"{ex.GetType().Name}: {ex.Message}", token);
            _logger.LogWarning("Telegram {Method}: no answer ({Detail})", method, detail);
            return new TelegramResult(TelegramFailure.Network, null, detail);
        }

        using (response)
        {
            JsonNode? json = null;
            try
            {
                json = JsonNode.Parse(text);
            }
            catch (JsonException)
            {
            }
            var description = TelegramRedaction.Redact(json?["description"]?.GetValue<string>(), token);
            if (response.IsSuccessStatusCode && json?["ok"]?.GetValue<bool>() == true)
                return new TelegramResult(TelegramFailure.None, json["result"], null);

            var retryAfter = json?["parameters"]?["retry_after"]?.GetValue<int>();
            var failure = response.StatusCode switch
            {
                HttpStatusCode.BadRequest => TelegramFailure.BadRequest,
                HttpStatusCode.Unauthorized or HttpStatusCode.NotFound => TelegramFailure.Unauthorized,
                HttpStatusCode.Forbidden => TelegramFailure.ChatUnreachable,
                HttpStatusCode.Conflict => TelegramFailure.Conflict,
                _ => TelegramFailure.Busy,
            };
            _logger.LogWarning("Telegram {Method}: HTTP {Status} {Description}", method, (int)response.StatusCode, description);
            return new TelegramResult(failure, null, description, retryAfter);
        }
    }
}
