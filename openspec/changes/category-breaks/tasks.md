# Tasks

## 1. Domain: rule, state and planner

- [x] 1.1 Add `Breaks/CategoryBreakRule` (ranges 10 to 240 and 5 to 120, no System, form defaults 45 and 10) and `Breaks/CategoryBreakState`. Verify with xUnit tests in `tests/ParentalControl.Domain.Tests` for each range edge and for System (`dotnet test tests/ParentalControl.Domain.Tests`).
- [x] 1.2 Add `Breaks/CategoryBreakPlanner` for the count, the Category Rest from `last_play_utc`, the service start rule with the boot time, the warnings at N − 5 and N − 1, the start with the end at the earlier of `start + M` and the Schedule Window end, the end with a reason, the rule change (off, on, N change to at most N − 5, M change) and the end by the parent with the start check. Verify with xUnit tests for each scenario of the requirements "Count the Category Play Time…", "A Category Rest…", "No other reset…", "Category Rest at a service start", "Warnings…", "Start a Category Break", "End of a Category Break", "A Category Break ends at the Schedule Window end" and "Change of a Category Break Rule".
- [x] 1.3 Add the order flags of design D5 to the planner input (a session limit or the session Break locks or runs, the time to the Allowance Time end, the Schedule Window end, the next session Break and the Category Limit end). Verify with xUnit tests for "Session Break and Category Break in the same tick", "Allowance Time ends", "Games limit ends first", "Limit and break together" and the 1-minute margin of the Schedule Window end.
- [x] 1.4 Add the rows `cbreak_warn`, `cbreak_start`, `cbreak_running` and `cbreak_end` to `SessionTexts` ("de" and "en", design D6) and `Breaks/CategoryBreakTexts` for the formatted messages. Verify with xUnit tests that the German texts equal the scenarios of "Category Break texts follow the Language Preset", with the word forms for 1 and 15 minutes.
- [x] 1.5 Add `Breaks/CategoryBreakCallback` (`cbk_end:<userId>:<categoryIndex>:<startUnixSeconds>`, at most 64 bytes, parse refuses System and unknown indexes). Verify with xUnit round-trip and refusal tests.

## 2. Domain: suspension reason

- [x] 2.1 Add `SuspensionReason.CategoryBreak` and `ExeVerdict.IsInBreak`. Change `SuspensionPlanner` so that a candidate is suspended for a block, a limit or a Category Break, the record keeps the first reason of the order block, limit, Category Break, `ToRelabel` follows a change, and a record resumes only without a reason. Verify with xUnit tests for "Limit ends during a Category Break", "Games limit exhausted at the end", "Bonus Minutes during a Category Break" and a blocked exe in a Category Break.
- [x] 2.2 Change `PendingSuspensions` so that time left does not drop a Pending Suspension of an exe in a Category Break. Verify with an xUnit test for "Bonus Minutes during the Pending Suspension of a Category Break".
- [x] 2.3 Change `ResumeEvidence` and `ResumeLocks` to the predicate "no time left, blocked, or in a Category Break". Verify with xUnit tests for "Resume during a Category Break" and "The Category Break ends" (the Resume Lock ends), and that the existing tests stay green.
- [x] 2.4 Change the never-suspended rule (`ProbeCategoryTime` and its caller) to treat a category in a Category Break as exhausted. Verify with an xUnit test that a never-suspended exe in a Games Category Break counts toward the Probe Lock, and that the Agent Window Budget still exempts the agent.

## 3. Domain: policy sync

- [x] 3.1 Add `categoryBreakRules` (nullable, constructor default `= null`) to `PolicyUser` and the checks to `PolicyContentValidator` (System, unknown category, a category two times, ranges). Verify with xUnit tests: a round trip, a revision and a pairing request in which the property is absent (both parse), an empty list, and a refusal for each bad value.
- [x] 3.2 Add `PolicySync/PolicyFeatures` (known name `category_breaks`, parse of `policy_requires`, the poll query value) and allow `policy_requires` in `PolicySettings` for the check only. Change `PolicyRevisionCheck` to refuse an unknown feature and `PolicyContentComparer` to ignore the key. Verify with xUnit tests for "Unknown feature" and that the key never reaches the list of settings to store.
- [x] 3.3 Add a test that an older allowlist (the keys of `PolicySettings` at commit `e2e1df7`, the last `main` before this change, written in the test) refuses a revision with `policy_requires`. Verify that the test fails if a later change removes the key from the guard path.
- [x] 3.4 Add the command kind `end_category_break` (`sid`, `category`, optional `breakStartedUtc` with a default) to `ServerCommand` and its check. Verify with xUnit tests for a valid command, System, an unknown category, and the refusal of an unknown kind by the check of the release before (`UnknownKind`).
- [x] 3.5 Add the Parent Alert kind `category_break_started` (`sid`, `category`, `breakStartedUtc`, `breakEndsUtc`; a new optional field gets a default) to `TelegramProtocol` and `ParentAlertCheck`, and the German parent texts and the button text. Verify with xUnit tests for the check of each field, the parse of an older alert without the new field, and the HTML escape of the user name.
- [x] 3.6 Add `categoryBreaks` to `AgentStatus` with a cap of 6 entries in `AgentStatusLimits`. Verify with the existing frame-size test, extended with 6 entries.

## 4. Core and Service on the PC

- [x] 4.1 Add the tables `category_break_rules` and `category_break_state`, `CategoryBreakRepository`, the reason text `'category_break'` in `SuspensionRepository`, and the events `CATEGORY_BREAK_STARTED` and `CATEGORY_BREAK_ENDED`. Verify with a test in `tests/ParentalControl.Tests` that a database of v1.6.0 upgrades and that the reason round-trips (`scripts/vm-test.sh`, expect `ALL ASSERTIONS PASSED`).
- [x] 4.2 Add `CategoryBreakEnforcer` (lock around plan and write, messages after the lock, `IsRunning`, `AddPlay`, `Tick`, `ServiceStart`, `EndByParent`, rule change). Call `AddPlay` from `SessionProbeHost` next to the only `UsageLedger.AddCategory` call. Verify with a test in `tests/ParentalControl.Tests` that a probe minute adds the same minutes to both counts, and with a source test that no other caller of `AddPlay` exists.
- [x] 4.3 Call `CategoryBreakEnforcer.Tick` in `UsageMonitorWorker.ProcessTick` after `BreakEnforcer.Tick` and before `CategoryEnforcer.Tick`; an error fails the tick. Pass `IsInBreak` into the verdict of `CategoryEnforcer`. Verify with a test that the order is kept (source test) and that a thrown error counts as a failed tick.
- [x] 4.4 Send the messages of design D6 (`cbreak_running` at most one time in 60 seconds per user and category; `cbreak_end` only with `suspended_any`). Verify with tests in `tests/ParentalControl.Tests` with a fake message sender.
- [x] 4.5 Add the routes of design D11 below `/api/admin/category-breaks` with the Admin Session gate and the 403 in Server Mode; each user item has `deviceSupported: true` on the PC. Verify with tests for 200, 400 (range, System, unknown category), 401 without a session, 404, 409 and 403 in Server Mode.
- [x] 4.6 Telegram in Local Mode: the notice at a Category Break start with `telegram_notify_break`, the lines of running Category Breaks in `/break`, and the callback `cbk_end` with the chat check and the start check. Verify with tests of the bot handler for "Old button", "Button of another category" and a callback from another chat.
- [x] 4.7 Server Mode on the PC: apply `categoryBreakRules` in the apply transaction (`null` keeps the rows), refuse a revision with an unknown `policy_requires` with a `SERVER_SYNC` event and the Admin app error, add `&features=category_breaks` to the poll target, run `end_category_break`, send `category_break_started` only to a server with `category_breaks`, and show the text of "The PC keeps its Category Break Rules with an older server" in the Admin app. Verify with tests against a fake server for each of these, and that the signed target with `features` passes the signature check of the server code.

## 5. Session Agent

- [x] 5.1 Show one line per entry of `categoryBreaks` in the widget and in the tray tooltip, with the category name of the Language Preset ("Spiele: Pause bis 15:15", "Games: break until 15:15"). Verify with a test of the text builder and the manual checks of group 8.

## 6. Policy Server

- [x] 6.1 Add the schema step of design D12 (`category_break_rules`, `devices.policy_features`, the rebuild of `commands` with `end_category_break`). Verify with a server test that upgrades a database of the previous version with commands and keeps them (`dotnet test tests/ParentalControl.Server.Tests`).
- [x] 6.2 Store the `features` of each valid signed poll in `devices.policy_features`, and add `category_breaks` to the server features. Verify with server tests that an unsigned or invalid poll does not change the features, and that a poll without the parameter clears them.
- [x] 6.3 Add `categoryBreakRules` to the revision builder (each user, also `[]`), the guard key `policy_requires` for a revision with a rule that is on, the refusal of `policy_requires` in the settings route, and the take-over of the rules at the Pairing. Verify with server tests for "Rule on", "All rules off", "Pairing keeps the rules of the PC" and that only the device of the change gets a revision.
- [x] 6.4 Add the routes of design D11 per device with `deviceSupported`, the 409 for a rule that is on and a device without the feature, and the end route that sends `end_category_break`. Verify with server tests for each status and that the response shape equals the PC shape (the parity test of the routes).
- [x] 6.5 Accept the Parent Alert `category_break_started`, render it with the device name, and make its button a server ticket of the kind `category_break` (device, SID, category, start; callback `t:<ticketId>:<option>`) that sends `end_category_break` with the start. Verify with server tests against the fake Bot API: no device value in the callback data, a second tap, an expired ticket, and a tap from another chat.
- [x] 6.6 Show in the device list a device without `category_breaks` that has a rule that is on. Verify with a server test of the device list answer.

## 7. Web admin

- [x] 7.1 Add the typed client calls and the section "Pausen pro Kategorie" to `BreaksCard.tsx` (switch, N, M, state, save, end with a confirmation, the range check before the `PUT`, the disabled state with the text when `deviceSupported` is false). Add all strings to `web/admin/src/i18n/de.ts`. Verify with Vitest tests in `BreaksCard.test.tsx` and `npm run lint`, `npm run typecheck` and `npm test` in `web/admin`.

## 8. Checks on the test VMs

Run only one VM at a time. Before each run, check that the snapshot `test-base-net10` (VM 102) or `w11-base` (VM 103) exists, and roll back to it after a run that leaves the VM in a bad state. Test the lock and the re-login in the Proxmox console, not over RDP. Use `Kid` and `TestGame.exe` in Games, a Study program (for example the Windows Calculator rule changed to Study, or a test exe in Study), and set the Games rule to N = 10, M = 5 for the checks.

- [x] 8.1 Run `scripts/vm-test.sh` on VM 102. Expected: `ALL ASSERTIONS PASSED` and green Domain tests.
- [x] 8.2 VM 102: `Kid` plays `TestGame.exe` in front for 10 minutes while the Study program is open. Expected: the warnings at 5 and 1 minutes; at 10 minutes the start message; within 70 seconds `TestGame.exe` is minimized, suspended and muted, with the same process ID; the Study program still runs; the session is not locked; the widget shows "Spiele: Pause bis HH:mm".
- [x] 8.3 VM 102: at the end of the 5-minute break. Expected: `TestGame.exe` runs again with the same process ID within 60 seconds, the end message appears, the widget line is gone, and the Games Category Usage did not grow during the break.
- [ ] 8.4 VM 102: during a Games Category Break, resume `TestGame.exe` three times with a tool (for example Process Hacker). Expected: each time the service suspends it again within 70 seconds; after the third Child Resume the session locks (Resume Lock) and the parent gets an alert; after the end of the Category Break the next unlock works.
- [ ] 8.5 VM 102: during a Games Category Break, sign out with unsaved text in Notepad and cancel, then sign out for real. Expected: the service resumes `TestGame.exe` for the end of the session (Session End Hold), Windows asks about Notepad, no program is killed, and after the cancel the game is suspended again within 20 seconds after the hold.
- [ ] 8.6 VM 102: start `TestGame.exe` with a test switch that refuses the suspension (or a protected process if the test exe cannot refuse it). Expected: the session locks, the parent gets an alert with the exe, the game still runs; an unlock before the end locks again; an unlock after the end works.
- [x] 8.7 VM 102: let the session Break (N 10, M 5) and the Games Category Break come due in the same tick. Expected: only the session Break message and lock; no Category Break message in that tick.
- [ ] 8.8 VM 102: end a running Games Category Break with the end button of the web admin and with the Telegram button of a test bot (Local Mode). Expected: the game resumes within 60 seconds; an old button of an earlier break answers that it already ended.
- [ ] 8.9 VM 102: restart the service during a Games Category Break. Expected: the game stays suspended until the stored end, then resumes.
- [ ] 8.15 Store the Foreground Window exes of the day (table `foreground_history`, `ForegroundHistoryRepository`), restore them at the first enforcer tick of a day, delete the older days, and delete them with the user (#133). Verify with xUnit tests of `ForegroundHistory.Restore` and `ForegroundRecord.Added`, with `ForegroundHistoryChecks` in `tests/ParentalControl.Tests`, and with 8.9 again on VM 102: a minimized game is suspended again after the restart.
- [x] 8.10 VM 103 (Windows 11): repeat 8.2 and 8.3 with a Store game or a Store app in Games (for example a Package Rule of a Store app set to Games). Expected: the app is suspended and resumes with the same process ID; Windows does not end it; the widget and the tray tooltip show the line.
- [ ] 8.11 VM 103: pair with the Policy Server of this change (server image in the LXC) and set the Games rule in the server web admin. Expected: the PC reports `category_breaks`, the revision applies, the Category Break starts as in 8.2, the Telegram notice of the server bot names the PC, and its button ends the break.
- [ ] 8.12 VM 103: install a build of `main` before the first implementation PR of this change (for example `e2e1df7`), pair it with the same server, and try to turn on a Games rule for it. Expected: the server answers with the German text of "No Category Break for a device without the feature" and stores nothing; the PC keeps getting revisions. Then turn on the rule in the database of the server for that device (test only). Expected: the older PC refuses the revision, keeps its last policy and shows the error; no program closes.
- [x] 8.13 VM 103: install this version, set a Games rule in Local Mode, then pair with the server image `server-v0.1.0` (no `category_breaks`). Expected: the poll with `features=category_breaks` works (no refusal in the server log), the PC keeps the Games rule and starts a Games Category Break as in 8.2, and the Admin app shows "The server does not know category breaks. Update the server. This PC keeps its category breaks."
- [x] 8.14 Write the results of group 8 to `docs/test-runs/` (one file per VM) and link them from `docs/ROADMAP.md`.

## 9. Docs

- [x] 9.1 Set ADR 0017 (`docs/adr/0017-policy-features-between-pc-and-server.md`, written with this proposal) to "Accepted for the build" with the PR numbers, and name the VM runs of group 8 when they pass. Verify that the status line names the PRs.
- [x] 9.2 Add the release notes draft `docs/releases/category-breaks.md`: Category Breaks are off after the update; update the Policy Server before the PCs; a PC needs this version before a rule can be turned on for it. Verify that `docs/ROADMAP.md` names the draft.

## Workflow follow-up

- Archive `server-telegram` before this change (design, Migration Plan step 5).
- After group 8: `/opsx:verify`, then `/opsx:archive`.
- The final check on the child's PC: a Games Category Break with a real game and anti-cheat, while homework runs.
