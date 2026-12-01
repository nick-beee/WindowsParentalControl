# Proposal

## Why

In Server Mode the Telegram bot still runs on each PC. Each PC needs its own bot token, the parent gets the messages of each PC from a different bot, and a Telegram approval of a schedule change goes from the PC to the server as a Device Policy Edit. With two PCs on one token, Telegram gives each poller the error 409, and messages get lost. ADR 0015 keeps the bot on the PC only until this change. Stage 4, item 3 of `docs/ROADMAP.md` moves the bot to the Policy Server: one bot for all paired PCs.

## What Changes

- **One bot on the Policy Server.** The server polls the Telegram Bot API (`getUpdates`, outbound long polling, no webhook). It holds the bot token as a secret: the token is write-only in the web admin, it is never in a log, a response, a Policy Revision or the audit log. A new Telegram card in the server web admin sets the token, shows the bot name and the last error (also the 409 of a second poller), and sends a test message.
- **One Parent Chat, bound with a code.** The server accepts commands and button taps only from one private chat. The parent binds it with a one-time Chat Binding Code (`/start <code>`, a deep link, 10 minutes, rate-limited). The server never takes a typed chat id.
- **No Telegram on the PC in Server Mode (BREAKING for paired PCs).** In the same release, the service in Server Mode never polls Telegram and never sends to Telegram. In Local Mode the PC bot stays as it is.
- **Parent Alerts go PC → server → Telegram.** In Server Mode the service sends each alert for the parent to the server as typed data with an alert id: the sign-in and sign-out notices, the administrator sign-in alert, the Break start notice, the data folder and web port alerts, the blocked-login alerts and the text alerts of the service (Storage Lockdown, clock, Session Probe, Resume Lock and the others). The server renders the German text, adds the name of the device, and sends it. The PC keeps its two queues (the database queue, and the memory queue that needs no database write).
- **Grace Requests go PC → server → Telegram, and the answer comes back signed.** The child sends a request on the PC as before. The PC sends it to the server. The server sends the card with the buttons. An approval of minutes becomes a Bonus Grant in a new Policy Revision. An approval of a schedule change becomes a schedule exception or a day schedule in the policy on the server and a new revision. Each answer, also a decline with its reason, goes to the PC as a signed Request Decision on the poll connection. The PC applies it one time, marks the local request, and shows the child message. The PC no longer sends Device Policy Edits.
- **Commands with more than one PC.** `/status`, `/break` and the buttons name the device. If more than one device is paired, the bot first asks for the device with buttons. `/status` answers from the data of the server (last contact, applied revision, today's summary). The buttons that act on a PC (end a Break, the lock of the administrator sign-in alert) send Server Commands. A new command kind `security_lock` locks at once, as the alert button does today. `end_break` gets the start time of the Break, so an old button never ends a later Break.
- **An offline PC.** The bot says when a device is offline. A Server Command to it expires after 2 minutes as before, and the bot shows that it was not delivered. A Bonus Grant, a schedule change and a Request Decision wait on the server and apply when the PC comes back.
- **Move the bot of a PC to the server.** After a Pairing, and in Server Mode while the PC still has a local token, the elevated Admin app offers to move the token to the server. The server accepts the offer only if it has no bot, and it uses the token only after the parent confirms it in the server web admin. The PC then deletes its local token. A device can never replace the bot of the server.
- **Fail closed.** If Telegram, the server or the PC is not reachable, no limit changes, nothing is approved, and a Grace Request stays open. No path of this change closes or kills a program of the child.
- **Texts.** All Telegram texts are German and have no language choice. The texts for the child on the PC follow its Language Preset ("de" or "en") as before.

## Out of scope

- `/capture` and `/ask` in Server Mode. They need the live PC (`server-live-actions`). In Server Mode the bot answers that these functions are not available yet. This is a regression for a paired PC, and the release notes must state it.
- A live session list in `/status`. `/status` shows only the data that the server has.
- Group chats and more than one Parent Chat.
- A webhook for Telegram. The server stays reachable only on the LAN or over Tailscale.
- An alert when a PC goes offline.
- AI classification (`server-app-classification`).
- Any change of the bot in Local Mode.
- A choice of language for the Telegram texts.

## Capabilities

### New Capabilities

- `server-telegram`: the Telegram bot of the Policy Server: the bot token, the Parent Chat, the Parent Alerts of the devices, the Grace Request cards and their answers, the commands with more than one device, and the move of a PC bot to the server.

### Modified Capabilities

- `server-mode`: the PC in Server Mode runs no Telegram bot, sends its Parent Alerts and Grace Requests to the server, applies Request Decisions, runs the new Server Command `security_lock` and the Break start of `end_break`, and moves its bot token; the Admin app no longer edits Telegram in Server Mode; the requirement "Telegram schedule changes go through the server" is removed.
- `policy-server`: the requirement "Device Policy Edits" is removed, because the server makes the schedule change itself now.

## Impact

- **Server** (`src/ParentalControl.Server`): a Telegram client and poller, new tables, new device routes (`/api/device/alerts`, `/api/device/grace-requests`, `/api/device/decisions/{id}/ack`, `/api/device/telegram-offer`), new admin routes for the Telegram card, the poll answer gets Request Decisions, `/api/device/edits` goes away.
- **Domain** (`src/ParentalControl.Domain`): the wire records, the German Telegram templates, the check of a Request Decision, the new command kind and parameter.
- **Service** (`src/ParentalControl.Service`, `src/ParentalControl.Core`): the Telegram worker is off in Server Mode; the alerts, the Grace Requests and the decisions go through the sync; two new columns and one new table in `data.db`.
- **Admin app**: the Telegram section is read-only in Server Mode, with "Move bot to server" and a warning at the unpair.
- **Web admin** (`web/admin`): the Telegram card on the server host.
- **Release**: a new server image and a new PC release, the server first. The release notes name the move of the bot, the regression of `/capture` and `/ask` in Server Mode, and the 409 of an old PC on the same token.
- **Docs**: ADR 0016, `docs/server.md`, `GLOSSARY.md`, `docs/ROADMAP.md`.
