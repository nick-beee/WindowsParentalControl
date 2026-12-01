# Design

## Context

See proposal.md for the motivation. The current state that shapes the design:

- `TelegramBotService` (`src/ParentalControl.Core/Services`) runs in the service. `TelegramWorker` long-polls `getUpdates` with the token and the chat id from `app_settings` and keeps the offset in memory. It accepts updates only from the configured chat id. Its callback data has the forms `approve:<requestId>:<min>`, `app_exc`, `app_perm`, `dec_menu`, `dec_preset`, `dec_custom`, `admin_verify:self|lock:<sessionId>`, `prompt_act:…`, `ask_pick_user:…` and the Break callback of `BreakCallback.Format(userId, startUtc)`. The custom decline reason and the `/ask` text wait in memory.
- The service sends to the parent through two paths. The Offline Notification Queue (`pending_telegram_queue`) holds typed payloads (`USER_SIGN_IN`, `USER_SIGN_OUT`, `ADMIN_SIGN_IN`, `ADMIN_LOGIN_BLOCKED`, `DATA_FOLDER_RELOCATED`, `DATA_FOLDER_QUARANTINED`, `WEB_PORT_BLOCKED`, `ADMIN_SETUP_NEEDED`) and drains every 15 seconds. `ParentAlertOutbox` holds plain German texts in memory only, because the Storage Lockdown must not need a database write (harden-clock-and-disk D8). Some notices go straight to Telegram: the Grace Request card, the Break start notice, the prompt answer.
- The request page (`POST /api/request` in `WebServerHost`) saves the Grace Request, checks the internet with `TelegramBotService.CheckConnectivityAsync`, and calls `SendGraceRequestAlertAsync` without a retry.
- `central-policy-server` gave the server: signed device requests (Device Key), the long poll `GET /api/device/poll` that carries a signed revision and signed Server Commands, Bonus Grants in revisions, `POST /api/device/edits` for the Telegram schedule approvals, and the `commands` table with `CHECK (kind IN ('lock', 'sign_out', 'end_break'))`. The policy settings already carry `telegram_notify_sign_in`, `telegram_notify_sign_out`, `telegram_notify_admin_logon` and `notify_blocked_telegram`.
- `remove-indonesian-texts` made all Telegram texts German and the Language Presets "de" and "en". Its code is merged (PR #99); the change is not archived yet.

Decisions marked "decided by the orchestrator" were taken under the user's delegation (memory `autonomous-orchestration`). The user approves this proposal before any build.

## Goals / Non-Goals

**Goals:**
- One bot token, one poller, one Parent Chat for all paired PCs.
- In Server Mode no data path from the PC to Telegram and no Telegram path to the PC except through signed server documents.
- The same parent experience as the PC bot for alerts, Grace Requests and Breaks, with the device name.
- The hard rule and fail closed stay as in `central-policy-server`.

**Non-Goals:**
- The live functions (`/capture`, `/ask`, a live session list). They come with `server-live-actions`.
- Group chats, more than one Parent Chat, other messengers.
- A Telegram webhook.

## Decisions

### D1. The bot runs only on the server in Server Mode, from the same release

Decided by the orchestrator under the user's delegation. `TelegramWorker` checks the mode at each loop (the service reads `server_link` every 30 seconds already) and does not call `getUpdates`, `sendMessage` or any other Bot API method while `server_link` has its row. The check is unconditional: it does not depend on whether the server has a bot. So a PC in Server Mode can never be the second poller of a token.

Alternatives: (a) the PC stops only when the server reports a bot: a race at the switch and two pollers if the report is wrong. (b) Keep the PC bot and relay through it: two bots for the parent and the 409 problem of ADR 0015 stays.

### D2. The bot token on the server

Decided by the orchestrator under the user's delegation.

- **Storage.** The token is in `server.db` (table `telegram_bot`, below), in the private volume `/data`, as the Server Signing Key. No extra encryption: a key for it would be in the same volume. A backup of `/data` needs protection already (ADR 0015).
- **Write-only.** `PUT /api/admin/telegram/token` takes the token, calls `getMe`, and saves the token with `bot_id` and `bot_username` only if `getMe` answers `ok`. `GET /api/admin/telegram` returns `configured`, `botUsername`, `chatBound`, `chatTitle`, `lastError`, `lastErrorAt`, `lastOkAt`, `pendingOffer`. No route returns the token. `DELETE /api/admin/telegram/token` removes the token and the chat binding.
- **No log.** The Bot API URL contains the token (`/bot<token>/<method>`). The server sets the log level of the categories `System.Net.Http.HttpClient` and `Microsoft.Extensions.Http` to Warning, the Telegram client never logs a URL, and each exception message from the client goes through `TelegramRedaction.Redact`, which replaces the token with `<token>`. A server test captures the logs of a run against a fake Bot API and asserts that the token is not in them. The audit log records "Telegram-Bot gesetzt" with the bot name only.
- **Not in a document.** The token is never in a Policy Revision, a Server Command, a Request Decision or a usage summary. `PolicySettings.AllowedKeys` does not get a Telegram key.
- **Base URL.** `PCS_TELEGRAM_API_BASE` (default `https://api.telegram.org`) lets the tests use a fake Bot API, so no real token goes into CI.

### D3. The Parent Chat and the Chat Binding Code

Decided by the orchestrator under the user's delegation.

- The web admin makes a Chat Binding Code: 8 characters of Crockford base32, one use, 10 minutes. The server keeps only its SHA-256. The card shows `/start <code>` and the deep link `https://t.me/<botUsername>?start=<code>`.
- The poller binds the chat of a message `/start <code>` only if the chat type is `private` and the code is valid. Then it deletes the code, saves `chat_id`, `chat_title` (the first name of the sender, untrusted) and `chat_bound_at`, answers "Dieser Chat ist jetzt mit dem Parental-Control-Server verbunden.", and writes an audit entry. A new binding replaces the old chat; the old chat gets "Dieser Chat ist nicht mehr verbunden.".
- At most 20 wrong codes in one hour from all chats; then the poller ignores each `/start <code>` until the hour ends.
- One Parent Chat only, private only. The PC accepts a group today, but a group can contain the child. A parent with two adults binds one of them. Alternative: a list of chats; more state, and no user asked for it.
- The binding is never a typed chat id and never the chat id of a PC (D11), because a chat id proves nothing about who reads it.

### D4. The poller

- `TelegramPoller` is a hosted service. It calls `getUpdates?offset=<update_offset+1>&timeout=50&allowed_updates=["message","callback_query"]` while a token is set. After each update it saves `update_offset` in the same transaction as the state change of that update, so a restart handles no update two times (spec "One poller for the token").
- 409 (another `getUpdates` or a webhook): the poller writes `last_error = "conflict"`, the card shows "Ein anderes Programm fragt diesen Bot ab (Telegram 409). Ein PC im Local Mode oder ein zweiter Server nutzt vermutlich denselben Token.", and the poller waits 60 seconds, then doubles the delay up to 10 minutes. It never calls `deleteWebhook` or tries to take the token over.
- 401: the poller stops, writes `last_error = "unauthorized"`, and waits for a new token.
- Network errors: a delay of 5 seconds up to 5 minutes.
- No webhook: the server is reachable on the LAN or over Tailscale only, and a webhook needs a public HTTPS address.

### D5. Callback data: tickets on the server

Telegram limits `callback_data` to 64 bytes. Each button that the server sends has the data `t:<ticketId>:<option>`, where `ticketId` is the integer key of `telegram_tickets` and `option` is a small integer. The ticket holds the device, the SID, the kind (`grace`, `break`, `admin_verify`, `device_pick`), the id of the referenced item and the allowed options. No value from a device is in the callback data.

The poller handles a tap in one transaction: it checks the chat (D3), loads the ticket, checks its state (`open`) and its expiry, applies the action, and sets the state. A second tap gets "Die Anfrage ist schon beantwortet." or "Dieser Knopf ist abgelaufen.". Tickets expire after 7 days; a Grace Request ticket ends with the request (D8).

The custom decline reason (`dec_custom`) is a ticket state `awaiting_reason` with an expiry of 3 minutes, as on the PC. The next text message from the Parent Chat within that time is the reason. It is saved in the ticket, not in memory, so a restart keeps it.

### D6. Parent Alerts from the PC

Decided by the orchestrator under the user's delegation.

- **Route.** `POST /api/device/alerts` (signed) takes a list of at most 20 alerts: `{ alertId, kind, eventTime, payload }`. `alertId` is 128 random bits from the PC. The server keeps `(device_id, alert_id)` unique and answers with the accepted ids; a known id is accepted again without a second send.
- **Kinds.** Typed: `user_sign_in`, `user_sign_out`, `admin_sign_in` (with the session id and SID, gets the buttons of D9), `admin_login_blocked`, `admin_setup_needed`, `data_folder_quarantined`, `data_folder_relocated`, `web_port_blocked`, `break_started` (SID, start and planned end, gets the end button of D9), `blocked_start` (exe name and path, for `notify_blocked_telegram`). One untyped kind: `text`, a German text that the PC made (the alerts of `ParentAlertOutbox` and the other direct `SendTextMessageAsync` alerts of the service), at most 2000 characters.
- **Rendering.** The server renders the typed kinds with the German templates. These move from `TelegramBotService` to `ParentalControl.Domain.Messages.ParentTelegramTexts`, so the PC (Local Mode) and the server use the same words. The server sends with `parse_mode: HTML` and escapes each value from the device with `ParentTelegramTexts.Html` (`&`, `<`, `>`). A `text` alert is escaped as a whole: it has no markup. The first line of each message is `🖥 <device name>`.
- **Event time.** The PC sends the event time as it records it today. If the send is more than 60 seconds after the event time, the message shows both times (ADR 0008). The time is display data only; no rule depends on it.
- **Filters.** The PC applies the toggles of the policy (`telegram_notify_*`, `notify_blocked_telegram`) before it queues an alert, as today. The server does not filter again: one place decides.
- **PC queues.** In Server Mode the durable kinds go into `pending_telegram_queue` with a new `alert_id` column. `ServerSyncWorker` drains it to the server; the rows drop after 7 days, not after 20 tries, because the server can be down for hours. `ParentAlertOutbox` keeps its memory queue and sends to the server instead of Telegram in Server Mode (no database write, as before). The Break start and `blocked_start` go through the database queue. The Grace Request has its own route and retry (D7).
- **Cap.** The server accepts at most 60 alerts per device and hour. It drops the rest and sends one German notice per device and hour: "Zu viele Meldungen von <PC>. Weitere Meldungen in dieser Stunde werden verworfen.".
- **Waiting.** Without a token, without a Parent Chat, or with Telegram down, the alerts wait in `parent_alerts` and go in the order of their event time. An alert that waited 7 days is deleted with an audit entry.

Alternatives: the PC renders every text and the server only forwards it: less code, but the server then sends device text with markup, and the device name and the buttons need typed data anyway. Only typed kinds: about 15 call sites of free texts in the service would each need a template; the `text` kind keeps them as they are and is safe because the server sends it without markup.

### D7. Grace Requests from the PC

Decided by the orchestrator under the user's delegation.

- The request page keeps its checks (limits, one pending request, the daily count). In Server Mode it replaces the internet check with "a successful server contact in the last 2 minutes" (`server_link.last_contact_utc` in server time), so the child does not wait for an answer that cannot come. Without it, the page answers 503 as today.
- The PC sends `POST /api/device/grace-requests` with `{ localId, sid, kind, minutes, date, targetDate, requestedStart, requestedEnd, reason, createdAt }`. `reason` is the text of the child, at most 500 characters, untrusted. The server keeps `(device_id, local_id)` unique, so a second send is a no-op. The PC marks the row with `grace_requests.server_sent_at_utc` and sends each pending row without it again.
- The server makes the card as the PC bot does today: for an extension the minutes of the request, and 60, 30, 15 if they are lower; for a schedule change "Nur für diesen Tag erlauben" and "Für jede Woche erlauben"; and "Ablehnen". The card contains the reason of the child, escaped. The card has one ticket.
- The usage summary still leaves the reason out. The web admin does not show it; only the card in the private Parent Chat does.

### D8. The answer of the parent and the Request Decision

Decided by the orchestrator under the user's delegation.

- **Approve minutes.** The server adds a Bonus Grant (as the web admin bonus) for the user and the `date` of the request, makes a revision, and makes a Request Decision `approved_minutes` with the minutes and `minRevision` = that revision.
- **Approve a schedule change.** The server writes a schedule exception (`only this day`) or a day schedule (`each week`) with the checks of the old Device Policy Edit: the user is on the device and not removed, the day is not past in the Control Time Zone of the device, minutes 0 to 1440, times "HH:mm". It makes a revision and a Request Decision `approved_exception` or `approved_weekly` with the values and `minRevision`.
- **Decline.** The server makes a Request Decision `declined` with `presetReason` (1 to 4, the same numbers as the PC buttons) or `customReason` (at most 200 characters, from the Parent Chat), or neither.
- **Document.** A `RequestDecisionDocument` `{ decisionId, deviceId, localRequestId, kind, minutes, date, dayOfWeek, start, end, presetReason, customReason, minRevision, notAfter }` signed with the Server Signing Key, as a Server Command. `notAfter` is 7 days after the decision in server time. The poll answer gets a third list, `decisions`, with the open decisions of the device.
- **PC.** `RequestDecisionCheck` (Domain) checks the signature, the Device ID, the shape and `notAfter` against the server time (the same rules as `ServerCommandCheck`). The PC applies a decision after the revision of the same poll answer and only when `applied_revision >= minRevision`; a decision that waits for its revision stays for the next poll. It writes `server_decisions`, resolves the local request only if it is `PENDING` (with the decline reason text: a preset is rendered in the Language Preset of the PC, a custom text is shown as it is), and shows the child message as the PC bot does today, but only if the `date` of the request is today in the Control Time Zone; for a request of an earlier day it only resolves the request. Then it calls `POST /api/device/decisions/{id}/ack`. The server stops delivering an acknowledged decision.
- **Why not a Server Command.** A command expires after 2 minutes so that a lock never fires late. An answer to a request must reach a PC that was offline. **Why not in the revision.** A revision is the policy; a decision is an event for one request and must apply one time.
- This closes the known limit of ADR 0015 "A Bonus Grant of the server does not show the child message" for the approvals from Telegram. A bonus from the server web admin still shows no message.

### D9. Commands, device selection and actions on the PC

Decided by the orchestrator under the user's delegation.

- **Commands.** `/start` and `/help` (German list), `/status`, `/break`, `/capture`, `/ask`. `/capture` and `/ask` answer "Diese Funktion gibt es für einen PC im Server-Modus noch nicht. Sie kommt mit einer späteren Version." (spec "Live functions are not available in Server Mode").
- **Device selection.** If more than one device is not removed, `/status` and `/break` answer with one button per device (ticket kind `device_pick`) and, for `/status`, "Alle". With one device the bot answers at once. A device name is escaped.
- **`/status`.** From the server data: online if the last contact is less than 2 minutes ago, else "zuletzt gesehen <Zeit>"; the applied and the newest revision; for each Restricted User from today's summary the minutes, the limit, the Bonus Minutes; the open Grace Requests of the device.
- **Breaks.** A `break_started` alert writes `break_notices` and the notice gets the button "Pause von <Benutzer> beenden". The button sends `end_break` with the new parameter `breakStartedUtc`. `/break` lists the notices with a planned end in the future. The PC ends the Break only if its start equals `breakStartedUtc` (to the second); else it answers `no_break`. Without the parameter (web admin) `end_break` works as before.
- **Administrator sign-in alert.** The `admin_sign_in` alert gets "✅ Das bin ich" (the card shows the confirmation, nothing goes to the PC) and "🔒 Nicht ich — PC sperren", which sends the new command kind `security_lock` with the SID and the parameter `sessionId`. `security_lock` takes its target from `sessionId`, not from the user rows: an administrator account is often not in `users` or `device_users`, so the SID check of the other kinds does not apply to it. The PC locks the session only if it still exists. The PC runs the code of today's `admin_verify:lock`: `SessionManager.LockSession(sessionId)` and then the active console session if it is another one, and the event `SECURITY_ALERT`. No countdown: a countdown would give an intruder time. The server accepts `security_lock` only from this button, not from the web admin.
- **Results.** The bot edits the card with the result of the command (done, not signed in, no break, failed). If the command expires, it edits the card: "Der PC war nicht erreichbar. Es ist nichts passiert.".
- **Prompt answers** (`prompt_act`) do not exist in Server Mode, because `/ask` is not available there.

### D10. Offline PCs

- A Server Command keeps its expiry of 2 minutes (D9 shows the result).
- A Bonus Grant, a schedule change and a Request Decision wait on the server. A Bonus Grant for a day that is past when the PC comes back has no effect, as before. A Request Decision for a request that is no longer pending on the PC only writes `server_decisions` and is acknowledged.
- The card of an approval for a device without contact in the last 2 minutes adds "Der PC ist gerade offline. Die Änderung gilt, sobald er sich meldet.".
- No alert for a PC that goes offline: a PC is off each night, so such an alert would be noise (out of scope).

### D11. Move the bot of a PC to the server

Decided by the orchestrator under the user's delegation.

- The Admin app shows "Move bot to server" in the Telegram section in Server Mode while `telegram_bot_token` has a value: right after a Pairing and at each later start, so a PC that paired before this release can move its bot too.
- The service sends `POST /api/device/telegram-offer` `{ botToken }`, signed. The server accepts it only if `telegram_bot` has no token and no open offer, and only if `getMe` accepts the token. It saves the offer (`telegram_bot_offers`) with the device and the bot name, 24 hours.
- The server does not use the token until the parent selects "Übernehmen" in the web admin (an Admin Session with TOTP). "Ablehnen" or 24 hours delete it. So a device can never set or replace the bot of the server by itself.
- After a 200 answer the PC deletes `telegram_bot_token` and keeps `telegram_chat_id` (Local Mode can use it after an unpair with a new token). The chat id never goes to the server: the parent binds the chat with a code (D3).
- If the server refuses (it has a bot or an open offer), the Admin app says: "The server already uses its own Telegram bot. This PC does not use its local bot while it is connected to the server." The local token stays unused (D1).
- **Unpair.** The Admin app warns before the unpair: "After the unpair this PC uses its local Telegram bot again. Do not use the bot token of the server, or both get Telegram error 409." If the token moved, the PC has no token and runs no bot until the parent enters one.

Alternatives: (a) the parent copies the token by hand into the web admin: the Admin app would have to show the secret. (b) The PC sends the token at the Pairing in `POST /api/pair`: the parent has not yet confirmed the fingerprint of the Server Signing Key then, and the token would go to an unconfirmed server.

### D12. Texts

- All Telegram texts of the server are German, in `ParentTelegramTexts` (Domain) and `ServerTelegramTexts` (server). The bot has no language choice.
- The child texts that a Request Decision causes are rendered on the PC with `SessionTexts.For(SettingsRepository.GetLanguagePreset())`, presets "de" and "en". The server sends only numbers and the custom text of the parent.
- The source test of `remove-indonesian-texts` covers the new files, because they are below `src/`.
- The Admin app texts are English, as the rest of the Admin app. The web admin card is German (`web/admin/src/i18n/de.ts`).

### D13. Security summary

- Data from a device is untrusted (spec "Data from a device is shown only as text"): escaped, limited in length, never in callback data, never a command. No LLM reads it in this change.
- Data from Telegram: only the Parent Chat (D3) and only the fixed commands and the ticket options (D5). The custom decline reason is the only free text, and it goes to the child as plain text (as today).
- A device can send alerts and requests and offer a token, but it cannot set the bot, bind a chat, approve a request or send a command.
- The server never sends a command to a device because of device data alone. Each command comes from a tap in the Parent Chat or from the web admin.
- The token is never logged or returned (D2).

### D14. Versions and the release

- The server reports its features in the poll answer: a new field `features` with `"telegram"`. A PC that sees no `"telegram"` (an older server) keeps its alerts and requests queued, does not send them, and shows in the Admin app "The server has no Telegram support. Update the server.". The request page answers 503 then. The PC still never polls Telegram in Server Mode (D1).
- A PC built before this change and paired to a new server keeps its own bot. If it uses the token of the server, both get 409, and the card of the server shows it (D4). The release notes say: update the server first, then the PCs, and move the bot with the Admin app.
- Server image `server-v0.2.0` and the next PC release ship together.

## New tables and columns

On the server (`server.db`, schema version 2; the step rebuilds `commands` because SQLite cannot change a `CHECK`):

- `telegram_bot` (at most one row): `id INTEGER PRIMARY KEY CHECK (id = 1)`, `bot_token TEXT NULL`, `bot_id INTEGER NULL`, `bot_username TEXT NULL`, `chat_id INTEGER NULL`, `chat_title TEXT NULL`, `chat_bound_at_utc TEXT NULL`, `update_offset INTEGER NOT NULL DEFAULT 0`, `last_ok_at_utc TEXT NULL`, `last_error TEXT NULL`, `last_error_at_utc TEXT NULL`.
- `telegram_binding_codes`: `code_hash BLOB PRIMARY KEY`, `created_at_utc TEXT`, `expires_at_utc TEXT`.
- `telegram_binding_failures`: `at_utc TEXT` (for the 20 per hour).
- `telegram_bot_offers`: `device_id TEXT PRIMARY KEY REFERENCES devices ON DELETE CASCADE`, `bot_token TEXT`, `bot_username TEXT`, `offered_at_utc TEXT`, `expires_at_utc TEXT`.
- `telegram_tickets`: `ticket_id INTEGER PRIMARY KEY AUTOINCREMENT`, `device_id TEXT NULL`, `sid TEXT NULL`, `kind TEXT CHECK (kind IN ('grace','break','admin_verify','device_pick'))`, `ref_id TEXT NULL`, `options TEXT` (JSON), `state TEXT CHECK (state IN ('open','awaiting_reason','done','expired'))`, `chat_message_id INTEGER NULL`, `created_at_utc TEXT`, `expires_at_utc TEXT`, `result TEXT NULL`.
- `parent_alerts`: `device_id TEXT`, `alert_id TEXT`, `kind TEXT`, `payload TEXT` (JSON), `event_time TEXT`, `received_at_utc TEXT`, `sent_at_utc TEXT NULL`, `attempts INTEGER DEFAULT 0`, `PRIMARY KEY (device_id, alert_id)`.
- `alert_rate`: `device_id TEXT`, `hour_utc TEXT`, `count INTEGER`, `notice_sent INTEGER DEFAULT 0`, `PRIMARY KEY (device_id, hour_utc)`.
- `grace_requests`: `id INTEGER PRIMARY KEY AUTOINCREMENT`, `device_id TEXT REFERENCES devices ON DELETE CASCADE`, `local_id INTEGER`, `sid TEXT`, `kind TEXT CHECK (kind IN ('extension','schedule_change'))`, `minutes INTEGER`, `date TEXT`, `target_date TEXT NULL`, `requested_start TEXT NULL`, `requested_end TEXT NULL`, `reason TEXT`, `created_at TEXT`, `received_at_utc TEXT`, `state TEXT CHECK (state IN ('pending','approved','declined'))`, `decided_at_utc TEXT NULL`, `UNIQUE (device_id, local_id)`.
- `request_decisions`: `decision_id TEXT PRIMARY KEY`, `device_id TEXT REFERENCES devices ON DELETE CASCADE`, `grace_request_id INTEGER REFERENCES grace_requests(id)`, `document BLOB`, `signature BLOB`, `created_at_utc TEXT`, `not_after_utc TEXT`, `acked_at_utc TEXT NULL`.
- `break_notices`: `device_id TEXT`, `sid TEXT`, `started_utc TEXT`, `ends_utc TEXT`, `PRIMARY KEY (device_id, sid, started_utc)`.
- `commands.kind` allows `security_lock` too.

Retention (`RetentionService`): sent alerts after 30 days, unsent alerts after 7 days, tickets 7 days after their expiry, Grace Requests and decisions after 30 days, Break notices after 1 day, binding codes and failures after 1 hour, offers at their expiry.

On the PC (`data.db`):

- `pending_telegram_queue.alert_id TEXT NULL` (new column; a row without it gets an id at its first send).
- `grace_requests.server_sent_at_utc TEXT NULL` (new column).
- `server_decisions`: `decision_id TEXT PRIMARY KEY`, `grace_request_id INTEGER`, `kind TEXT`, `received_at_utc TEXT`, `applied INTEGER`, `ack_sent INTEGER DEFAULT 0`. Deleted 30 days after the receipt by the server time.
- `server_link.server_features TEXT NULL` (new column, from the poll answer).

## WinAPI calls

No new WinAPI call. The change uses these existing calls:

- `WTSDisconnectSession` through `SessionManager.LockSession` and `WTSGetActiveConsoleSessionId` through `SessionManager.GetActiveConsoleSessionId`, for `security_lock` (as today's `admin_verify:lock`).
- `WTSSendMessageW` through `NotificationManager.SendMessage`, for the child message of a Request Decision (as today's bot answers).
- The `end_break` and the CNG calls of the Device Key do not change.

## Risks / Trade-offs

- [`/capture` and `/ask` are gone for a paired PC] → The bot says so; the release notes state it; `server-live-actions` brings them back. The child's PC stays in Local Mode until the user decides (ROADMAP).
- [An old PC on the token of the server] → Both get 409; the server card names the cause; the release notes give the order of the update.
- [A compromised device floods the parent] → 60 alerts per hour per device and one notice.
- [A compromised device offers a bot of an attacker] → The offer needs the confirmation of the parent in the web admin and only while the server has no bot.
- [The token in a backup of `/data`] → The same protection as the Server Signing Key; the parent can revoke the token with BotFather and set a new one.
- [Telegram HTML parse errors from a template bug] → A send that Telegram refuses with 400 is sent again once without `parse_mode`, as plain text, and the error goes to the log without the token.
- [A Request Decision applies before its revision] → `minRevision` makes the PC wait for the revision, so the child never sees "+30" before the minutes count.
- [The server down for days] → The PC keeps its alerts 7 days and its requests until the server confirms them; the limits do not change (fail closed).

## Migration Plan

1. Release the server image `server-v0.2.0`. Its schema step 2 adds the tables. Without a token, the server polls nothing and keeps the alerts.
2. Release the PC version. At its first start in Server Mode the PC stops its bot (D1) and sends its queued alerts to the server.
3. The parent moves the bot in the Admin app (D11) or enters a token in the web admin, and binds the Parent Chat (D3).
4. Rollback of the server: the image `0.1.0` cannot read schema version 2 and stops (the existing check). Keep a copy of `/data` before the update. Rollback of a PC: unpair (ADR 0015).

## Open Questions

None. Each question was decided above by the orchestrator under the user's delegation.

## Notes from the build

Deviations from the decisions above, recorded during `/opsx:apply`:

- **D14, the features.** The server sends its features in the header `X-PC-Server-Features: telegram` on each answer of a device route, also on 204 and on a refusal, and in the field `features` of a poll answer with content. A poll without a new revision ends with 204 and no body, so a PC that has nothing new would never see the field.
- **D5, the callback data.** A button has `t:<ticketId>:<option>` with a short option code (`m30`, `day`, `week`, `dm`, `p1`, `cu`, `end`, `self`, `lock`, or the index of a device) instead of an integer. The server accepts only the options of the ticket (and the decline options of a card that has "Ablehnen"). No value from a device is in the data.
- **New tables and columns.** More columns than listed: `telegram_bot.retry_after_utc`; `telegram_bot_offers.bot_id`; `telegram_tickets.chat_id`, `card_text` (the HTML of a sent card, so the result of a command goes below it), `command_id`, `reason_until_utc`, and the state `awaiting_command`; `parent_alerts.dropped`; `grace_requests.username`, `card_sent_at_utc`, `card_attempts`; `request_decisions.delivered_at_utc` (only an undelivered decision ends a held poll early, as with the Server Commands); `break_notices.username`; and the table `alert_rate` counts per UTC hour.
- **D6, the cap.** The server answers an alert above the cap of 60 per hour as accepted and keeps it as dropped, so the PC does not send it again for 7 days. A known alert id does not count toward the cap. The answer of `POST /api/device/alerts` also lists the refused ids (a bad shape); the PC deletes them too.
- **D6, `admin_sign_in`.** The alert needs the SID of the administrator, because a Server Command needs a SID. The target of `security_lock` stays the session id.
- **D9, the labels.** The buttons of the administrator sign-in alert of the server are "✅ Das bin ich" and "🔒 Nicht ich — PC sperren" (the words of the spec). The PC bot in Local Mode keeps its labels.
- **D8, a past day.** "Für jede Woche erlauben" also refuses a request whose day is past, as "Nur für diesen Tag erlauben".
- **D2, the routes.** `DELETE /api/admin/telegram/chat` unbinds the Parent Chat (for the card of task 7.2). `PUT /api/admin/telegram/token` checks the form of a token (`<digits>:<30 to 64 characters>`) before `getMe`, so a token can never change the path or the host of the Bot API URL. A token of another bot ends the chat binding.
- **Domain records of the Device Policy Edits.** The server removes the route in the server PR. `DevicePolicyEdit` and `DeviceRoutes.Edits` stay in the Domain until the PC PR removes their last caller.
- **D7, the contact of 2 minutes.** The service keeps the time of the last answer 2xx of the server in memory with a monotonic clock (`ServerContact`), not `server_link.last_contact_utc` of the system clock: a clock that the child sets back must not make an old contact look new. A request also needs a server that named the feature `telegram`.
- **D6, the queues of the PC.** A typed alert of Server Mode is a row of `pending_telegram_queue` with the type `server:<kind>` and an alert id. A row of Local Mode from before the Pairing goes to the server with its kind; an old `ADMIN_SIGN_IN` has no SID and is dropped. Each `text` alert waits in memory (not only those of `ParentAlertOutbox`), and the outbox of the sync worker sends every 5 seconds and at once after a new Grace Request. A blocked start goes as the typed `blocked_start`.
- **D1, the guard.** Besides the mode checks in the bot of the PC, each Bot API request of the PC goes through `TelegramServerModeGate`, which sends nothing in Server Mode. The Admin app answers "Test Telegram Alert" and "Detect ID" in Server Mode with the text that the bot runs on the server.
- **D11, the offer.** The elevated Admin app sends the offer itself with a signed device request (as it sends the unpair), not through the service. The Windows check covers `ServerPairing.OfferBotAsync` and its texts; the WPF view model has no test of its own.
- **Domain records of the Device Policy Edits.** The PC PR removes `DevicePolicyEdit`, `DevicePolicyEditResult` and `DeviceRoutes.Edits`, and `ScheduleChangeApproval` writes the schedule in Local Mode only.
- **Review of the PC side.** The PC treats only 400 and 422 as a final refusal of an alert or a request; each other status waits for the next round. A request that can never reach the server is declined on the PC with the default reason (it never gives time), so the child can send a new one. A typed alert whose database write fails waits in memory; the memory queue keeps at most 200 alerts. The Telegram guard and the bot loop read `server_link` fresh, not the copy of up to 30 seconds. The outbox waits 5 minutes while the server has removed the device.
