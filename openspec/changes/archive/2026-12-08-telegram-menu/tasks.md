# Tasks

## 1. Domain (pure, xUnit on the Mac)

- [x] 1.1 `ParentMenu/MenuTexts` and `ParentMenu/MenuCodes`: the German labels, questions, results and the stale note; the option codes of design D1. xUnit tests: each code has 1 to 4 ASCII letters and digits; no text is Indonesian; the labels of the spec.
- [x] 1.2 `ParentMenu/MenuScreens`: the rows of each screen, `NeedsChild` (the PC choice is in `MenuAnswers` of the server: only the server has more than one PC). xUnit tests: the main menu with and without "⏹ Pause beenden"; the breaks screen with the day off, without it, and without the feature (hint, no button); each sub-menu ends with "Zurück"; the confirm screens.
- [x] 1.3 `ParentMenu/BotCommandList`: the server list and the local list (design D2). xUnit tests: the commands of the spec in their order; each command matches `^[a-z0-9_]{1,32}$` and each description has 1 to 256 characters; the local list adds `ask` and `capture`.
- [x] 1.4 `ParentMenu/MenuCallback`: `Format`, `TryParse`, the stamp in base 36, `IsExpired(stamp, now)` and `MenuStamps` (design D6). xUnit tests: round trip with and without a user id; at most 64 bytes with the largest values; refused forms (other prefix, unknown code, bad stamp, negative id, extra parts); 1-hour expiry.
- [x] 1.5 The help texts: `ParentTelegramTexts.Help()` and `ServerTelegramTexts.Help` name `/menu` and the direct commands.

## 2. Policy Server

- [x] 2.1 Schema version 5: `telegram_tickets` with the kind `menu` (rebuild as version 4); `TelegramStore.TicketMenu`. `SchemaTests`: current version 5; the step keeps the tickets and the counter and accepts the kind `menu`.
- [x] 2.2 `TelegramApi`: `SetMyCommandsAsync(token, commands, chatId)`, `DeleteMyCommandsAsync(token, chatId)`, `SetChatMenuButtonAsync(token, chatId)`. `TelegramBot`: the command list before `getUpdates` for a new pair (bot, chat) with a 10-minute wait after a failure; `deleteMyCommands` for the old chat on a new binding (design D2). `FakeBotApi` answers the three methods and records them.
- [x] 2.3 `MenuAnswers` (new): the screens with a `menu` ticket per render, `m:` callbacks, the PC choice and the child choice, the actions of design D4 with the savepoint, the confirmations, the stale handling (design D3, D8). `TelegramBot`: `/menu`, `/start` of the bound chat, `/zeit`, `/schlafenszeit`, `/pausen`, `/sperren`; the `m:` prefix after the chat check.
- [x] 2.4 `TelegramSender.ResultLine`: the branch for the kind `menu` (lock result) with the "Zurück" keyboard; `TelegramBot.ExecuteAsync`: "message is not modified" counts as done (design D10).
- [x] 2.5 Server xUnit tests (`TelegramMenuTests`): the command list at the binding (scope chat, menu button), the delete for the old chat on a new binding, a failure that does not stop the poll; `/menu` with and without a running Break; `/start` of the bound chat; a tap edits the message (no `sendMessage`); grant (Bonus Grant and revision), bedtime (+30, refusal at 23:59, confirm for "Kein Ende heute"), breaks (off, on, PC without the feature), lock (confirm, one command for a double tap, result edit, offline expiry); PC choice with two PCs and child choice with two children; tap from another chat; stale ticket, ticket of an earlier state, missing ticket; each callback data at most 64 bytes with names of 64 characters; `/heute` and `/break` unchanged.
- [x] 2.6 Local docker run of the server image with `PCS_TELEGRAM_API_BASE` set to a small local mock of the Bot API (no real token, no `api.telegram.org`): set a fake token, bind a chat, send `/menu`, tap one button; record the calls (`setMyCommands` with the chat scope, `sendMessage` with the menu, `editMessageText` after the tap) in the PR.

## 3. PC (Core and Service)

- [x] 3.1 `TelegramBotService`: the command list after the Server Mode check and the token check (design D2); `/menu`, `/start`, `/zeit`, `/schlafenszeit`, `/pausen`, `/sperren` before the old commands; the `mn:` callbacks after the chat check with the stamp map (design D6, D8); the screens and edits of design D7.
- [x] 3.2 `TelegramBotService.OnParentLockRequested` and its wiring in `WebServerHost` to `ParentActions.LockWithCountdown` for each session of the user (design D7).
- [x] 3.3 `dotnet build -p:EnableWindowsTargeting=true` on the Mac; the Windows CI job runs the console tests.

## 4. Documents

- [x] 4.1 `GLOSSARY.md`: the term Parent Menu.
- [x] 4.2 `docs/ROADMAP.md`: the change and its PRs; release notes draft `docs/releases/telegram-menu.md` (German menu labels, the new commands, the live check that is open).

## 5. Verification

- [x] 5.1 `dotnet test tests/ParentalControl.Domain.Tests` and `dotnet test tests/ParentalControl.Server.Tests` green on the Mac; CI green.
- [x] 5.2 `/opsx:verify`: the code against the spec delta. No test VM in this change (another delegate uses the VMs); the Windows-only parts (the lock with the countdown through the PC menu) get the manual check of group 6.

## 6. Open checks for the orchestrator (after the release, with the parent)

- [ ] 6.1 Real bot on the server (Server Mode): after the update the chat menu button shows the command list with the German descriptions; `/menu` shows the main menu; "🌙 Schlafenszeit" → "+30 Min." moves today's end in the policy; "🔒 PC sperren" → "Ja" shows the countdown on the child's PC and locks it, no program closes; a tap on a menu message older than 1 hour shows the note and a fresh menu. Expected: all true.
- [ ] 6.2 Real bot on a PC in Local Mode (VM 102 or VM 103 with a test bot): the same checks, and "⏹ Pause beenden" ends a running Break. Expected: all true.
- [ ] 6.3 Check that Telegram answers an edit with the same content with "message is not modified" (design D10). Expected: the bot shows no plain-text copy.

## Workflow follow-up

- Archive with `/opsx:archive` after the merge of the implementation; the archive of `bedtime-extension` (PR #165) is independent (no shared delta).
