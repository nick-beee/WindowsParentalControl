# Design

## Context

See proposal.md for the request of the parent. The current code has these properties:

- **Server bot** (`src/ParentalControl.Server/Telegram`). `TelegramBot.HandleUpdateAsync` handles each update in one transaction with the offset. The Telegram calls are `TelegramAction` records (`SendAction`, `EditAction`, `AnswerAction`) that run after the commit. A button is a row of `telegram_tickets`; its callback data is `t:<ticket>:<option>` (`Keyboard`), and an option has 1 to 8 ASCII letters and digits. `HandleCallback` checks the chat first (`chatId != Bot.ChatId` gives "Nicht erlaubt."), then the ticket and its expiry, then dispatches on the kind. The kinds have a `CHECK` in the schema (version 4: `grace`, `break`, `admin_verify`, `device_pick`, `category_break`, `today`). `TelegramSender.FollowCommandsAsync` edits the message of a ticket in `awaiting_command` with the result of its Server Command; `ResultLine` treats each unknown kind as a Break ticket.
- `/start` without a code and `/help` both answer with the help text. `/status`, `/break` and `/heute` use the device choice (`DeviceCommand`, ticket `device_pick`).
- The today actions are `ServerToday.Bedtime` and `ServerToday.SetBreaksOff`, then `RevisionBuilder.BuildAndStore` in a savepoint (`TodayAnswers.Handle`). A grant is `PolicyRepository.InsertGrant` plus a revision (`AdminPolicyApi.GrantAsync`). The lock is `CommandService.Insert(…, ServerCommandKind.Lock, sid, new ServerCommandParameters(15, null), "telegram")`.
- **PC bot** (`src/ParentalControl.Core/Services/TelegramBotService.cs`). It polls in Local Mode only, with legacy Markdown. Its callback data is plain text such as `tday:<userId>:b30`; it checks the configured chat id for each callback. `OnLockSessionRequested` is the security lock (it also locks the console); the lock of the parent with a countdown is `ParentActions.LockWithCountdown(sessionId, message, seconds, source)` in the service. The today actions are `TodayCommands.Bedtime` and `TodayCommands.SetBreaksOff` (Core); a grant is `OnGrantBonusMinutesRequested`.
- Neither bot calls `setMyCommands` today.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-08.

## Goals / Non-Goals

**Goals:** one menu model for both bots; the pure parts (texts, screens, callback format of the PC) in the Domain with xUnit tests; each menu action through the code path of the existing action, so its rules (revision, Lock Deferral, feature check) stay the same.

**Non-Goals:** a new Telegram library; a webhook; a change of the existing cards and commands.

## Terms (new entry in `GLOSSARY.md`)

- **Parent Menu**: the message with inline buttons that the bot shows in the Parent Chat for `/menu` (and `/start` of a bound chat). A tap edits the same message. It runs only existing actions.

## Decisions

### D1. The pure menu model in the Domain

New folder `src/ParentalControl.Domain/ParentMenu/`:

- `MenuTexts`: the German titles, button labels, questions, results, the stale note ("Das Menü war veraltet. Hier ist es neu.") and the hint "not signed in".
- `MenuCodes`: the short option codes that both bots use (at most 4 ASCII letters and digits):
  - functions: `h` (main menu), `st` (status), `zt` (time), `sl` (bedtime), `pa` (breaks), `lk` (lock), `br` (end a Break);
  - actions: `z15`, `z30`, `z60`; `s30`, `s60`, `sx` (ask for "Kein Ende heute"), `sxok` (confirmed); `p1`, `p0`; `lkok` (lock confirmed);
  - choices (server only): `d<n>` (PC number n), `c<n>` (child number n).
- `MenuScreens`: the buttons of each screen as rows of `(label, code)`: `Home(breakRunning)`, `Time()`, `Bedtime()`, `BedtimeConfirm()`, `Breaks(breaksOff, feature)`, `LockConfirm()`, `Result()` (only "Zurück"). `NeedsChild(function)`: true for `zt`, `sl`, `pa`, `lk`; `NeedsDevice(function)`: true for all except the main menu (server).
- `BotCommandList`: the commands with their German descriptions for `setMyCommands` (`Server` and `Local` lists; `Local` adds `/ask` and `/capture`). A command has at most 32 characters of `a-z`, `0-9` and `_`, and a description of 1 to 256 characters (Telegram Bot API, `BotCommand`).
- `MenuCallback`: the callback format of the PC bot (D6).

Rejected: the screens in each bot. Two copies of the texts drift apart, and the Domain tests run on the Mac.

### D2. Command list for the Parent Chat only (scope)

The bot calls `setMyCommands` with `scope = {"type":"chat","chat_id":<Parent Chat>}` and `setChatMenuButton` with `chat_id` and `menu_button = {"type":"commands"}`. The bot does not set the default scope: the list is for the parent only, and a list set in BotFather stays for other chats. On a new binding, the server calls `deleteMyCommands` for the scope of the old chat (an error is ignored).

When: the server bot calls it in `PollOnceAsync` before `getUpdates` when the pair (bot id, chat id) differs from the last pair with success, in memory; after a failure it waits 10 minutes. A restart sets the list one time again. The PC bot does the same in `PollUpdatesAsync` after the Server Mode check and the token check, with the pair (token hash, chat id). A failure only writes a log line without the token.

Rejected: the default scope. Each Telegram user who finds the bot would see the commands; the bot ignores them, but the list tells a stranger what the bot does.

### D3. Server: a ticket of kind `menu` for each state of a menu message

Each render of a menu screen inserts a new ticket of kind `menu` (`TelegramStore.TicketMenu`) with:

- `device_id`: the chosen PC (or null), `sid`: the chosen child (or null);
- `ref_id`: a small JSON `{"f":"<function>","s":"<screen>","c":["<id>",…]}`: the function, the screen, and the ids behind `d<n>`/`c<n>` of a choice screen;
- `options`: the allowed codes of the screen;
- `chat_id`, `chat_message_id`: the menu message; expiry: now + 1 hour.

The callback data is `m:<ticket>:<code>` (prefix `m:` instead of `t:`), at most 3 + 19 + 1 + 4 bytes. A tap with an edit marks the tapped ticket `done` and writes the new ticket into the same message. So a tap on an earlier state finds a ticket that is not `open`.

Stale taps: the callback with prefix `m:` is handled by `MenuAnswers.Handle` after the chat check. A ticket that is missing, not of kind `menu`, not `open`, expired, or of another message, or a code that is not in `options`, gives the answer "Das Menü war veraltet. Hier ist es neu." and an edit of the message to a fresh main menu (new ticket). The prefix lets the bot know a menu tap also after the retention removed the ticket.

Schema version 5 rebuilds `telegram_tickets` with the kind `menu` in the `CHECK`, as version 4 (keep each row and the `AUTOINCREMENT` counter).

Rejected: one ticket per message that changes its state. A delayed tap of an earlier screen could then match an option of the current screen (for example `c0` of another function) and act in the wrong context.

### D4. Server: the actions

`MenuAnswers` runs the actions directly, never through `TodayAnswers.Handle` or `TelegramViews.Run` (they send new messages):

- Grant: `PolicyRepository.InsertGrant(db, newId, deviceId, userId, today, minutes, now)`, `RevisionBuilder.BuildAndStore`, audit `telegram.grant`, wake the PC. Today is the day of the Control Time Zone of the PC.
- Bedtime and breaks: `ServerToday.Bedtime` / `SetBreaksOff` and `RevisionBuilder.BuildAndStore` in the savepoint `pcs_menu`; a refusal or `PolicyRefusedException` rolls back and shows the German text.
- Lock: `CommandService.Insert(Lock, sid, new ServerCommandParameters(15, null), "telegram")`, wake the PC. The result screen ticket goes to `awaiting_command` with the command id. `FollowCommandsAsync` edits the message later with the result line and the button "Zurück": `ResultLine` gets a branch for the kind `menu`: `done` → "🔒 Der PC von <Name> ist gesperrt.", `not_signed_in` → "<Name> ist nicht angemeldet. Es ist nichts passiert.", expired → `NotReachable`, else `CommandFailed`. The keyboard of that edit is a new main-menu ticket, so "Zurück" works.
- End a Break: the screen inserts one `TicketBreak` ticket for each running Break of the PC (as `/break`), with its `t:` button, and a menu ticket for "Zurück". `DeviceActions.EndBreak` and `FollowCommandsAsync` handle the tap as today.
- Status: the text of `/status` for the PC (or all PCs) with "Zurück".

The "⏹ Pause beenden" button shows while `break_notices` has a running Break of a not removed PC.

### D5. Server: `/start`, `/menu` and the direct commands

`/start` without a code from the bound chat and `/menu` send the main menu (`SendAction` with the ticket, so the ticket gets the message id). `/zeit`, `/schlafenszeit`, `/pausen` and `/sperren` send the first screen of their function: the PC choice, the child choice, or the screen. `/help` lists the new commands. `/heute`, `/break`, `/status` do not change.

### D6. PC bot: a self-contained callback with a stamp

The PC has no ticket table. The callback data is `mn:<stamp>:<code>` or `mn:<stamp>:<code>:<userId>`:

- `stamp`: base 36 of the Unix seconds of the render, made strictly larger than the last stamp of the process (so two renders in one second differ). At most 7 characters.
- The data is at most 3 + 7 + 1 + 4 + 1 + 10 = 26 bytes.

`MenuCallback.TryParse` refuses each other form. A tap is stale if the stamp is older than 1 hour, if the code is unknown, or if the bot knows a newer stamp for the same message (in-memory map message id → stamp of the last render). After a restart the map is empty: a stamp younger than 1 hour is accepted one time and then replaced. Each action tap renders a result with a new stamp, so a second delivery of the same tap is stale (D8).

The PC menu needs no choice of the PC. For the child choice the button carries the function code and the user id (`mn:<stamp>:zt:<id>`); the bot checks that the user exists and is a Restricted User.

### D7. PC bot: the actions

- Grant: `OnGrantBonusMinutesRequested(username, minutes)` (existing).
- Bedtime, breaks: `TodayCommands.Bedtime`, `TodayCommands.SetBreaksOff` (existing; the same as `/heute`).
- Lock: a new hook `OnParentLockRequested: Func<int userId, Task<int>>` in `TelegramBotService`, wired in `WebServerHost` to `ParentActions.LockWithCountdown(session, null, 15, "Telegram")` for each session of `ParentActions.SessionsOf(sid)`. It returns the number of sessions. 0 gives "<Name> ist nicht angemeldet. Es ist nichts passiert." It does not use `OnLockSessionRequested`, the security lock with the console. The lock has the Lock Deferral and the countdown of the parent lock, and it never closes a program.
- End a Break: the screen reuses the end buttons of `/break` (`BreakCallback`, `CategoryBreakCallback`) and adds "Zurück"; their handlers do not change.
- Status: the text of `OnStatusRequested` with "Zurück".

The edits use `EditMessageTextAndKeyboardAsync` (Markdown). The texts escape each name with `ParentTelegramTexts.Escape`.

### D8. Confirmation and double taps

"🔒 PC sperren" opens the question at once (after the choices); "Kein Ende heute" (`sx`) opens the question. Only `lkok` / `sxok` run the action. Server: the tapped ticket is `done` in the same transaction, so a second delivery of the same tap finds a ticket that is not `open` and gets the fresh main menu. PC: the result render stores a newer stamp for the message before the action runs, so a second delivery is stale.

The `/heute` buttons keep their behaviour without a question (Kein Ende heute there is one tap, as specified by `bedtime-extension`).

### D9. "Zurück" goes to the main menu

"Zurück" always shows the main menu. A path back step by step needs a stack in the state, and the menu has at most three levels.

### D10. Edit without a change

Telegram refuses an edit with the same text and the same buttons (HTTP 400). Each menu render has a new ticket id or stamp in its buttons, so the buttons always change. `TelegramBot.ExecuteAsync` still treats a 400 whose description contains "message is not modified" as done and does not send the plain-text retry.

## Open questions (each decided by the orchestrator under the user's delegation, 2026-12-08)

| Question | Decision |
|---|---|
| Scope of the command list | Chat scope of the Parent Chat only, and the menu button of that chat (D2). Recommended option. |
| Lifetime of a menu | 1 hour after its last change; each change replaces the earlier state (D3, D6). |
| Message to the child for a grant from the menu | None, as for a Bonus Grant from the web admin. |
| Confirmation for "Kein Ende heute" in `/heute` | No; only the menu asks (D8). |
| `/ask` and `/capture` in the command list | Only on the PC bot; the server answers them with "not available". |
| "Zurück" | Always the main menu (D9). |
| Countdown and text of the lock | 15 seconds and the default text of the parent lock (`msg_remote_lock`). |
| Category Breaks in "Pause beenden" on the server | Not shown; the server has no list of running Category Breaks. Their notice keeps its button. |

## Risks / Trade-offs

- [The real Telegram app shows the command list or the menu button in another way than the fake API suggests] → the live check with the real bot (tasks group 7) before the release notes are final.
- [A PC and the server set different lists for the same chat] → they cannot both poll the same token (409, spec `server-telegram`); the last caller wins.
- [Many tickets: one per tap] → each menu ticket expires after 1 hour, and the retention deletes tickets 7 days after their expiry.
- [The PC accepts a stale stamp one time after a restart] → the stamp is younger than 1 hour; the actions are the same as the buttons of `/heute`, which have no stamp at all.

## Migration Plan

Server schema version 5 runs at the first start of the new image. The old `t:` buttons keep working. A rollback to an older image stops at the start ("schema from a newer server"), as for each schema step.
