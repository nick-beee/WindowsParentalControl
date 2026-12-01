# Tasks

## 1. Domain: wire formats, checks and texts

- [ ] 1.1 Add the records of `POST /api/device/alerts` (alert kinds of D6), `POST /api/device/grace-requests`, `POST /api/device/telegram-offer`, the `features` and `decisions` fields of `PollResponse`, and `RequestDecisionDocument` to `ParentalControl.Domain.PolicySync`. Verify with xUnit round-trip tests in `tests/ParentalControl.Domain.Tests` (`dotnet test tests/ParentalControl.Domain.Tests`).
- [ ] 1.2 Add `RequestDecisionCheck` (signature, Device ID, shape, `notAfter` in server time, the 200-character limit of the custom reason) with the rules of `ServerCommandCheck`. Verify with xUnit tests for a valid decision, a bad signature, another device, an expired decision and a bad shape.
- [ ] 1.3 Add the command kind `security_lock` (parameter `sessionId`) and the optional `end_break` parameter `breakStartedUtc` to `ServerCommandDocument`, `ServerCommandParameters` and `ServerCommandCheck`. Verify with xUnit tests that an old `end_break` without the parameter still passes and that `security_lock` without `sessionId` is refused.
- [ ] 1.4 Move the German templates of the typed alerts and of the Grace Request card from `TelegramBotService` to `ParentTelegramTexts`, add the HTML escape `ParentTelegramTexts.Html` and the device header line. Verify with xUnit tests that each value with `<`, `&` and a link is escaped, and that the PC bot in Local Mode keeps its texts (the existing tests stay green).

## 2. Server: storage, token and logs

- [ ] 2.1 Add schema step 2 to `ServerSchema`: the tables of design "New tables and columns" and the rebuild of `commands` with `security_lock`. Verify with a server test that upgrades a version-1 database with commands and keeps them, and that the `0.1.0` check refuses version 2.
- [ ] 2.2 Add the Telegram client with the base URL `PCS_TELEGRAM_API_BASE`, `TelegramRedaction.Redact`, and the log levels of D2. Verify with a server test against a fake Bot API that captures all logs of a run with a 400, a 401, a 409 and a network error, and finds no token in them.
- [ ] 2.3 Add the admin routes `GET /api/admin/telegram`, `PUT /api/admin/telegram/token` (with `getMe`), `DELETE /api/admin/telegram/token` and `POST /api/admin/telegram/test`, with the Admin Session and the Origin check. Verify with server tests that no response contains the token, that a refused token saves nothing, and that a request without a session gets 401.
- [ ] 2.4 Add the retention rules of design "New tables and columns" to `RetentionService`. Verify with a server test that runs the retention with a fixed clock.

## 3. Server: poller and Parent Chat

- [ ] 3.1 Add `TelegramPoller` with the saved offset and the error handling of D4 (409, 401, network). Verify with server tests against the fake Bot API: one update is handled one time across a restart, a 409 sets the German error and waits at least 60 seconds, and nothing calls `deleteWebhook`.
- [ ] 3.2 Add the Chat Binding Code (`POST /api/admin/telegram/binding-code`) and the `/start <code>` binding of D3. Verify with server tests: a private chat binds, a group chat does not, an expired or used code does not, the 21st wrong code in one hour is ignored, and a new binding replaces the old chat and tells it.
- [ ] 3.3 Accept commands, text answers and taps only from the Parent Chat (spec "Only the Parent Chat controls the bot"). Verify with a server test that a tap from another chat gets "Nicht erlaubt." and changes nothing.
- [ ] 3.4 Add `/start`, `/help`, and the answers to `/capture` and `/ask` of D9. Verify with server tests for the German texts and that no device gets a request.

## 4. Server: Parent Alerts

- [ ] 4.1 Add `POST /api/device/alerts` with the signature check, the 20-item limit, the unique `(device_id, alert_id)` and the cap of 60 per device and hour with one notice. Verify with server tests for a second send of an id, the 61st alert, and a removed device.
- [ ] 4.2 Add the sender: the render of each kind with the device header, HTML escape, the event time and the send time after 60 seconds, the wait without a bot or chat, the order by event time, and the plain-text retry after a 400. Verify with server tests against the fake Bot API, also for an exe name with markup and a `text` alert with `<a href>`.

## 5. Server: Grace Requests and Request Decisions

- [ ] 5.1 Add `POST /api/device/grace-requests` and the card with its ticket (D7, D5). Verify with server tests: the buttons for 30 minutes are "+30", "+15" and "Ablehnen"; a second send of the same local id makes no second card; the reason of the child is escaped and cut at 500 characters.
- [ ] 5.2 Add the approval of minutes (Bonus Grant, revision, decision `approved_minutes`) and the approval of a schedule change (exception or day schedule with the checks of the old Device Policy Edit, revision, decision). Verify with server tests for a second tap, a past day, a removed user, and the line for an offline PC.
- [ ] 5.3 Add the decline with the presets 1 to 4, without a reason, and with a custom reason (ticket state `awaiting_reason`, 3 minutes, 200 characters, kept across a restart). Verify with server tests.
- [ ] 5.4 Sign the Request Decisions, deliver them in the poll answer with `features: ["telegram"]`, and add `POST /api/device/decisions/{id}/ack`. Verify with server tests that a decision is delivered until its ack or for 7 days, and only to its device.
- [ ] 5.5 Remove `POST /api/device/edits` and its code. Verify with a server test that the route answers 404.

## 6. Server: commands and Breaks from Telegram

- [ ] 6.1 Add the device selection (`device_pick`) and `/status` from the server data (D9). Verify with server tests for one device (no selection), two devices ("Alle" and one button each), and an offline device (time of the last contact).
- [ ] 6.2 Add `break_notices`, the Break start notice with its end button (`end_break` with `breakStartedUtc`), and `/break`. Verify with server tests that `/break` lists only Breaks with a planned end in the future.
- [ ] 6.3 Add the buttons of the administrator sign-in alert; "Nicht ich — PC sperren" sends `security_lock` with `sessionId`. Accept `security_lock` only from this button, not from the admin routes. Verify with server tests.
- [ ] 6.4 Edit each card with the result of its command, and with "Der PC war nicht erreichbar. Es ist nichts passiert." after the expiry. Verify with server tests with a fixed clock.

## 7. Server: web admin and bot offer

- [ ] 7.1 Add `POST /api/device/telegram-offer` and the admin routes to confirm or reject an offer (D11). Verify with server tests: an offer while the server has a bot or an open offer is refused, the token is not used before the confirmation, and the offer goes after 24 hours.
- [ ] 7.2 Add the German Telegram card to the web admin on the server host (`web/admin`, texts in `src/i18n/de.ts`): token field (write-only), bot name, status and last error, binding code with the deep link, bound chat, unbind, test message, and the open offer. Hide the card on the PC host. Verify with `npm run lint`, `npm run typecheck` and Vitest tests in `web/admin`, also that no raw HTML is set.
- [ ] 7.3 Set `telegramConfigured` of the dashboard parity to true when the server has a token and a Parent Chat. Verify with a server test.

## 8. PC: no bot in Server Mode, alerts through the server

- [ ] 8.1 Stop `TelegramWorker`, `ProcessPendingQueueAsync` and each direct Bot API call while `server_link` has its row (D1). Verify with a Windows test in `tests/ParentalControl.Tests` with a fake Bot API that a PC in Server Mode sends no request to it, and that Local Mode is unchanged.
- [ ] 8.2 Add the column `pending_telegram_queue.alert_id` and the PC table and columns of design "New tables and columns" in `DatabaseManager`. Verify with a Windows test that upgrades an existing `data.db`.
- [ ] 8.3 Route each alert of the service in Server Mode to the server (D6): the database queue for the typed kinds, the Break start and the blocked start (the Grace Request has its own route, task 9.1); `ParentAlertOutbox` in memory for the text alerts. Drain the queue in `ServerSyncWorker` with the 7-day limit. Verify with Windows tests that the Storage Lockdown alert writes no row, and that a sign-in alert waits while the fake server is down and goes after it is back.
- [ ] 8.4 Check `features` in the poll answer and hold the alerts and requests if the server has no `"telegram"` (D14). Verify with a Windows test against a fake server without the feature.
- [ ] 8.5 Manual check on test VM 103 with the server image in the LXC and a test bot: pair VM 103, bind a test chat, sign in as `Kid`. Expected: the sign-in notice with the PC name arrives in the test chat within 30 seconds, and `netstat` and the service log of VM 103 show no connection to `api.telegram.org`.

## 9. PC: Grace Requests and Request Decisions

- [ ] 9.1 In Server Mode, accept a request on the request page only after a server contact in the last 2 minutes, send it with `server_sent_at_utc`, and send it again until the server confirms it (D7). Verify with Windows tests against a fake server.
- [ ] 9.2 Apply Request Decisions (D8): `RequestDecisionCheck`, the wait for `minRevision`, `server_decisions`, the resolve only while pending, the child message in the Language Preset, the ack. Verify with Windows tests for a second delivery, a bad signature, a decision before its revision, and the preset reason in "en".
- [ ] 9.3 Remove the Device Policy Edit path of `ScheduleChangeApproval` (Server Mode); keep the local write in Local Mode. Verify with a Windows test that Local Mode approvals still write the schedule.
- [ ] 9.4 Manual check on VM 103 in the Proxmox console: `Kid` asks for 30 minutes in the Request Window; the parent taps "+30" in the test chat. Expected: the card names the PC, `Kid` sees the bonus message within 60 seconds, the widget shows 30 more minutes, and no program closes.
- [ ] 9.5 Manual check on VM 103: `Kid` asks for a schedule change for tomorrow; the parent taps "Nur für diesen Tag erlauben". Expected: the server web admin shows the exception, `Kid` sees the exception message, and the PC enforces it after the apply.
- [ ] 9.6 Manual check on VM 103: `Kid` sends a request; the parent declines with "Erst Hausaufgaben" while the Language Preset is "en". Expected: `Kid` sees the English text of the reason and the request page shows it as declined.
- [ ] 9.7 Manual check of an offline PC: `Kid` sends a request on VM 103; then disconnect the network adapter of VM 103 in Proxmox; the parent taps "+30". Expected: the card says that the PC is offline; after the reconnect on the same day, `Kid` sees the bonus message and has 30 more minutes; the limits did not change while offline.

## 10. PC: commands from Telegram

- [ ] 10.1 Run `security_lock` with the code of today's `admin_verify:lock` (`SessionManager.LockSession` for the session and the console session, event `SECURITY_ALERT`), and end a Break on `end_break` only if its start equals `breakStartedUtc`. Verify with Windows tests for the result values.
- [ ] 10.2 Manual check on VM 103 in the Proxmox console: sign in with an administrator account at the console; the parent taps "Nicht ich — PC sperren". Expected: the console session locks within 10 seconds with no countdown, no program closes, the card shows that the PC is locked, and the event log has `SECURITY_ALERT`.
- [ ] 10.3 Manual check on VM 103: let a Break of `Kid` start; tap the end button of an earlier Break notice, then of the current one. Expected: the old button answers that the Break already ended and the Break continues; the current button ends the Break and `Kid` can unlock.
- [ ] 10.4 Manual check on VM 103: disconnect the network adapter, then tap "Nicht ich — PC sperren" on a new alert. Expected: after 2 minutes the card says that the PC was not reachable; after the reconnect the PC does not lock.

## 11. Admin app: Telegram in Server Mode and the move of the bot

- [ ] 11.1 Make the Telegram section read-only in Server Mode with the text that the bot runs on the server, keep "Send test message" off there, and add "Move bot to server" while a local token exists (D11). Verify with a Windows test of the view model state in both modes.
- [ ] 11.2 Send the offer through the service with a signed request; delete the local token after 200; show the English texts of D11 for a refusal. Add the unpair warning of D11. Verify with Windows tests against a fake server.
- [ ] 11.3 Manual check on VM 103: set a test bot token in the Admin app in Local Mode, pair with a server without a bot, select "Move bot to server", confirm in the server web admin, bind the chat. Expected: the server card shows the bot, the Admin app has no token, and `/status` in the test chat answers for the PC.
- [ ] 11.4 Manual check on VM 103: unpair after the move. Expected: the Admin app shows the warning before the unpair; after it, the PC sends no request to Telegram until a token is entered.
- [ ] 11.5 Manual check of the 409: give a PC in Local Mode (VM 102, with VM 103 stopped) the token of the server. Expected: the server card shows the German 409 error within 2 minutes, and the server binds no chat and changes no data.

## 12. Documentation and release

- [ ] 12.1 Update `docs/server.md` (Telegram setup, the binding, the move of the bot, `PCS_TELEGRAM_API_BASE`, the 409) and verify that the steps work as written in the VM run of group 8.
- [ ] 12.2 Update `GLOSSARY.md` (Server Mode: Telegram is not local; Device Policy Edit: removed; Server Command: `security_lock`; Bonus Grant: the message after a Request Decision) and `CONTEXT.md` if it names the PC bot in Server Mode. Verify that each term of the specs of this change is defined.
- [ ] 12.3 Set ADR 0016 to Accepted with the PRs and the VM run, update ADR 0015 "Known limits" (the bonus message after a Telegram approval), and update `docs/ROADMAP.md` stage 4 item 3.
- [ ] 12.4 Write the release notes of the server image and of the PC release: update the server first; move the bot; `/capture` and `/ask` are not available in Server Mode; the 409 of an older PC on the same token.
- [ ] 12.5 Write the VM run record in `docs/test-runs/` with the results of the manual checks.

## Workflow follow-up

- Run `/opsx:verify`; for the Windows behaviour the proof is the VM run of groups 8 to 11.
- Archive the change with `/opsx:archive` after `remove-indonesian-texts` is archived, so the two deltas do not conflict.
