using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.ParentMenu;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.Schedule;

namespace ParentalControl.Core.Services;

/// <summary>A running Category Break for Telegram <c>/break</c> (category-breaks, design D8).</summary>
public sealed record RunningCategoryBreak(int UserId, string Username, Domain.Categories.AppCategory Category, DateTime StartUtc, DateTime EndsUtc);

public sealed partial class TelegramBotService
{
    // server-telegram, design D1: each Bot API call of the PC goes through the gate, which sends nothing in Server Mode.
    private static readonly HttpClient HttpClient = new(new ParentalControl.Core.ServerSync.TelegramServerModeGate(new HttpClientHandler()))
    {
        Timeout = TimeSpan.FromSeconds(30)
    };

    /// <summary>
    /// In Server Mode the PC sends each alert for the parent to the Policy Server (server-telegram, design D6): a typed
    /// alert waits in the database queue until the sync worker sends it. The caller applied the notification settings.
    /// Returns true: the alert waits for the server.
    /// </summary>
    private bool RouteToServer(string kind, ParentalControl.Domain.PolicySync.ParentAlertPayload payload, DateTime eventTimeLocal)
    {
        // A failed database write keeps the alert in memory (no loss while the service runs).
        ParentalControl.Core.ServerSync.ServerAlertQueue.EnqueueOrHold(kind, payload, eventTimeLocal);
        return true;
    }

    // A fresh read: the Admin app writes server_link in its own process, and the copy of the service is up to 30 s old.
    private static bool InServerMode => ServerMode.IsServerModeNow();

    private static string Hm(TimeOnly? time) => time?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    private readonly Serilog.ILogger _logger;
    private long _lastUpdateId = 0;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int RequestId, DateTime ExpiresAt)> _pendingCustomDeclines = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _pendingAskUsers = new();

    public static Func<string, Task<ScreenCaptureRecord?>>? OnCaptureRequested { get; set; }
    public static Func<Task<string>>? OnStatusRequested { get; set; }
    public static Func<string, string, string, int, string?, Task<(bool success, string message)>>? OnPromptDispatchRequested { get; set; }
    public static Func<int, Task<bool>>? OnLockSessionRequested { get; set; }
    public static Func<string, int, Task<bool>>? OnGrantBonusMinutesRequested { get; set; }
    public static Func<Task<List<(int sessionId, string username, string sid)>>>? OnGetActiveSessionsRequested { get; set; }
    /// <summary>The Break Rule and the break state of each Restricted User (Telegram <c>/break</c>).</summary>
    public static Func<Task<IReadOnlyList<BreakStatus>>>? OnBreakStatusRequested { get; set; }
    /// <summary>Ends the Break of a user that started at the given time (Unix seconds). Returns the outcome and the user name.</summary>
    public static Func<int, long, Task<(ParentEndOutcome Outcome, string Username)>>? OnEndBreakRequested { get; set; }

    /// <summary>The running Category Breaks of each Restricted User (Telegram <c>/break</c>, category-breaks design D8).</summary>
    public static Func<Task<IReadOnlyList<RunningCategoryBreak>>>? OnCategoryBreakStatusRequested { get; set; }

    /// <summary>Ends the Category Break of the user and category with the start of the button (category-breaks design D8).</summary>
    public static Func<int, Domain.Categories.AppCategory, long, Task<(ParentEndOutcome Outcome, string Username)>>? OnEndCategoryBreakRequested { get; set; }

    public TelegramBotService(Serilog.ILogger logger)
    {
        _logger = logger;
    }

    public static async Task<bool> CheckConnectivityAsync()
    {
        // Server Mode: no request to Telegram. The request page asks ServerContact instead.
        if (InServerMode) return false;

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var response = await HttpClient.GetAsync("https://api.telegram.org", cts.Token);
            return response.IsSuccessStatusCode || (int)response.StatusCode < 500;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> SendGraceRequestAlertAsync(GraceRequest request, string username)
    {
        // Server Mode: the request page sends the request to the server (server-telegram, design D7).
        if (InServerMode) return false;

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId))
        {
            _logger.Warning("Telegram alert skipped: bot token or chat ID is not configured.");
            return false;
        }

        string text;
        object inlineKeyboard;

        if (string.Equals(request.RequestType, "schedule_change", StringComparison.OrdinalIgnoreCase))
        {
            var targetDate = request.TargetDate ?? request.Date;
            var startStr = request.RequestedStart.HasValue ? request.RequestedStart.Value.ToString("HH:mm") : "08:00";
            var endStr = request.RequestedEnd.HasValue ? request.RequestedEnd.Value.ToString("HH:mm") : "21:00";

            // The template of the Domain (server-telegram task 1.4): the server sends the same words in HTML.
            text = ParentTelegramTexts.GraceRequestScheduleChange(username, targetDate, request.RequestedMinutes, startStr, endStr,
                request.Reason, request.CreatedAt);

            inlineKeyboard = new
            {
                inline_keyboard = new object[][]
                {
                    new object[] { new { text = "✅ Nur für diesen Tag erlauben", callback_data = $"app_exc:{request.Id}:0" } },
                    new object[] { new { text = "🌟 Für jede Woche erlauben", callback_data = $"app_perm:{request.Id}:0" } },
                    new object[] { new { text = "❌ Ablehnen", callback_data = $"dec_menu:{request.Id}:0" } }
                }
            };
        }
        else
        {
            text = ParentTelegramTexts.GraceRequestExtension(username, request.RequestedMinutes, request.Reason, request.CreatedAt);

            // bedtime-extension, design D2: the extra choice with the Fitting End, for the requested minutes only.
            TimeOnly? fitEnd = null;
            try { fitEnd = TodayCommands.FitEnd(request); }
            catch (Exception ex) { _logger.Warning(ex, "Fitting End of request {RequestId} failed", request.Id); }
            if (fitEnd is { } fit && TodayNotices.EndToday(request.UserId) is { } todayEnd)
                text += "\n\n" + TodayTelegramTexts.CardLine(todayEnd, fit);

            var allButtons = ParentTelegramTexts.ApproveMinuteOptions(request.RequestedMinutes)
                .Select(m => (object)new { text = ParentTelegramTexts.ApproveMinutesButton(m), callback_data = $"approve:{request.Id}:{m}" })
                .ToList();
            allButtons.Add(new { text = ParentTelegramTexts.DeclineButton, callback_data = $"dec_menu:{request.Id}:0" });

            object[][] buttonRows;
            if (allButtons.Count <= 3)
            {
                buttonRows = new[] { allButtons.ToArray() };
            }
            else
            {
                buttonRows = allButtons
                    .Select((btn, idx) => new { btn, idx })
                    .GroupBy(x => x.idx / 2)
                    .Select(g => g.Select(x => x.btn).ToArray())
                    .ToArray();
            }

            if (fitEnd is { } end)
                buttonRows = buttonRows.Append(new object[]
                {
                    new
                    {
                        text = TodayTelegramTexts.ExtendButton(request.RequestedMinutes, end),
                        callback_data = $"apx:{request.Id}:{request.RequestedMinutes}:{TodayEnd.Compact(end)}",
                    },
                }).ToArray();

            inlineKeyboard = new
            {
                inline_keyboard = buttonRows
            };
        }
        var payload = new
        {
            chat_id = chatId,
            text = text,
            parse_mode = "Markdown",
            reply_markup = inlineKeyboard
        };

        try
        {
            var url = $"https://api.telegram.org/bot{token}/sendMessage";
            var json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await HttpClient.PostAsync(url, content);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to dispatch Telegram grace request notification");
            return false;
        }
    }

    public async Task PollUpdatesAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // server-telegram, design D1: no getUpdates in Server Mode, at once and with no condition. The worker reads
            // the mode at each loop, so a Pairing stops the poll and an unpair starts it again (with a local token).
            if (InServerMode)
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                continue;
            }

            var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
            var configuredChatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);

            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(configuredChatId))
            {
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                continue;
            }

            // telegram-menu (design D2): the command list of the configured chat, after the Server Mode check.
            await EnsureCommandsAsync(token, configuredChatId);

            try
            {
                var url = $"https://api.telegram.org/bot{token}/getUpdates?offset={_lastUpdateId + 1}&timeout=10";
                var response = await HttpClient.GetAsync(url, stoppingToken);

                if (!response.IsSuccessStatusCode)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                var jsonStr = await response.Content.ReadAsStringAsync(stoppingToken);
                var doc = JsonNode.Parse(jsonStr);
                var results = doc?["result"]?.AsArray();

                if (results != null)
                {
                    foreach (var item in results)
                    {
                        var updateId = item?["update_id"]?.GetValue<long>() ?? 0;
                        if (updateId > _lastUpdateId)
                        {
                            _lastUpdateId = updateId;
                        }

                        var callbackQuery = item?["callback_query"];
                        if (callbackQuery != null)
                        {
                            await HandleCallbackQueryAsync(token, configuredChatId, callbackQuery);
                        }

                        var message = item?["message"];
                        if (message != null)
                        {
                            await HandleMessageAsync(token, configuredChatId, message);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Error while polling Telegram updates");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleCallbackQueryAsync(string botToken, string configuredChatId, JsonNode callbackQuery)
    {
        var callbackId = callbackQuery["id"]?.GetValue<string>() ?? "";
        var data = callbackQuery["data"]?.GetValue<string>() ?? "";
        var messageNode = callbackQuery["message"];
        var messageId = messageNode?["message_id"]?.GetValue<long>() ?? 0;
        var chatId = messageNode?["chat"]?["id"]?.ToString() ?? "";

        if (chatId != configuredChatId)
        {
            _logger.Warning("Unauthorized Telegram callback attempt from chat {ChatId}", chatId);
            await AnswerCallbackQueryAsync(botToken, callbackId, "Nicht erlaubt.");
            return;
        }

        // telegram-menu (design D6): a tap of the Parent Menu, after the chat check.
        if (data.StartsWith(MenuCallback.Prefix + ":", StringComparison.Ordinal))
        {
            await HandleMenuCallbackAsync(botToken, configuredChatId, callbackId, messageId, data);
            return;
        }

        var parts = data.Split(':');
        if (parts.Length < 3)
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, "Ungültiger Befehl.");
            return;
        }
        var action = parts[0];
        if (action == BreakCallback.Action)
        {
            await HandleEndBreakCallbackAsync(botToken, configuredChatId, callbackId, messageId, data);
            return;
        }
        if (action == CategoryBreakCallback.Action)
        {
            await HandleEndCategoryBreakCallbackAsync(botToken, configuredChatId, chatId, callbackId, messageId, data);
            return;
        }
        if (action == "admin_verify")
        {
            var subAction = parts[1].ToLowerInvariant(); // "self" or "lock"
            int.TryParse(parts[2], out var targetSessionId);

            if (subAction == "self")
            {
                await AnswerCallbackQueryAsync(botToken, callbackId, "Anmeldung bestätigt.");
                await EditMessageTextAsync(botToken, configuredChatId, messageId,
                    $"✅ *Anmeldung als Administrator bestätigt*\n"
                    + $"Bestätigt um: `{DateTime.Now:HH:mm:ss}`\n"
                    + $"Die Sitzung auf dem PC {ParentTelegramTexts.CodeText(Environment.MachineName)} ist in Ordnung.");
            }
            else if (subAction == "lock")
            {
                await AnswerCallbackQueryAsync(botToken, callbackId, "PC gesperrt!");
                if (targetSessionId > 0)
                {
                    SessionManager.LockSession(targetSessionId);
                }
                var consoleId = SessionManager.GetActiveConsoleSessionId();
                if (consoleId >= 0 && consoleId != targetSessionId)
                {
                    SessionManager.LockSession(consoleId);
                }

                EventRepository.LogEvent("SYSTEM", EventType.SECURITY_ALERT,
                    $"Workstation locked remotely via Telegram: unauthorized admin login alert on session {targetSessionId}");

                await EditMessageTextAsync(botToken, configuredChatId, messageId,
                    $"🔒 *Zugriff abgelehnt: PC gesperrt*\n"
                    + $"Der Dienst hat den PC {ParentTelegramTexts.CodeText(Environment.MachineName)} um `{DateTime.Now:HH:mm:ss}` gesperrt.");
            }
            return;
        }

        if (action == "ask_pick_user")
        {
            var targetUser = parts[1];
            _pendingAskUsers[configuredChatId] = targetUser;
            await AnswerCallbackQueryAsync(botToken, callbackId, $"Ausgewählt: {targetUser}");
            await EditMessageTextAsync(botToken, configuredChatId, messageId,
                $"💬 Schreibe deine Nachricht an *{EscapeMarkdown(targetUser)}*:\n_(Beispiel: Bist du mit den Hausaufgaben fertig? [Ja|Noch nicht 15m])_");
            return;
        }

        if (action == "prompt_act")
        {
            var subAction = parts[1];
            if (subAction == "grant")
            {
                int.TryParse(parts[2], out var mins);
                var targetUser = parts.Length > 3 ? parts[3] : "";
                if (OnGrantBonusMinutesRequested != null && !string.IsNullOrEmpty(targetUser))
                {
                    await OnGrantBonusMinutesRequested(targetUser, mins);
                    await AnswerCallbackQueryAsync(botToken, callbackId, $"+{mins} Minuten gegeben.");
                    var origText = messageNode?["text"]?.ToString() ?? "";
                    await EditMessageTextAsync(botToken, configuredChatId, messageId,
                        origText + $"\n\n✅ *{EscapeMarkdown(targetUser)} hat +{mins} Minuten bekommen.*");
                }
                else
                {
                    await AnswerCallbackQueryAsync(botToken, callbackId, "Fehler: keine Minuten gegeben.");
                }
            }
            else if (subAction == "lock")
            {
                int.TryParse(parts[2], out var targetSessionId);
                if (OnLockSessionRequested != null)
                {
                    await OnLockSessionRequested(targetSessionId);
                    await AnswerCallbackQueryAsync(botToken, callbackId, "PC gesperrt!");
                    var origText = messageNode?["text"]?.ToString() ?? "";
                    await EditMessageTextAsync(botToken, configuredChatId, messageId,
                        origText + $"\n\n🔒 *Du hast den PC gesperrt.*");
                }
                else
                {
                    await AnswerCallbackQueryAsync(botToken, callbackId, "Fehler: PC nicht gesperrt.");
                }
            }
            else if (subAction == "dismiss")
            {
                if (int.TryParse(parts[2], out var promptId))
                {
                    SessionPromptRepository.DismissPrompt(promptId);
                }
                await AnswerCallbackQueryAsync(botToken, callbackId, "Geschlossen.");
                var origText = messageNode?["text"]?.ToString() ?? "";
                await EditMessageTextAsync(botToken, configuredChatId, messageId,
                    origText + $"\n\n👌 *Geschlossen.*");
            }
            return;
        }


        if (action == TodayCallback)
        {
            await HandleTodayCallbackAsync(botToken, configuredChatId, callbackId, messageId, parts);
            return;
        }

        if (!int.TryParse(parts[1], out var requestId))
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, "Ungültige Daten.");
            return;
        }
        _ = int.TryParse(parts[2], out var bonusMins);

        var req = GraceRequestRepository.GetById(requestId);
        if (req == null)
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, "Anfrage nicht gefunden.");
            return;
        }

        if (req.Status != "PENDING")
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, $"Die Anfrage ist schon beantwortet: {StatusText(req.Status)}.");
            return;
        }

        if (action == "approve" || action == "apx")
        {
            // bedtime-extension, design D2: "apx" carries the end of its button; a request of another day gets no later end.
            TimeOnly? extendEnd = null;
            if (action == "apx")
            {
                extendEnd = parts.Length > 3 ? TodayEnd.Parse(parts[3]) : null;
                if (extendEnd is null)
                {
                    await AnswerCallbackQueryAsync(botToken, callbackId, "Ungültige Daten.");
                    return;
                }
                if (req.Date != ControlTime.Current.Today)
                {
                    await AnswerCallbackQueryAsync(botToken, callbackId, TodayTelegramTexts.DayOver);
                    return;
                }
            }

            var endBefore = TodayNotices.EndToday(req.UserId);
            GraceRequestRepository.Resolve(requestId, "APPROVED");
            UsageRepository.AddBonusMinutes(req.UserId, req.Date, bonusMins);
            if (extendEnd is { } until)
                TodayCommands.ExtendTo(req.UserId, until);

            var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == req.UserId);
            if (user != null)
            {
                EventRepository.LogEvent(user.Sid, EventType.LOGIN, extendEnd is { } e
                    ? $"Grace granted: +{bonusMins}m and today until {TodayEnd.Text(e)} by Admin (Request #{requestId})"
                    : $"Grace granted: +{bonusMins}m by Admin (Request #{requestId})");

                var laterEnd = TodayNotices.Take(req.UserId, endBefore);
                // An information message also goes to a disconnected session (child-overlay-notices, design D10).
                var userSession = SessionManager.GetSessionsForInfo(user.Sid).FirstOrDefault();
                if (userSession.Sid != null)
                {
                    var (title, body) = TodayNotices.BonusMessage(ChildTexts(), bonusMins, laterEnd);
                    NotificationManager.SendMessage(userSession.SessionId, title, body, isWarning: false, timeoutSeconds: 20);
                }
            }

            if (extendEnd is { } shown)
            {
                await AnswerCallbackQueryAsync(botToken, callbackId, TodayTelegramTexts.ApprovedUntilShort(bonusMins, shown));
                await EditMessageTextAsync(botToken, configuredChatId, messageId,
                    $"✅ *Anfrage #{requestId} erlaubt* (+{bonusMins} Min. und heute bis {TodayEnd.Text(TodayNotices.EndToday(req.UserId) ?? shown)} Uhr)\nBeantwortet um {DateTime.Now:HH:mm:ss}");
            }
            else
            {
                await AnswerCallbackQueryAsync(botToken, callbackId, $"+{bonusMins} Min. erlaubt!");
                await EditMessageTextAsync(botToken, configuredChatId, messageId,
                    $"✅ *Anfrage #{requestId} erlaubt* (+{bonusMins} Min.)\nBeantwortet um {DateTime.Now:HH:mm:ss}");
            }
        }
        else if (action == "app_exc" || action == "app_perm")
        {
            // In Server Mode the bot of the PC does not run (server-telegram, design D1); the approval writes nothing then.
            var permanent = action == "app_perm";
            var change = await ScheduleChangeApproval.ApproveAsync(req, permanent, CancellationToken.None);
            if (!change.IsApproved)
            {
                _logger.Warning("Schedule change {RequestId} not applied: {Outcome}", requestId, change.Outcome);
                await AnswerCallbackQueryAsync(botToken, callbackId, ServerModeTexts.BotOnServer);
                return;
            }

            // bedtime-extension, design D7: the exception message names the end; the tick must not show it again.
            try { TodayNotices.Take(req.UserId); }
            catch (Exception ex) { _logger.Warning(ex, "Later end of user {UserId} not read", req.UserId); }

            var targetDate = change.TargetDate;
            var targetDayOfWeek = change.DayOfWeek;
            var start = change.Start;
            var end = change.End;
            var mins = change.Minutes;
            var serverLine = string.Empty;

            var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == req.UserId);
            if (user != null)
            {
                EventRepository.LogEvent(user.Sid, EventType.LOGIN, permanent
                    ? $"Permanent schedule approved for {targetDayOfWeek}: {mins}m ({start:HH:mm}-{end:HH:mm}) (Request #{requestId}){(serverLine.Length > 0 ? " via the Policy Server" : "")}"
                    : $"Schedule exception approved for {targetDate:yyyy-MM-dd}: {mins}m ({start:HH:mm}-{end:HH:mm}) (Request #{requestId}){(serverLine.Length > 0 ? " via the Policy Server" : "")}");
                // An information message also goes to a disconnected session (child-overlay-notices, design D10).
                var userSession = SessionManager.GetSessionsForInfo(user.Sid).FirstOrDefault();
                if (userSession.Sid != null)
                {
                    var texts = ChildTexts();
                    if (permanent)
                    {
                        NotificationManager.SendMessage(userSession.SessionId, texts["weekly_title"],
                            texts.Format("weekly_body",
                                ("day", SessionTexts.DayName(texts, targetDayOfWeek)),
                                ("minutes", mins),
                                ("start", start.ToString("HH:mm")),
                                ("end", end.ToString("HH:mm"))),
                            isWarning: false, timeoutSeconds: 20);
                    }
                    else
                    {
                        NotificationManager.SendMessage(userSession.SessionId, texts["exception_title"],
                            texts.Format("exception_body",
                                ("date", SessionTexts.FormatDate(texts, targetDate)),
                                ("minutes", mins),
                                ("start", start.ToString("HH:mm")),
                                ("end", end.ToString("HH:mm"))),
                            isWarning: false, timeoutSeconds: 20);
                    }
                }
            }

            if (permanent)
            {
                await AnswerCallbackQueryAsync(botToken, callbackId, "Wochenplan geändert!");
                await EditMessageTextAsync(botToken, configuredChatId, messageId,
                    $"🌟 *Zeitplan-Anfrage #{requestId} erlaubt (jede Woche)*\nTag: `{GermanDay(targetDayOfWeek)}`\nBildschirmzeit: {mins} Min. ({start:HH:mm} – {end:HH:mm} Uhr)\nBeantwortet um {DateTime.Now:HH:mm:ss}{serverLine}");
            }
            else
            {
                await AnswerCallbackQueryAsync(botToken, callbackId, "Ausnahme erlaubt!");
                await EditMessageTextAsync(botToken, configuredChatId, messageId,
                    $"✅ *Zeitplan-Anfrage #{requestId} erlaubt (nur dieser Tag)*\nDatum: `{targetDate:dd.MM.yyyy}`\nBildschirmzeit: {mins} Min. ({start:HH:mm} – {end:HH:mm} Uhr)\nBeantwortet um {DateTime.Now:HH:mm:ss}{serverLine}");
            }
        }
        else if (action == "dec_menu")
        {
            var presetsKeyboard = new
            {
                inline_keyboard = new object[][]
                {
                    new object[] { new { text = "📚 Erst Hausaufgaben", callback_data = $"dec_preset:{requestId}:1" } },
                    new object[] { new { text = "🌙 Schlafenszeit", callback_data = $"dec_preset:{requestId}:2" } },
                    new object[] { new { text = "🍽️ Essenszeit", callback_data = $"dec_preset:{requestId}:3" } },
                    new object[] { new { text = "⚠️ Regel nicht eingehalten", callback_data = $"dec_preset:{requestId}:4" } },
                    new object[] { new { text = "✍️ Eigenen Grund schreiben", callback_data = $"dec_custom:{requestId}:0" } },
                    new object[] { new { text = "❌ Ohne Grund ablehnen", callback_data = $"dec_preset:{requestId}:0" } }
                }
            };

            await AnswerCallbackQueryAsync(botToken, callbackId, "Grund wählen:");
            await EditMessageTextAndKeyboardAsync(botToken, configuredChatId, messageId,
                $"❌ *Wähle den Grund für die Ablehnung von Anfrage #{requestId}:*", presetsKeyboard);
        }
        else if (action == "dec_preset")
        {
            // The child sees the reason, so it follows the Language Preset. The Telegram buttons are German.
            var reasonTexts = ChildTexts();
            string declineReason = bonusMins is >= 1 and <= 4
                ? reasonTexts[$"decline_reason_{bonusMins}"]
                : reasonTexts["decline_reason_default"];

            GraceRequestRepository.Resolve(requestId, "DECLINED", declineReason);
            var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == req.UserId);
            if (user != null)
            {
                EventRepository.LogEvent(user.Sid, EventType.LOGIN_DENIED, $"Grace declined by parent: {declineReason} (Request #{requestId})");
                var activeSessions = SessionManager.GetActiveSessions();
                var userSession = activeSessions.FirstOrDefault(s => s.Sid == user.Sid);
                if (userSession.Sid != null)
                {
                    NotificationManager.SendMessage(userSession.SessionId, ChildTexts()["declined_title"],
                        ChildTexts().Format("declined_with_reason", ("reason", declineReason)),
                        isWarning: true, timeoutSeconds: 15);
                }
            }

            await AnswerCallbackQueryAsync(botToken, callbackId, "Abgelehnt.");
            await EditMessageTextAsync(botToken, configuredChatId, messageId,
                $"❌ *Anfrage #{requestId} abgelehnt*\nGrund: _{EscapeMarkdown(declineReason)}_\nBeantwortet um {DateTime.Now:HH:mm:ss}");
        }
        else if (action == "dec_custom")
        {
            _pendingCustomDeclines[configuredChatId] = (requestId, DateTime.UtcNow.AddMinutes(3));
            await AnswerCallbackQueryAsync(botToken, callbackId, "Grund schreiben ...");
            await EditMessageTextAsync(botToken, configuredChatId, messageId,
                $"✍️ *Schreibe den Grund für die Ablehnung von Anfrage #{requestId}:*\n(Du hast 3 Minuten Zeit.)");
        }
        else if (action == "decline")
        {
            GraceRequestRepository.Resolve(requestId, "DECLINED");
            var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == req.UserId);
            if (user != null)
            {
                EventRepository.LogEvent(user.Sid, EventType.LOGIN_DENIED, $"Grace declined by Admin (Request #{requestId})");

                var activeSessions = SessionManager.GetActiveSessions();
                var userSession = activeSessions.FirstOrDefault(s => s.Sid == user.Sid);
                if (userSession.Sid != null)
                {
                    NotificationManager.SendMessage(userSession.SessionId, ChildTexts()["declined_title"],
                        ChildTexts()["declined"],
                        isWarning: true, timeoutSeconds: 15);
                }
            }

            await AnswerCallbackQueryAsync(botToken, callbackId, "Abgelehnt.");
            await EditMessageTextAsync(botToken, configuredChatId, messageId,
                $"❌ *Anfrage #{requestId} abgelehnt*\nBeantwortet um {DateTime.Now:HH:mm:ss}");
        }
    }

    private static async Task AnswerCallbackQueryAsync(string botToken, string callbackId, string text)
    {
        try
        {
            var url = $"https://api.telegram.org/bot{botToken}/answerCallbackQuery";
            var payload = new { callback_query_id = callbackId, text = text };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            await HttpClient.PostAsync(url, content);
        }
        catch { }
    }

    private static async Task EditMessageTextAsync(string botToken, string chatId, long messageId, string text)
    {
        try
        {
            var url = $"https://api.telegram.org/bot{botToken}/editMessageText";
            var payload = new
            {
                chat_id = chatId,
                message_id = messageId,
                text = text,
                parse_mode = "Markdown"
            };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            await HttpClient.PostAsync(url, content);
        }
        catch { }
    }

    /// <summary>
    /// The button "end the Break". The chat check ran before. The service ends the Break only if the stored start
    /// equals the start in the button, so an old button does not end a later Break.
    /// </summary>
    private async Task HandleEndBreakCallbackAsync(string botToken, string configuredChatId, string callbackId, long messageId, string data)
    {
        if (!BreakCallback.TryParse(data, out var userId, out var breakStart))
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, "Ungültiger Befehl.");
            return;
        }
        if (OnEndBreakRequested == null)
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, BreakTelegramTexts.NotReady());
            return;
        }

        var (outcome, username) = await OnEndBreakRequested(userId, breakStart);
        if (outcome == ParentEndOutcome.Ended)
        {
            var text = BreakTelegramTexts.Ended(EscapeMarkdown(username));
            await AnswerCallbackQueryAsync(botToken, callbackId, BreakTelegramTexts.Ended(username));
            await EditMessageTextAsync(botToken, configuredChatId, messageId, text);
        }
        else
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, BreakTelegramTexts.AlreadyEnded());
            await EditMessageTextAsync(botToken, configuredChatId, messageId, BreakTelegramTexts.AlreadyEnded());
        }
    }

    /// <summary>
    /// The button "end the Category Break" (category-breaks, design D8). <see cref="CategoryBreakButton"/> decides: the
    /// chat check, the parse, and the end of only the Category Break of the user and category of the button with the
    /// start of the button, so an old button does not end a later Category Break.
    /// </summary>
    private async Task HandleEndCategoryBreakCallbackAsync(string botToken, string configuredChatId, string chatId, string callbackId,
        long messageId, string data)
    {
        var end = OnEndCategoryBreakRequested;
        var (result, username, category) = CategoryBreakButton.Handle(data, chatId, configuredChatId,
            end is null ? null : (userId, c, start) => end(userId, c, start).GetAwaiter().GetResult());
        switch (result)
        {
            case CategoryBreakButtonResult.NotAllowed:
                await AnswerCallbackQueryAsync(botToken, callbackId, "Nicht erlaubt.");
                break;
            case CategoryBreakButtonResult.Invalid:
                await AnswerCallbackQueryAsync(botToken, callbackId, "Ungültiger Befehl.");
                break;
            case CategoryBreakButtonResult.NotReady:
                await AnswerCallbackQueryAsync(botToken, callbackId, BreakTelegramTexts.NotReady());
                break;
            case CategoryBreakButtonResult.Ended:
                await AnswerCallbackQueryAsync(botToken, callbackId, CategoryBreakTelegramTexts.Ended(username, category));
                await EditMessageTextAsync(botToken, configuredChatId, messageId, CategoryBreakTelegramTexts.Ended(EscapeMarkdown(username), category));
                break;
            default:
                await AnswerCallbackQueryAsync(botToken, callbackId, BreakTelegramTexts.AlreadyEnded());
                await EditMessageTextAsync(botToken, configuredChatId, messageId, BreakTelegramTexts.AlreadyEnded());
                break;
        }
    }

    /// <summary>Telegram <c>/break</c>: one line per Restricted User, and a button for each running Break.</summary>
    // ═══ /heute (change bedtime-extension, design D10) ═══

    private const string TodayCallback = "tday";

    /// <summary>The buttons of one user in <c>/heute</c>.</summary>
    private static object TodayKeyboard(TodayItem item) => new
    {
        inline_keyboard = new object[][]
        {
            new object[]
            {
                new { text = TodayTelegramTexts.Plus30Button, callback_data = $"{TodayCallback}:{item.UserId}:b30" },
                new { text = TodayTelegramTexts.Plus60Button, callback_data = $"{TodayCallback}:{item.UserId}:b60" },
            },
            new object[] { new { text = TodayTelegramTexts.NoEndButton, callback_data = $"{TodayCallback}:{item.UserId}:bx" } },
            new object[]
            {
                item.BreaksOff
                    ? new { text = TodayTelegramTexts.BreaksOnButton, callback_data = $"{TodayCallback}:{item.UserId}:p0" }
                    : new { text = TodayTelegramTexts.BreaksOffButton, callback_data = $"{TodayCallback}:{item.UserId}:p1" },
            },
        },
    };

    private static string TodayText(TodayItem item) =>
        TodayTelegramTexts.Header(TelegramMarkup.Markdown) + "\n"
        + TodayTelegramTexts.UserLine(TelegramMarkup.Markdown, item.Username, item.End, item.Extended, item.BreaksOff);

    /// <summary>Answers <c>/heute</c>: one message with buttons for each Restricted User.</summary>
    private async Task SendTodayAsync(string chatId)
    {
        var users = UserRepository.GetAll().Where(u => u.IsRestricted).OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase).ToList();
        if (users.Count == 0)
        {
            await SendTextMessageAsync(chatId, TodayTelegramTexts.NoUsers);
            return;
        }
        foreach (var user in users)
        {
            var item = TodayCommands.Item(user);
            await SendTextMessageWithKeyboardAsync(chatId, TodayText(item), TodayKeyboard(item));
        }
    }

    /// <summary>A button of <c>/heute</c>: <c>tday:&lt;userId&gt;:b30|b60|bx|p1|p0</c>.</summary>
    private async Task HandleTodayCallbackAsync(string botToken, string chatId, string callbackId, long messageId, string[] parts)
    {
        if (!int.TryParse(parts[1], out var userId) || UserRepository.GetById(userId) is not { IsRestricted: true } user)
        {
            await AnswerCallbackQueryAsync(botToken, callbackId, "Diesen Benutzer gibt es nicht mehr.");
            return;
        }
        TodayItem? item;
        string answer;
        switch (parts[2])
        {
            case "b30" or "b60" or "bx":
                var (result, refusal) = TodayCommands.Bedtime(user, parts[2] switch { "b30" => 30, "b60" => 60, _ => (int?)null });
                if (result is null)
                {
                    await AnswerCallbackQueryAsync(botToken, callbackId, TodayCommands.Text(refusal));
                    return;
                }
                item = result;
                answer = TodayTelegramTexts.EndText(result.End!.Value);
                _logger.Information("Telegram moved today's end of {Username} to {End}", user.Username, result.End?.ToString("HH:mm"));
                break;
            case "p1" or "p0":
                item = TodayCommands.SetBreaksOff(user, parts[2] == "p1");
                answer = item.BreaksOff ? TodayTelegramTexts.BreaksOffDone : TodayTelegramTexts.BreaksOnDone;
                _logger.Information("Telegram set Breaks Off Today of {Username} to {Off}", user.Username, item.BreaksOff);
                break;
            default:
                await AnswerCallbackQueryAsync(botToken, callbackId, "Ungültiger Befehl.");
                return;
        }
        await AnswerCallbackQueryAsync(botToken, callbackId, answer);
        await EditMessageTextAndKeyboardAsync(botToken, chatId, messageId, TodayText(item) + "\n✅ " + answer, TodayKeyboard(item));
    }

    private async Task SendBreakStatusAsync(string chatId)
    {
        if (OnBreakStatusRequested == null)
        {
            await SendTextMessageAsync(chatId, BreakTelegramTexts.NotReady());
            return;
        }

        var items = await OnBreakStatusRequested();
        if (items.Count == 0)
        {
            await SendTextMessageAsync(chatId, BreakTelegramTexts.NoUsers());
            return;
        }

        var now = DateTime.UtcNow;
        var lines = items.Select(s => BreakTelegramTexts.Line(s, EscapeMarkdown(s.Username), now, ControlTime.Zone)).ToList();
        var buttons = items
            .Where(s => s.BreakStartedUtc is not null && s.BreakEndsUtc is { } end && now < end)
            .Select(s => new object[] { new { text = BreakTelegramTexts.EndButton(s.Username), callback_data = BreakCallback.Format(s.UserId, s.BreakStartedUtc!.Value) } })
            .ToList();

        // category-breaks (design D8): a line and an end button for each running Category Break.
        var categoryBreaks = OnCategoryBreakStatusRequested is { } read ? await read() : [];
        foreach (var b in categoryBreaks.Where(b => now < b.EndsUtc))
        {
            lines.Add(CategoryBreakTelegramTexts.Line(EscapeMarkdown(b.Username), b.Category, b.EndsUtc, ControlTime.Zone));
            buttons.Add(new object[] { new { text = CategoryBreakTelegramTexts.EndButton(b.Username, b.Category),
                callback_data = CategoryBreakCallback.Format(b.UserId, b.Category, b.StartUtc) } });
        }
        var text = BreakTelegramTexts.Header() + "\n" + string.Join("\n", lines);

        if (buttons.Count == 0)
            await SendTextMessageAsync(chatId, text);
        else
            await SendTextMessageWithKeyboardAsync(chatId, text, new { inline_keyboard = buttons.ToArray() });
    }

    /// <summary>
    /// The notice at a Category Break start, with the button that ends it (category-breaks, design D9). The caller checks
    /// the setting <c>telegram_notify_break</c>. In Server Mode the PC sends the Parent Alert
    /// <c>category_break_started</c>, but only to a server that names the feature <c>category_breaks</c>; an older server
    /// would not know the kind.
    /// </summary>
    public async Task<bool> SendCategoryBreakStartedNoticeAsync(int userId, string username, Domain.Categories.AppCategory category,
        DateTime startUtc, DateTime endUtc)
    {
        if (InServerMode)
        {
            if (!ServerSync.ServerContact.HasFeature(TelegramRoutes.FeatureCategoryBreaks)) return false;
            var sid = UserRepository.GetById(userId)?.Sid;
            if (sid is null) return false;
            return RouteToServer(ParentAlertKinds.CategoryBreakStarted,
                new ParentAlertPayload(Username: username, Sid: sid,
                    BreakStartedUtc: new DateTimeOffset(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc)),
                    BreakEndsUtc: new DateTimeOffset(DateTime.SpecifyKind(endUtc, DateTimeKind.Utc)),
                    Category: category.ToString()), DateTime.Now);
        }

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var text = CategoryBreakTelegramTexts.Notice(EscapeMarkdown(username), category, endUtc, ControlTime.Zone);
        var keyboard = new
        {
            inline_keyboard = new object[][]
            {
                new object[] { new { text = CategoryBreakTelegramTexts.NoticeButton(), callback_data = CategoryBreakCallback.Format(userId, category, startUtc) } }
            }
        };
        return await SendWithRetryAsync(() => SendTextMessageWithKeyboardAsync(chatId, text, keyboard));
    }

    /// <summary>The notice at a Break start, with the button that ends this Break. The caller checks the setting.</summary>
    public async Task<bool> SendBreakStartedNoticeAsync(int userId, string username, DateTime startUtc, DateTime endUtc)
    {
        if (InServerMode)
        {
            var sid = UserRepository.GetById(userId)?.Sid;
            if (sid is null) return false;
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.BreakStarted,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(Username: username, Sid: sid,
                    BreakStartedUtc: new DateTimeOffset(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc)),
                    BreakEndsUtc: new DateTimeOffset(DateTime.SpecifyKind(endUtc, DateTimeKind.Utc))), DateTime.Now);
        }

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var text = BreakTelegramTexts.Notice(EscapeMarkdown(username), startUtc, endUtc, ControlTime.Zone);
        var keyboard = new
        {
            inline_keyboard = new object[][]
            {
                new object[] { new { text = BreakTelegramTexts.EndButton(username), callback_data = BreakCallback.Format(userId, startUtc) } }
            }
        };
        return await SendWithRetryAsync(() => SendTextMessageWithKeyboardAsync(chatId, text, keyboard));
    }

    private async Task HandleMessageAsync(string botToken, string configuredChatId, JsonNode message)
    {
        var chatId = message?["chat"]?["id"]?.ToString() ?? "";
        if (chatId != configuredChatId) return;

        var text = message?["text"]?.ToString()?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(text)) return;

        if (_pendingAskUsers.TryGetValue(configuredChatId, out var pendingTargetUser))
        {
            _pendingAskUsers.TryRemove(configuredChatId, out _);
            await DispatchAskPromptAsync(chatId, pendingTargetUser, text);
            return;
        }

        if (_pendingCustomDeclines.TryGetValue(configuredChatId, out var pending))
        {
            if (DateTime.UtcNow < pending.ExpiresAt)
            {
                _pendingCustomDeclines.TryRemove(configuredChatId, out _);
                var customReason = text.Trim();
                GraceRequestRepository.Resolve(pending.RequestId, "DECLINED", customReason);

                var customReq = GraceRequestRepository.GetById(pending.RequestId);
                if (customReq != null)
                {
                    var user = UserRepository.GetAll().FirstOrDefault(u => u.Id == customReq.UserId);
                    if (user != null)
                    {
                        EventRepository.LogEvent(user.Sid, EventType.LOGIN_DENIED, $"Grace declined with custom reason: {customReason} (Request #{pending.RequestId})");
                        var activeSessions = SessionManager.GetActiveSessions();
                        var userSession = activeSessions.FirstOrDefault(s => s.Sid == user.Sid);
                        if (userSession.Sid != null)
                        {
                            NotificationManager.SendMessage(userSession.SessionId, ChildTexts()["declined_title"],
                                ChildTexts().Format("declined_with_reason", ("reason", customReason)),
                                isWarning: true, timeoutSeconds: 15);
                        }
                    }
                }

                await SendTextMessageAsync(chatId, $"❌ Anfrage #{pending.RequestId} abgelehnt. Grund:\n_{EscapeMarkdown(customReason)}_");
                return;
            }
            else
            {
                _pendingCustomDeclines.TryRemove(configuredChatId, out _);
            }
        }
        if (await TryMenuCommandAsync(botToken, chatId, text))
            return;

        if (text.StartsWith("/capture", StringComparison.OrdinalIgnoreCase))
        {
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var userArg = parts.Length > 1 ? parts[1].Trim() : "";

            if (OnCaptureRequested == null)
            {
                await SendTextMessageAsync(chatId, "⚠️ Die Screenshot-Funktion ist noch nicht bereit.");
                return;
            }

            await SendTextMessageAsync(chatId, $"📸 Screenshot des Desktops von {(string.IsNullOrEmpty(userArg) ? "dem aktiven Benutzer" : EscapeMarkdown(userArg))} wird angefordert ...");
            var record = await OnCaptureRequested(userArg);
            if (record != null && File.Exists(record.FilePath))
            {
                try
                {
                    var photoBytes = await File.ReadAllBytesAsync(record.FilePath);
                    var caption = ScreenCaptureCaption(null, record);
                    await SendPhotoAsync(chatId, photoBytes, caption);
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, "Cannot read or send the screen capture");
                    await SendTextMessageAsync(chatId, "❌ Der Screenshot ist nicht gesendet.");
                }
            }
            else
            {
                await SendTextMessageAsync(chatId, "❌ Kein Screenshot möglich. Der Benutzer muss angemeldet sein, und die Sitzung darf nicht gesperrt sein.");
            }
        }
        else if (text.StartsWith("/break", StringComparison.OrdinalIgnoreCase))
        {
            await SendBreakStatusAsync(chatId);
        }
        else if (text.StartsWith(TodayTelegramTexts.Command, StringComparison.OrdinalIgnoreCase))
        {
            await SendTodayAsync(chatId);
        }
        else if (text.StartsWith("/status", StringComparison.OrdinalIgnoreCase))
        {
            if (OnStatusRequested != null)
            {
                var statusText = await OnStatusRequested();
                await SendTextMessageAsync(chatId, statusText);
            }
        }
        else if (text.StartsWith("/ask", StringComparison.OrdinalIgnoreCase))
        {
            var cmdParts = text.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (cmdParts.Length < 3)
            {
                if (cmdParts.Length == 2)
                {
                    _pendingAskUsers[configuredChatId] = cmdParts[1];
                    await SendTextMessageAsync(chatId, $"💬 Schreibe deine Nachricht an *{EscapeMarkdown(cmdParts[1])}*:\n_(Beispiel: Essen ist fertig. Kommst du? [Ich komme|Gleich 5m])_");
                    return;
                }

                if (OnGetActiveSessionsRequested != null)
                {
                    var sessions = await OnGetActiveSessionsRequested();
                    var activeUsers = sessions.Select(s => s.username).Distinct().ToList();
                    if (activeUsers.Count == 0)
                    {
                        await SendTextMessageAsync(chatId, "ℹ️ Gerade ist kein Benutzer angemeldet.");
                        return;
                    }

                    var buttons = activeUsers.Select(u => new[]
                    {
                        new { text = $"👤 {u}", callback_data = $"ask_pick_user:{u}" }
                    }).ToArray();

                    await SendTextMessageWithKeyboardAsync(chatId,
                        "💬 *An welchen angemeldeten Benutzer geht die Nachricht?*",
                        new { inline_keyboard = buttons });
                    return;
                }
                await SendTextMessageAsync(chatId, "ℹ️ Format: `/ask <Benutzer> <Nachricht>` oder `/ask`");
                return;
            }

            var targetUser = cmdParts[1];
            var messageBody = cmdParts[2];
            await DispatchAskPromptAsync(chatId, targetUser, messageBody);
        }
        else if (text.StartsWith("/help", StringComparison.OrdinalIgnoreCase))
        {
            await SendTextMessageAsync(chatId, ParentTelegramTexts.Help());
        }
    }

    private async Task DispatchAskPromptAsync(string chatId, string targetUser, string rawMessage)
    {
        if (OnPromptDispatchRequested == null)
        {
            await SendTextMessageAsync(chatId, "⚠️ Die Nachrichten-Funktion ist noch nicht bereit.");
            return;
        }

        var urgency = "NORMAL";
        var body = rawMessage;

        if (body.StartsWith("!urgent ", StringComparison.OrdinalIgnoreCase))
        {
            urgency = "URGENT";
            var firstSpace = body.IndexOf(' ');
            body = body.Substring(firstSpace + 1).Trim();
        }

        string? customOptions = null;
        var match = System.Text.RegularExpressions.Regex.Match(body, @"\[(.*?)\]");
        if (match.Success)
        {
            customOptions = match.Groups[1].Value;
            body = body.Remove(match.Index, match.Length).Trim();
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            await SendTextMessageAsync(chatId, "⚠️ Die Nachricht darf nicht leer sein.");
            return;
        }

        var (success, errMsg) = await OnPromptDispatchRequested(targetUser, body, urgency, -1, customOptions);
        if (success)
        {
            var optStr = !string.IsNullOrEmpty(customOptions) ? $"\n• *Antworten:* {ParentTelegramTexts.CodeText(customOptions)}" : "";
            var urgStr = urgency == "URGENT" ? "🚨 Dringend" : "Normal";
            await SendTextMessageAsync(chatId,
                $"💬 *Nachricht an {ParentTelegramTexts.CodeText(targetUser)} gesendet*\n"
                + $"━━━━━━━━━━━━━━━━━━━━\n"
                + $"• *Nachricht:* _{EscapeMarkdown(body)}_\n"
                + $"• *Priorität:* {urgStr}{optStr}\n"
                + $"• *Zeit für die Antwort:* 120 Sekunden\n\n"
                + $"_Warte auf die Antwort vom PC ..._");
        }
        else
        {
            await SendTextMessageAsync(chatId, $"❌ Die Nachricht an {ParentTelegramTexts.CodeText(targetUser)} ist nicht gesendet: {errMsg}");
        }
    }

    public async Task<bool> SendPhotoAsync(string chatId, byte[] photoBytes, string caption)
    {
        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        if (string.IsNullOrWhiteSpace(token)) return false;

        try
        {
            var url = $"https://api.telegram.org/bot{token}/sendPhoto";
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(chatId), "chat_id");
            form.Add(new StringContent(caption), "caption");
            form.Add(new StringContent("Markdown"), "parse_mode");

            var fileContent = new ByteArrayContent(photoBytes);
            fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            form.Add(fileContent, "photo", "screenshot.jpg");

            var response = await HttpClient.PostAsync(url, form);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to send Telegram photo");
            return false;
        }
    }

    public async Task<bool> SendTextMessageAsync(string chatId, string text)
    {
        // Server Mode: a text alert of the service waits in memory for the server (no database write, design D6). The
        // server sends it without markup, so the Markdown escapes of the PC go away.
        if (InServerMode)
        {
            ParentalControl.Core.ServerSync.ServerAlertQueue.PostText(UnescapeMarkdown(text));
            return true;
        }

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        if (string.IsNullOrWhiteSpace(token)) return false;

        try
        {
            var url = $"https://api.telegram.org/bot{token}/sendMessage";
            var payload = new
            {
                chat_id = chatId,
                text = text,
                parse_mode = "Markdown"
            };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var response = await HttpClient.PostAsync(url, content);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to send Telegram text message");
            return false;
        }
    }
    public async Task<bool> SendTextMessageWithKeyboardAsync(string chatId, string text, object inlineKeyboard)
    {
        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        if (string.IsNullOrWhiteSpace(token)) return false;

        try
        {
            var url = $"https://api.telegram.org/bot{token}/sendMessage";
            var payload = new
            {
                chat_id = chatId,
                text,
                parse_mode = "Markdown",
                reply_markup = inlineKeyboard
            };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            var response = await HttpClient.PostAsync(url, content);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to send Telegram message with keyboard");
            return false;
        }
    }

    private async Task<bool> SendWithRetryAsync(Func<Task<bool>> sendAction, int maxRetries = 3)
    {
        int[] delays = { 0, 15, 30 };
        for (int i = 0; i < maxRetries; i++)
        {
            if (delays[i] > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(delays[i]));
            }
            try
            {
                if (await sendAction())
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Telegram notification attempt {Attempt} failed", i + 1);
            }
        }
        return false;
    }

    /// <summary>The time of an event for a Telegram text, with the time of the send if the send is late.</summary>
    public static string FormatTimeWithDelay(DateTime eventTime) => ParentTelegramTexts.EventTime(eventTime, DateTime.Now);

    public static string BuildSignInNotificationText(string username, string machineName, DateTime time, int remainingMinutes, TimeOnly? start, TimeOnly? end) =>
        ParentTelegramTexts.SignIn(username, machineName, FormatTimeWithDelay(time), remainingMinutes, start, end);

    public static string BuildSignOutNotificationText(string username, string machineName, DateTime time, int minutesUsedToday) =>
        ParentTelegramTexts.SignOut(username, machineName, FormatTimeWithDelay(time), minutesUsedToday);

    public static (string Text, object Keyboard) BuildAdminSignInAlert(int sessionId, string username, string machineName, DateTime time)
    {
        var text = ParentTelegramTexts.AdminSignIn(username, machineName, FormatTimeWithDelay(time));
        object keyboard = new
        {
            inline_keyboard = new object[][]
            {
                new object[]
                {
                    new { text = ParentTelegramTexts.AdminSignInSelfButton, callback_data = $"admin_verify:self:{sessionId}" },
                    new { text = ParentTelegramTexts.AdminSignInLockButton, callback_data = $"admin_verify:lock:{sessionId}" }
                }
            }
        };
        return (text, keyboard);
    }

    public async Task<bool> SendUserSignInNotificationAsync(string username, string machineName, DateTime time, int remainingMinutes, TimeOnly? start, TimeOnly? end)
    {
        if (InServerMode)
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.UserSignIn,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(Username: username, RemainingMinutes: remainingMinutes,
                    ScheduleStart: start is null ? null : Hm(start), ScheduleEnd: end is null ? null : Hm(end)), time);

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var text = BuildSignInNotificationText(username, machineName, time, remainingMinutes, start, end);

        var success = await SendWithRetryAsync(() => SendTextMessageAsync(chatId, text));
        if (!success)
        {
            var payload = JsonSerializer.Serialize(new SignInNotificationPayload
            {
                Username = username,
                MachineName = machineName,
                RemainingMinutes = remainingMinutes,
                Start = start,
                End = end
            });
            PendingNotificationRepository.Enqueue("USER_SIGN_IN", payload, time);
        }
        return success;
    }

    public async Task<bool> SendUserSignOutNotificationAsync(string username, string machineName, DateTime time, int minutesUsedToday)
    {
        if (InServerMode)
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.UserSignOut,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(Username: username, MinutesUsedToday: minutesUsedToday), time);

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var text = BuildSignOutNotificationText(username, machineName, time, minutesUsedToday);

        var success = await SendWithRetryAsync(() => SendTextMessageAsync(chatId, text));
        if (!success)
        {
            var payload = JsonSerializer.Serialize(new SignOutNotificationPayload
            {
                Username = username,
                MachineName = machineName,
                MinutesUsedToday = minutesUsedToday
            });
            PendingNotificationRepository.Enqueue("USER_SIGN_OUT", payload, time);
        }
        return success;
    }

    public async Task<bool> SendAdminSignInAlertAsync(int sessionId, string username, string machineName, DateTime time)
    {
        if (InServerMode)
        {
            // The server needs the SID for the Server Command security_lock; the target of the lock is the session.
            var sid = SessionManager.GetActiveSessions().FirstOrDefault(s => s.SessionId == sessionId).Sid ?? "S-1-0-0";
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.AdminSignIn,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(Username: username, Sid: sid, SessionId: sessionId), time);
        }

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var (text, keyboard) = BuildAdminSignInAlert(sessionId, username, machineName, time);

        var success = await SendWithRetryAsync(() => SendTextMessageWithKeyboardAsync(chatId, text, keyboard));
        if (!success)
        {
            var payload = JsonSerializer.Serialize(new AdminSignInPayload
            {
                SessionId = sessionId,
                Username = username,
                MachineName = machineName
            });
            PendingNotificationRepository.Enqueue("ADMIN_SIGN_IN", payload, time);
        }
        return success;
    }

    /// <summary>
    /// Tells the parent that a source or all sources reached the limit on failed admin logins.
    /// Returns false without a Telegram configuration; the caller then writes the event to the log only.
    /// Returns true when the message is sent, or when it waits in the Offline Notification Queue.
    /// </summary>
    public async Task<bool> SendAdminLoginBlockedAlertAsync(string source, DateTime blockedUntilLocal, bool allSources)
    {
        if (InServerMode)
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.AdminLoginBlocked,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(Source: source, AllSources: allSources, Until: new DateTimeOffset(blockedUntilLocal)),
                DateTime.Now);

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var payload = new AdminLoginBlockedPayload
        {
            MachineName = Environment.MachineName,
            Source = source,
            AllSources = allSources,
            BlockedUntilLocal = blockedUntilLocal
        };
        var success = await SendWithRetryAsync(() => SendTextMessageAsync(chatId, BuildAdminLoginBlockedText(payload)));
        if (!success)
        {
            PendingNotificationRepository.Enqueue("ADMIN_LOGIN_BLOCKED", JsonSerializer.Serialize(payload), DateTime.Now);
        }
        return true;
    }

    /// <summary>
    /// Tells the parent one time that the Remote Admin Interface is locked until the setup in the Admin app.
    /// Returns false without a Telegram configuration. Returns true when the message is sent, or when it waits in the
    /// Offline Notification Queue because the PC is offline.
    /// </summary>
    public async Task<bool> SendAdminSetupNeededNoticeAsync()
    {
        if (InServerMode)
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.AdminSetupNeeded,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(), DateTime.Now);

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var payload = new AdminSetupNeededPayload { MachineName = Environment.MachineName };
        var success = await SendWithRetryAsync(() => SendTextMessageAsync(chatId, BuildAdminSetupNeededText(payload)));
        if (!success)
        {
            PendingNotificationRepository.Enqueue("ADMIN_SETUP_NEEDED", JsonSerializer.Serialize(payload), DateTime.Now);
        }
        return true;
    }

    /// <summary>
    /// Tells the parent that the service moved an untrusted data folder away and started with a new database.
    /// Returns false without a Telegram configuration. Returns true when the message is sent, or when it waits in the
    /// Offline Notification Queue because the PC is offline.
    /// </summary>
    public async Task<bool> SendDataFolderQuarantinedAlertAsync(string movedTo, DateTime whenLocal)
    {
        if (InServerMode)
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.DataFolderQuarantined,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(To: movedTo), whenLocal);

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var payload = new DataFolderQuarantinedPayload { MachineName = Environment.MachineName, MovedTo = movedTo, WhenLocal = whenLocal };
        var success = await SendWithRetryAsync(() => SendTextMessageAsync(chatId, BuildDataFolderQuarantinedText(payload)));
        if (!success)
        {
            PendingNotificationRepository.Enqueue("DATA_FOLDER_QUARANTINED", JsonSerializer.Serialize(payload), DateTime.Now);
        }
        return true;
    }

    /// <summary>
    /// Tells the parent that the service made a new data folder with a new database, because the old folder was not
    /// usable (require-admin-sign-in, D14). Returns false without a Telegram configuration. Returns true when the message
    /// is sent, or when it waits in the Offline Notification Queue because the PC is offline.
    /// </summary>
    public async Task<bool> SendDataFolderRelocatedAlertAsync(string from, string to, DateTime whenLocal)
    {
        if (InServerMode)
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.DataFolderRelocated,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(From: from, To: to), whenLocal);

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var payload = new DataFolderRelocatedPayload { MachineName = Environment.MachineName, From = from, To = to, WhenLocal = whenLocal };
        var success = await SendWithRetryAsync(() => SendTextMessageAsync(chatId, BuildDataFolderRelocatedText(payload)));
        if (!success)
        {
            PendingNotificationRepository.Enqueue("DATA_FOLDER_RELOCATED", JsonSerializer.Serialize(payload), DateTime.Now);
        }
        return true;
    }

    /// <summary>
    /// Tells the parent that another program holds port 5050 of the web server (require-admin-sign-in, third review
    /// SF3). The owner text comes from an exe (untrusted): it is escaped and sent only as data.
    /// </summary>
    public async Task<bool> SendWebPortBlockedAlertAsync(string owner, DateTime whenLocal)
    {
        if (InServerMode)
            return RouteToServer(ParentalControl.Domain.PolicySync.ParentAlertKinds.WebPortBlocked,
                new ParentalControl.Domain.PolicySync.ParentAlertPayload(Owner: owner), whenLocal);

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var payload = new WebPortBlockedPayload { MachineName = Environment.MachineName, Owner = owner, WhenLocal = whenLocal };
        var success = await SendWithRetryAsync(() => SendTextMessageAsync(chatId, BuildWebPortBlockedText(payload)));
        if (!success)
        {
            PendingNotificationRepository.Enqueue("WEB_PORT_BLOCKED", JsonSerializer.Serialize(payload), DateTime.Now);
        }
        return true;
    }

    private static string BuildWebPortBlockedText(WebPortBlockedPayload payload) =>
        ParentalControl.Domain.AdminAccess.AdminAccessTexts.TelegramWebPortBlocked(
            EscapeMarkdown(payload.MachineName), EscapeMarkdown(payload.Owner), payload.WhenLocal);

    private static string BuildDataFolderRelocatedText(DataFolderRelocatedPayload payload) =>
        ParentalControl.Domain.AdminAccess.AdminAccessTexts.TelegramDataFolderRelocated(
            EscapeMarkdown(payload.MachineName), EscapeMarkdown(payload.From), EscapeMarkdown(payload.To), payload.WhenLocal);

    private static string BuildDataFolderQuarantinedText(DataFolderQuarantinedPayload payload) =>
        ParentalControl.Domain.AdminAccess.AdminAccessTexts.TelegramDataFolderQuarantined(
            EscapeMarkdown(payload.MachineName), EscapeMarkdown(payload.MovedTo), payload.WhenLocal);

    private static string BuildAdminLoginBlockedText(AdminLoginBlockedPayload payload) =>
        ParentalControl.Domain.AdminAccess.AdminAccessTexts.TelegramLoginBlocked(
            EscapeMarkdown(payload.MachineName),
            EscapeMarkdown(ParentalControl.Domain.AdminAccess.AdminAccessTexts.SourceName(payload.Source)),
            payload.AllSources ? ParentalControl.Domain.AdminAccess.LoginLimitScope.AllSources : ParentalControl.Domain.AdminAccess.LoginLimitScope.Source,
            payload.BlockedUntilLocal);

    private static string BuildAdminSetupNeededText(AdminSetupNeededPayload payload) =>
        ParentalControl.Domain.AdminAccess.AdminAccessTexts.TelegramSetupNeeded(EscapeMarkdown(payload.MachineName));

    public async Task<bool> SendPromptResponseAlertAsync(SessionPrompt prompt, int? sessionId = null)
    {
        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return false;

        var isYes = string.Equals(prompt.Response, "YES", StringComparison.OrdinalIgnoreCase);
        var isTimeout = string.Equals(prompt.Response, "TIMEOUT", StringComparison.OrdinalIgnoreCase);
        var text = ParentTelegramTexts.PromptAnswer(prompt.Username, prompt.Message, prompt.Response, prompt.ResponseReason,
            prompt.TurnaroundSeconds, prompt.Urgency == "URGENT");

        var rows = new List<object[]>();
        var targetSid = sessionId ?? 0;

        if (!isYes && !isTimeout)
        {
            rows.Add(new object[]
            {
                new { text = "➕ 15 Minuten", callback_data = $"prompt_act:grant:15:{prompt.Username}" },
                new { text = "➕ 30 Minuten", callback_data = $"prompt_act:grant:30:{prompt.Username}" }
            });
        }

        rows.Add(new object[]
        {
            new { text = "🔒 PC jetzt sperren", callback_data = $"prompt_act:lock:{targetSid}" },
            new { text = "👌 Schließen", callback_data = $"prompt_act:dismiss:{prompt.Id}" }
        });

        var keyboard = new { inline_keyboard = rows.ToArray() };
        return await SendWithRetryAsync(() => SendTextMessageWithKeyboardAsync(chatId, text, keyboard));
    }

    public async Task<int> ProcessPendingQueueAsync()
    {
        // Server Mode: the sync worker sends the queue to the server (server-telegram, design D6).
        if (InServerMode) return 0;

        var token = SettingsRepository.Get(SettingsRepository.KeyTelegramBotToken);
        var chatId = SettingsRepository.Get(SettingsRepository.KeyTelegramChatId);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(chatId)) return 0;

        if (!await CheckConnectivityAsync()) return 0;

        var pending = PendingNotificationRepository.GetPending(10);
        if (pending.Count == 0) return 0;

        var processed = 0;
        foreach (var item in pending)
        {
            if (item.RetryCount >= 20)
            {
                PendingNotificationRepository.Delete(item.Id);
                continue;
            }

            try
            {
                bool sent = false;

                if (item.NotificationType == "USER_SIGN_IN")
                {
                    var payload = JsonSerializer.Deserialize<SignInNotificationPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        var text = BuildSignInNotificationText(payload.Username, payload.MachineName, item.EventTime, payload.RemainingMinutes, payload.Start, payload.End);
                        sent = await SendTextMessageAsync(chatId, text);
                    }
                }
                else if (item.NotificationType == "USER_SIGN_OUT")
                {
                    var payload = JsonSerializer.Deserialize<SignOutNotificationPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        var text = BuildSignOutNotificationText(payload.Username, payload.MachineName, item.EventTime, payload.MinutesUsedToday);
                        sent = await SendTextMessageAsync(chatId, text);
                    }
                }
                else if (item.NotificationType == "ADMIN_SIGN_IN")
                {
                    var payload = JsonSerializer.Deserialize<AdminSignInPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        var (text, keyboard) = BuildAdminSignInAlert(payload.SessionId, payload.Username, payload.MachineName, item.EventTime);
                        sent = await SendTextMessageWithKeyboardAsync(chatId, text, keyboard);
                    }
                }

                else if (item.NotificationType == "ADMIN_LOGIN_BLOCKED")
                {
                    var payload = JsonSerializer.Deserialize<AdminLoginBlockedPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        sent = await SendTextMessageAsync(chatId, BuildAdminLoginBlockedText(payload));
                    }
                }
                else if (item.NotificationType == "DATA_FOLDER_RELOCATED")
                {
                    var payload = JsonSerializer.Deserialize<DataFolderRelocatedPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        sent = await SendTextMessageAsync(chatId, BuildDataFolderRelocatedText(payload));
                    }
                }
                else if (item.NotificationType == "WEB_PORT_BLOCKED")
                {
                    var payload = JsonSerializer.Deserialize<WebPortBlockedPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        sent = await SendTextMessageAsync(chatId, BuildWebPortBlockedText(payload));
                    }
                }
                else if (item.NotificationType == "DATA_FOLDER_QUARANTINED")
                {
                    var payload = JsonSerializer.Deserialize<DataFolderQuarantinedPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        sent = await SendTextMessageAsync(chatId, BuildDataFolderQuarantinedText(payload));
                    }
                }
                else if (item.NotificationType == "ADMIN_SETUP_NEEDED")
                {
                    var payload = JsonSerializer.Deserialize<AdminSetupNeededPayload>(item.PayloadJson);
                    if (payload != null)
                    {
                        sent = await SendTextMessageAsync(chatId, BuildAdminSetupNeededText(payload));
                    }
                }

                if (sent)
                {
                    PendingNotificationRepository.Delete(item.Id);
                    processed++;
                }
                else
                {
                    PendingNotificationRepository.IncrementRetry(item.Id);
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Failed to send queued Telegram notification #{Id}", item.Id);
                PendingNotificationRepository.IncrementRetry(item.Id);
            }
        }
        return processed;
    }


    private static async Task EditMessageTextAndKeyboardAsync(string botToken, string chatId, long messageId, string text, object inlineKeyboard)
    {
        try
        {
            var url = $"https://api.telegram.org/bot{botToken}/editMessageText";
            var payload = new
            {
                chat_id = chatId,
                message_id = messageId,
                text = text,
                parse_mode = "Markdown",
                reply_markup = inlineKeyboard
            };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            await HttpClient.PostAsync(url, content);
        }
        catch { }
    }

    /// <summary>The fixed session texts for the child in the current Language Preset.</summary>
    private static TextSet ChildTexts() => SessionTexts.For(SettingsRepository.GetLanguagePreset());

    /// <summary>The German name of a weekday for the parent.</summary>
    private static string GermanDay(DayOfWeek day) => SessionTexts.DayName(SessionTexts.For(LanguagePreset.De), day);

    /// <summary>The German word for a stored status of a Grace Request.</summary>
    private static string StatusText(string status) => status switch
    {
        "APPROVED" => "erlaubt",
        "DECLINED" => "abgelehnt",
        _ => status,
    };

    /// <summary>The caption of a screen capture for Telegram. The user name is optional.</summary>
    public static string ScreenCaptureCaption(string? username, ScreenCaptureRecord record) =>
        $"📸 *Screenshot des Desktops*{(string.IsNullOrEmpty(username) ? "" : $" ({EscapeMarkdown(username)})")}\n"
        + $"⏰ Zeit: `{record.Timestamp:dd.MM.yyyy HH:mm:ss}`\n"
        + $"📏 Auflösung: {record.Width}x{record.Height}\n"
        + $"🏷️ Auslöser: {record.TriggerType}";

    private static string EscapeMarkdown(string text) => ParentTelegramTexts.Escape(text);

    /// <summary>Removes the Markdown escapes of <see cref="ParentTelegramTexts.Escape"/> for a text that goes to the server.</summary>
    public static string UnescapeMarkdown(string text) =>
        text.Replace("\\_", "_").Replace("\\*", "*").Replace("\\[", "[").Replace("\\`", "`");
}
