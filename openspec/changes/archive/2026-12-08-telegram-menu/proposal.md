# Proposal: telegram-menu

## Why

The parent asked: "Can we add menus to the bot?" Today the parent must know and type each command (`/status`, `/heute`, `/break`). The bot shows no command list in the Telegram menu, and the actions of the change `bedtime-extension` (today's end, Breaks Off Today) and a plain grant of minutes have no fast way from the phone. A menu with buttons makes the frequent actions two or three taps.

## What Changes

- **Command list in Telegram.** The bot of the Policy Server and the PC bot (Local Mode) set their commands with `setMyCommands` for the scope of the Parent Chat, with German descriptions, and set the menu button of that chat to the command list (`setChatMenuButton`). Commands: `/menu`, `/status`, `/zeit`, `/schlafenszeit`, `/pausen`, `/sperren`, `/break`, `/help` (the PC bot also `/ask` and `/capture`). The old commands `/heute` and `/break` keep their behaviour.
- **Parent Menu.** `/menu`, and `/start` without a code from the bound Parent Chat, show one message with inline buttons: 📊 Status · ➕ Zeit geben · 🌙 Schlafenszeit · ⏸ Pausen heute aus · 🔒 PC sperren, and ⏹ Pause beenden while a Break runs. A tap edits the same message (sub-menu, result) and does not send a new message. Each sub-menu has "Zurück".
- **Sub-menus.** Zeit geben: +15/+30/+60 Min. (a Bonus Grant of today). Schlafenszeit: +30/+60 Min./Kein Ende heute (the Bedtime Extension). Pausen: Pausen heute aus or wieder an (Breaks Off Today). PC sperren: the lock of the parent with the countdown of 15 seconds. Pause beenden: the end buttons of the running Breaks. The server bot asks for the PC first if more than one PC is paired; both bots ask for the child first if a PC has more than one Restricted User.
- **Confirmation.** "PC sperren" and "Kein Ende heute" in the menu ask one time for a confirmation.
- **Security.** Only the bound Parent Chat (server) or the configured chat (PC) can use the menu and its taps, with the same check as the approval buttons. The callback data stays at 64 bytes or less: the server bot uses its ticket scheme (a new ticket kind `menu`), the PC bot a short self-contained format. A menu is valid for 1 hour after its last change; a tap on an old or replaced menu answers with a short note and shows a fresh main menu in the same message.
- **Direct commands.** `/zeit`, `/schlafenszeit`, `/pausen` and `/sperren` open the sub-menu at once as a new message.
- The server schema gets version 5: the ticket kind `menu`.

## Out of scope

- No new action: each button runs an action that exists (Bonus Grant, Bedtime Extension, Breaks Off Today, the lock of the parent, the end of a Break). No new limit and no new Server Command.
- No end of a Category Break from the server menu: the server keeps no list of the running Category Breaks. Their notice keeps its own end button. The PC menu shows them, because the PC knows them.
- No change of the Grace Request cards, the alerts, `/heute`, `/break`, `/ask` and `/capture`.
- `/capture` and `/ask` stay unavailable in Server Mode (spec `server-telegram`).
- No message to the child for a grant from the menu, as for a Bonus Grant from the web admin.
- No web admin change.

## Capabilities

### New Capabilities
- `telegram-menu`: the command list of the bots in Telegram, the Parent Menu with its sub-menus and confirmations, its authorization, its callback data and the expiry of old menus, on the bot of the Policy Server and on the PC bot in Local Mode.

### Modified Capabilities
- None. The existing commands and buttons keep their requirements.

## Impact

- Domain (`net10.0`): new folder `src/ParentalControl.Domain/ParentMenu/` with the German texts, the screens and buttons, the command list and the callback format of the PC bot. xUnit tests on the Mac.
- Server: `Telegram/MenuAnswers.cs` (new), `TelegramBot.cs` (commands, `/start` with a bound chat, `m:` callbacks, the command list), `TelegramApi.cs` (`setMyCommands`, `deleteMyCommands`, `setChatMenuButton`), `TelegramOutbox.cs` (menu keyboard), `TelegramSender.cs` (result of a lock from the menu), `TelegramStore.cs` (kind `menu`), `ServerSchema.cs` (version 5), `ServerTelegramTexts.Help`. Server xUnit tests with `FakeBotApi`.
- PC: `TelegramBotService.cs` (commands, menu callbacks, command list), `WebServerHost.cs` (new hook for the lock of a user with a countdown through `ParentActions.LockWithCountdown`), `ParentTelegramTexts.Help`.
- Docs: `GLOSSARY.md` (Parent Menu), `docs/ROADMAP.md`, release notes draft.
- A live check with the real bot by the orchestrator after a release (no test VM in this change).
