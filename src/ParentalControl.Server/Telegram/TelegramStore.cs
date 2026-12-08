using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ParentalControl.Server.Data;

namespace ParentalControl.Server.Telegram;

/// <summary>The row of <c>telegram_bot</c>. <see cref="Token"/> is the secret: never put it into a response or a log.</summary>
public sealed record TelegramBotRow(
    string? Token,
    long? BotId,
    string? BotUsername,
    long? ChatId,
    string? ChatTitle,
    DateTimeOffset? ChatBoundUtc,
    long UpdateOffset,
    DateTimeOffset? LastOkUtc,
    string? LastError,
    DateTimeOffset? LastErrorUtc,
    DateTimeOffset? RetryAfterUtc)
{
    public bool HasToken => !string.IsNullOrEmpty(Token);
    public bool IsReady => HasToken && ChatId is not null;
}

/// <summary>A row of <c>telegram_tickets</c>: the server side of a button (design D5).</summary>
public sealed record TicketRow(long TicketId, string? DeviceId, string? Sid, string Kind, string? RefId, IReadOnlyList<string> Options,
    string State, long? ChatId, long? ChatMessageId, string? CardText, string? CommandId, DateTimeOffset? ReasonUntilUtc, DateTimeOffset CreatedUtc,
    DateTimeOffset ExpiresUtc, string? Result);

/// <summary>An open bot offer of a device (design D11). <see cref="Token"/> is a secret.</summary>
public sealed record BotOfferRow(string DeviceId, string Token, long BotId, string BotUsername, DateTimeOffset OfferedUtc, DateTimeOffset ExpiresUtc);

/// <summary>The tables of the bot: the token and the Parent Chat, the binding codes, the offers and the tickets.</summary>
public static class TelegramStore
{
    public const string TicketGrace = "grace";
    public const string TicketBreak = "break";
    public const string TicketAdminVerify = "admin_verify";
    public const string TicketDevicePick = "device_pick";

    /// <summary>
    /// The end button of a Category Break notice (category-breaks, design D9). ref_id is
    /// <see cref="DeviceActions.CategoryBreakRef"/>: the category, the start and the end; no value of it goes into the
    /// callback data.
    /// </summary>
    public const string TicketCategoryBreak = "category_break";

    /// <summary>The buttons of one user of <c>/heute</c> (bedtime-extension, design D10). ref_id is the SID of the user.</summary>
    public const string TicketToday = "today";

    /// <summary>
    /// One state of a message of the Parent Menu (telegram-menu, design D3). ref_id is the JSON state of
    /// <see cref="MenuAnswers"/>; options are the codes of its buttons. Each render makes a new ticket.
    /// </summary>
    public const string TicketMenu = "menu";

    /// <summary>A menu ticket is valid this long (telegram-menu, spec "Old menus expire").</summary>
    public static readonly TimeSpan MenuLifetime = TimeSpan.FromHours(1);

    public const string StateOpen = "open";
    public const string StateAwaitingReason = "awaiting_reason";
    public const string StateAwaitingCommand = "awaiting_command";
    public const string StateDone = "done";
    public const string StateExpired = "expired";

    /// <summary>A ticket is valid this long (design D5).</summary>
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromDays(7);

    // ── The bot ──

    public static TelegramBotRow Bot(DbSession db) => db.QuerySingle(
        """
        SELECT bot_token, bot_id, bot_username, chat_id, chat_title, chat_bound_at_utc, update_offset, last_ok_at_utc, last_error,
            last_error_at_utc, retry_after_utc FROM telegram_bot WHERE id = 1
        """,
        r => new TelegramBotRow(
            r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetString(2),
            r.IsDBNull(3) ? null : r.GetInt64(3), r.IsDBNull(4) ? null : r.GetString(4), Time(r, 5), r.GetInt64(6), Time(r, 7),
            r.IsDBNull(8) ? null : r.GetString(8), Time(r, 9), Time(r, 10)))!;

    /// <summary>Saves a new token. A token of another bot ends the chat binding and starts the offset at 0.</summary>
    public static void SetToken(DbSession db, string token, long botId, string botUsername)
    {
        var current = Bot(db);
        var sameBot = current.BotId == botId;
        db.Execute(
            """
            UPDATE telegram_bot SET bot_token = $token, bot_id = $botId, bot_username = $name, last_error = NULL, last_error_at_utc = NULL,
                retry_after_utc = NULL,
                chat_id = CASE WHEN $same THEN chat_id ELSE NULL END,
                chat_title = CASE WHEN $same THEN chat_title ELSE NULL END,
                chat_bound_at_utc = CASE WHEN $same THEN chat_bound_at_utc ELSE NULL END,
                update_offset = CASE WHEN $same THEN update_offset ELSE 0 END
            WHERE id = 1
            """,
            ("$token", token), ("$botId", botId), ("$name", botUsername), ("$same", sameBot ? 1 : 0));
    }

    /// <summary>Removes the token, the chat binding and the offset.</summary>
    public static void ClearToken(DbSession db) => db.Execute(
        """
        UPDATE telegram_bot SET bot_token = NULL, bot_id = NULL, bot_username = NULL, chat_id = NULL, chat_title = NULL,
            chat_bound_at_utc = NULL, update_offset = 0, last_error = NULL, last_error_at_utc = NULL, retry_after_utc = NULL WHERE id = 1
        """);

    public static void BindChat(DbSession db, long chatId, string title, DateTimeOffset nowUtc) => db.Execute(
        "UPDATE telegram_bot SET chat_id = $chat, chat_title = $title, chat_bound_at_utc = $now WHERE id = 1",
        ("$chat", chatId), ("$title", title), ("$now", DbSession.Time(nowUtc)));

    public static void UnbindChat(DbSession db) =>
        db.Execute("UPDATE telegram_bot SET chat_id = NULL, chat_title = NULL, chat_bound_at_utc = NULL WHERE id = 1");

    public static void SetOffset(DbSession db, long offset) =>
        db.Execute("UPDATE telegram_bot SET update_offset = MAX(update_offset, $offset) WHERE id = 1", ("$offset", offset));

    public static void RecordOk(DbSession db, DateTimeOffset nowUtc) => db.Execute(
        "UPDATE telegram_bot SET last_ok_at_utc = $now, last_error = NULL, last_error_at_utc = NULL, retry_after_utc = NULL WHERE id = 1",
        ("$now", DbSession.Time(nowUtc)));

    /// <summary>Clears the last error only if it is <paramref name="code"/>.</summary>
    public static void ClearError(DbSession db, string code) => db.Execute(
        "UPDATE telegram_bot SET last_error = NULL, last_error_at_utc = NULL WHERE id = 1 AND last_error = $code", ("$code", code));

    /// <param name="error">A code of <see cref="TelegramErrors"/>, never a text with the token.</param>
    public static void RecordError(DbSession db, string error, DateTimeOffset nowUtc, DateTimeOffset? retryAfterUtc) => db.Execute(
        "UPDATE telegram_bot SET last_error = $error, last_error_at_utc = $now, retry_after_utc = $retry WHERE id = 1",
        ("$error", error), ("$now", DbSession.Time(nowUtc)), ("$retry", retryAfterUtc is { } r ? DbSession.Time(r) : null));

    // ── Chat Binding Codes (design D3) ──

    public static byte[] HashCode(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant()));

    public static void InsertCode(DbSession db, string code, DateTimeOffset nowUtc, DateTimeOffset expiresUtc) => db.Execute(
        "INSERT INTO telegram_binding_codes (code_hash, created_at_utc, expires_at_utc) VALUES ($hash, $now, $exp)",
        ("$hash", HashCode(code)), ("$now", DbSession.Time(nowUtc)), ("$exp", DbSession.Time(expiresUtc)));

    /// <summary>True if the code is known and not expired. It does not use the code.</summary>
    public static bool IsValidCode(DbSession db, string code, DateTimeOffset nowUtc) => (db.ScalarLong(
        "SELECT COUNT(*) FROM telegram_binding_codes WHERE code_hash = $hash AND expires_at_utc > $now",
        ("$hash", HashCode(code)), ("$now", DbSession.Time(nowUtc))) ?? 0) > 0;

    public static void DeleteCode(DbSession db, string code) =>
        db.Execute("DELETE FROM telegram_binding_codes WHERE code_hash = $hash", ("$hash", HashCode(code)));

    public static void RecordWrongCode(DbSession db, DateTimeOffset nowUtc) =>
        db.Execute("INSERT INTO telegram_binding_failures (at_utc) VALUES ($now)", ("$now", DbSession.Time(nowUtc)));

    public static int WrongCodesSince(DbSession db, DateTimeOffset sinceUtc) => (int)(db.ScalarLong(
        "SELECT COUNT(*) FROM telegram_binding_failures WHERE at_utc > $since", ("$since", DbSession.Time(sinceUtc))) ?? 0);

    // ── Offers (design D11) ──

    public static BotOfferRow? OpenOffer(DbSession db, DateTimeOffset nowUtc) => db.QuerySingle(
        """
        SELECT device_id, bot_token, bot_id, bot_username, offered_at_utc, expires_at_utc FROM telegram_bot_offers
        WHERE expires_at_utc > $now ORDER BY offered_at_utc LIMIT 1
        """,
        r => new BotOfferRow(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3), DbSession.ParseTime(r.GetString(4)),
            DbSession.ParseTime(r.GetString(5))),
        ("$now", DbSession.Time(nowUtc)));

    public static void InsertOffer(DbSession db, string deviceId, string token, long botId, string botUsername, DateTimeOffset nowUtc,
        DateTimeOffset expiresUtc) => db.Execute(
        """
        INSERT INTO telegram_bot_offers (device_id, bot_token, bot_id, bot_username, offered_at_utc, expires_at_utc)
        VALUES ($device, $token, $botId, $name, $now, $exp)
        ON CONFLICT (device_id) DO UPDATE SET bot_token = excluded.bot_token, bot_id = excluded.bot_id, bot_username = excluded.bot_username,
            offered_at_utc = excluded.offered_at_utc, expires_at_utc = excluded.expires_at_utc
        """,
        ("$device", deviceId), ("$token", token), ("$botId", botId), ("$name", botUsername), ("$now", DbSession.Time(nowUtc)),
        ("$exp", DbSession.Time(expiresUtc)));

    public static void DeleteOffers(DbSession db) => db.Execute("DELETE FROM telegram_bot_offers");

    // ── Tickets (design D5) ──

    public static long InsertTicket(DbSession db, string kind, string? deviceId, string? sid, string? refId, IEnumerable<string> options,
        DateTimeOffset nowUtc, DateTimeOffset? expiresUtc = null)
    {
        db.Execute(
            """
            INSERT INTO telegram_tickets (device_id, sid, kind, ref_id, options, state, created_at_utc, expires_at_utc)
            VALUES ($device, $sid, $kind, $ref, $options, 'open', $now, $exp)
            """,
            ("$device", deviceId), ("$sid", sid), ("$kind", kind), ("$ref", refId), ("$options", JsonSerializer.Serialize(options.ToArray())),
            ("$now", DbSession.Time(nowUtc)), ("$exp", DbSession.Time(expiresUtc ?? nowUtc + TicketLifetime)));
        return db.ScalarLong("SELECT last_insert_rowid()")!.Value;
    }

    private const string TicketColumns =
        "ticket_id, device_id, sid, kind, ref_id, options, state, chat_id, chat_message_id, card_text, command_id, reason_until_utc, created_at_utc, expires_at_utc, result";

    public static TicketRow? Ticket(DbSession db, long ticketId) =>
        db.QuerySingle($"SELECT {TicketColumns} FROM telegram_tickets WHERE ticket_id = $id", MapTicket, ("$id", ticketId));

    public static TicketRow? TicketForGrace(DbSession db, long graceRequestId) => db.QuerySingle(
        $"SELECT {TicketColumns} FROM telegram_tickets WHERE kind = 'grace' AND ref_id = $ref ORDER BY ticket_id DESC LIMIT 1",
        MapTicket, ("$ref", graceRequestId.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>The ticket that waits for a custom decline reason now, or null.</summary>
    public static TicketRow? AwaitingReason(DbSession db, DateTimeOffset nowUtc) => db.QuerySingle(
        $"SELECT {TicketColumns} FROM telegram_tickets WHERE state = 'awaiting_reason' AND reason_until_utc > $now ORDER BY reason_until_utc DESC LIMIT 1",
        MapTicket, ("$now", DbSession.Time(nowUtc)));

    public static List<TicketRow> AwaitingCommand(DbSession db) =>
        db.Query($"SELECT {TicketColumns} FROM telegram_tickets WHERE state = 'awaiting_command' ORDER BY ticket_id", MapTicket);

    public static void SetTicketState(DbSession db, long ticketId, string state, string? result = null) => db.Execute(
        "UPDATE telegram_tickets SET state = $state, result = IFNULL($result, result) WHERE ticket_id = $id",
        ("$state", state), ("$result", result), ("$id", ticketId));

    /// <param name="cardText">The HTML of the card, or null to keep the stored one.</param>
    public static void SetTicketMessage(DbSession db, long ticketId, long chatId, long messageId, string? cardText = null) => db.Execute(
        "UPDATE telegram_tickets SET chat_id = $chat, chat_message_id = $msg, card_text = IFNULL($text, card_text) WHERE ticket_id = $id",
        ("$chat", chatId), ("$msg", messageId), ("$text", cardText), ("$id", ticketId));

    public static void SetTicketCommand(DbSession db, long ticketId, string commandId) => db.Execute(
        "UPDATE telegram_tickets SET state = 'awaiting_command', command_id = $cmd WHERE ticket_id = $id",
        ("$cmd", commandId), ("$id", ticketId));

    /// <summary>Sets the ticket to wait for a reason; each other ticket that waits for one goes back to open.</summary>
    public static void AwaitReason(DbSession db, long ticketId, DateTimeOffset untilUtc)
    {
        db.Execute("UPDATE telegram_tickets SET state = 'open', reason_until_utc = NULL WHERE state = 'awaiting_reason'");
        db.Execute("UPDATE telegram_tickets SET state = 'awaiting_reason', reason_until_utc = $until WHERE ticket_id = $id",
            ("$until", DbSession.Time(untilUtc)), ("$id", ticketId));
    }

    private static TicketRow MapTicket(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), JsonSerializer.Deserialize<string[]>(r.GetString(5)) ?? [], r.GetString(6),
        r.IsDBNull(7) ? null : r.GetInt64(7), r.IsDBNull(8) ? null : r.GetInt64(8), r.IsDBNull(9) ? null : r.GetString(9),
        r.IsDBNull(10) ? null : r.GetString(10), Time(r, 11), DbSession.ParseTime(r.GetString(12)), DbSession.ParseTime(r.GetString(13)),
        r.IsDBNull(14) ? null : r.GetString(14));

    private static DateTimeOffset? Time(Microsoft.Data.Sqlite.SqliteDataReader r, int i) => r.IsDBNull(i) ? null : DbSession.ParseTime(r.GetString(i));
}

/// <summary>The codes of <c>telegram_bot.last_error</c>; the web admin shows their German texts.</summary>
public static class TelegramErrors
{
    public const string Conflict = "conflict";
    public const string Unauthorized = "unauthorized";
    public const string Network = "network";
    public const string Busy = "busy";

    /// <summary>The Parent Chat blocked the bot (403). The poller keeps running, so a new binding works.</summary>
    public const string ChatUnreachable = "chat_unreachable";
}
