# 16. The Telegram Bot Runs on the Policy Server in Server Mode

## Status
Accepted (change `server-telegram`). The orchestrator decided the details under the user's delegation and approved the proposal (PR #111, 2026-12-01). The code is in PR #113 (Domain), #114 (server), #117 (PC and Admin app) and #118 (web admin card and docs). The manual checks with a test bot passed on VM 103 on 2026-12-03 (record `docs/test-runs/2026-12-03-server-telegram-vm103.md`). The design and the deviations of the build ("Notes from the build") are in `openspec/changes/archive/2026-12-03-server-telegram/design.md`.

## Context
ADR 0015 kept the Telegram bot on the PC: in Server Mode each PC polls its own bot, and a Telegram approval of a schedule change goes to the server as a Device Policy Edit. With more than one PC the parent gets messages from more than one bot. Only one process may poll a bot token: a second `getUpdates` gets the error 409, and updates get lost. The server is the place of the policy and is reachable from the phone, so it is the place of the bot. The child can pull the network cable of the PC and can run programs that send data to the service.

## Decision
1. **One bot on the server; no bot on a PC in Server Mode.** The server polls the Bot API with long polling (no webhook, because the server has no public address). A PC in Server Mode never polls Telegram and never sends to it, from the same release, with no condition. A PC in Local Mode keeps its bot.
2. **The token is a write-only secret of the server.** It is in `server.db` in the volume `/data`. No response, log line, audit entry or signed document contains it. The server checks it with `getMe` before it saves it.
3. **One private Parent Chat, bound with a one-time code.** `/start <code>` from a private chat, 10 minutes, one use, 20 wrong codes per hour. No typed chat id, no group chat.
4. **The PC sends typed data; the server writes the text.** Parent Alerts and Grace Requests go to the server in signed device requests with an id for each item. The server renders the German text, names the device, escapes each value from the device, and keeps device data out of the button data (server tickets). A text alert of the service goes as plain text.
5. **The answer of the parent comes back as signed server documents.** Minutes become a Bonus Grant in a Policy Revision. A schedule change becomes policy on the server and a revision. Each answer, also a decline, is a signed Request Decision on the poll connection, valid 7 days, applied one time and confirmed by the PC. The PC shows the child message after the revision with the change applied.
6. **Device Policy Edits go away.** The server writes the schedule change itself, so no route lets a device change the policy.
7. **Actions on a PC from Telegram are Server Commands.** A Break end carries the start of its Break. The lock button of the administrator sign-in alert is the new kind `security_lock`, with no countdown. The commands keep their expiry of 2 minutes.
8. **A PC can offer its token; only the parent activates it.** The Admin app moves the local token in a signed request. The server takes the offer only while it has no bot, and uses it only after the parent confirms it in the web admin. The PC then deletes its local token.
9. **Live functions wait for `server-live-actions`.** `/capture` and `/ask` answer in Server Mode that they are not available yet.

### Rejected alternatives
- **The bot stays on each PC**: more than one bot for the parent, and the 409 of a shared token.
- **The PC relays Telegram for the server**: the bot then depends on one PC that can be off or offline.
- **A webhook**: needs a public HTTPS address for the server.
- **The PC renders the texts and the server forwards them**: device text with markup would reach the parent, and the buttons need typed data anyway.
- **Decisions as Server Commands**: a command expires after 2 minutes, so an answer to an offline PC would be lost.
- **The token in `POST /api/pair`**: the token would go to the server before the parent confirms the fingerprint of the Server Signing Key.
- **A group chat as Parent Chat**: a group can contain the child.

## Consequences
- A paired PC needs a server with this change; the server must be updated first. An older PC on the same token as the server causes 409 on both, and the server shows it.
- `/capture` and `/ask` are not available for a PC in Server Mode until `server-live-actions`.
- The Telegram settings of the Admin app are read-only in Server Mode. After an unpair a PC runs its bot only with a local token, which must not be the token of the server.
- A Bonus Grant after a Telegram approval shows the child message; a bonus from the server web admin still does not.
- A backup of `/data` contains the bot token as well as the Server Signing Key. Recovery after a leak: revoke the token with BotFather and set a new one.
