# Tasks

## 1. Domain: pure logic

- [x] 1.1 Add `ChildNotice`, `NoticeKind` and `NoticeTiming` in `src/ParentalControl.Domain/Notices/` (design D4). Verify with xUnit tests in `tests/ParentalControl.Domain.Tests/Notices/`: `info` gives 10 s, `warning` 15 s, `final` its hold time clamped to 10..90 s; the wire names are `info`, `warning`, `final`; an unknown wire name gives `info`.
- [x] 1.2 Add `ChildNoticeOutbox` (design D2). Verify with xUnit tests: `Open` gives at most 3 notices of the asked session, the oldest first; `Confirm` removes only the notices of that session up to the number; a notice 20 s old is overdue and leaves the outbox; an 11th open notice of a session returns the oldest for the fallback; `DropSession` removes without a fallback; `IsLive` is true up to 12 s after `Polled`.
- [x] 1.3 Add `NoticeDisplayQueue` (design D5, D10). Verify with xUnit tests: one notice at a time with its display time; a waiting notice ends the shown notice after 5 s; only an exact copy (title and text) replaces a waiting notice; a pause drops the warnings and keeps the information notices, whose age starts at the resume; a 4th waiting notice drops the oldest `info` notice; a known number and a notice older than 60 s are ignored; `Clear` empties it; `LastTaken` is the highest number taken.
- [x] 1.4 Add the optional field `noticeAck` to the status poll in `AgentChannelCodec` and the field `notices` with its caps to `AgentStatus` and `AgentStatusLimits` (design D3). Verify with xUnit tests: a poll with `noticeAck` 8 gives 8; a missing, negative, string or fractional value gives none and no error; `Largest_status_answer_fits_in_one_frame` includes 3 notices of the largest size and passes.
  - The first run with 3 notices of 120 + 1000 characters gave 77 997 bytes. The caps are now 100 + 300 characters, and a longer message stays a message box (design D3).

## 2. Service and Core

- [x] 2.1 Add `ChildNoticeRouter` (Domain) and `ChildNotices` in `src/ParentalControl.Core/Platform/` with the outbox, the lock, the fallback timer of 2 s and the presence (design D1, D2). Route `NotificationManager.Send` with `wait: false` through it, and add the optional parameter `final` to `SendMessage` and `Send`. Verify: the build passes; xUnit tests of `ChildNoticeRouter` with a fake sender show that a post without a live agent or with a long text goes to the box at once, a post with a live agent waits, a confirmed notice never shows as a box, and an unconfirmed notice shows as a box once after 20 s; a source test checks that only `wait: false` takes the route.
- [x] 2.2 Pass `final: true` in `NotificationManager.SendWarning` and `SendCurfewWarning` (1 minute or less, hold 60 s), `BreakEnforcer.SendWarning` (1 minute or less, hold 60 s) and `ParentActions.LockWithCountdown` (hold = the countdown; a countdown under 15 s stays a message box) (design D4, D9). Verify: the build passes.
- [x] 2.3 In `AgentChannelHost` and `AgentRequests`, call `Polled` and `Confirm` for each status poll, put the open notices in both return paths of the status answer, and call `SessionEnded` at the end of a session (design D1, D3). Verify: the build passes; a source test checks that both `new AgentStatus(` calls of `AgentRequests.Status` set `notices`.

- [x] 2.4 Add `SessionManager.GetSessionsForInfo` (the sessions of the user, the disconnected sessions after the connected ones) and use it for the information messages to the child: the grant and the request answers of the web admin, the bonus and schedule answers of `TelegramBotService`, the information messages of `ServerTelegramSync`, and `TodayNotices.ShowInSessions` (design D10). The lock of the service disconnects the session, so before this task a request answer during that lock went nowhere (VM 103, step 7 of 4.3). Verify: the build passes; step 7 of 4.3 on VM 103.

## 3. Session Agent

- [x] 3.1 Add `NoticeOverlayWindow.xaml(.cs)` with the styles, the position, the topmost refresh and the sounds of design D6 and the exclusive fullscreen check of D7 (`SHQueryUserNotificationState`). Verify: `dotnet build -p:EnableWindowsTargeting=true` passes; a source test checks that the overlay never calls `Activate(` or `Focus(` and sets `WS_EX_NOACTIVATE` and `WS_EX_TRANSPARENT`.
- [x] 3.2 In `AgentController`, send `noticeAck`, feed the status notices to `NoticeDisplayQueue`, drive the overlay with a `DispatcherTimer`, and pause it during a lock (`SystemEvents.SessionSwitch` and `isLocked`) (design D5, D10). Verify: the build passes.
- [x] 3.3 In `PromptDialogWindow`, set `ShowActivated="False"` and remove `Activate()` and `Focus()` from `Window_Loaded` (design D8). Verify: the build passes; a source test checks that `PromptDialogWindow.xaml.cs` has no `Activate()`.
- [x] 3.4 Add the terms Child Notice and Notice Overlay to `GLOSSARY.md`.

## 4. Verification

- [x] 4.1 On the Mac: `dotnet build -p:EnableWindowsTargeting=true` passes, `dotnet test tests/ParentalControl.Domain.Tests` passes, and `openspec validate --all --strict` passes. CI is green.
- [x] 4.2 Run `scripts/vm-test.sh` on a test VM. Expect: `ALL ASSERTIONS PASSED`.
- [x] 4.3 On VM 103 (Windows 11, snapshot `w11-base`, VM 102 stopped, `Kid` restricted, `Kid` signed in on the Proxmox console, not RDP):
  1. Install the build of this branch with `deploy.ps1`. As `Kid`, start `TestGame fullscreen=on sound=off` and bring it to the front.
  2. In the web admin, grant `Kid` 15 Bonus Minutes. Expect: within 5 s an overlay at the top center over the game, for about 10 s, no sound; the game stays the foreground window (`GetForegroundWindow` probe or a key press that the game shows), is not minimized, and no message box shows.
  3. Set the daily limit so that the warnings of 5 and 1 minutes come within some minutes. Expect: each warning as an overlay with a sound; the 1-minute warning stays until the lock or 60 s; then the lock as before (the "limit reached" message box before the lock is expected).
  4. During an overlay, click on it. Expect: the click goes to the game; the overlay does not become active.
  5. Send a parent prompt from the web admin during the game. Expect: the dialog shows over the game, the game keeps the keyboard input; a click on "Nein" activates the dialog and the reason box takes text.
  6. Stop the agent process (`taskkill` as administrator) and grant Bonus Minutes at once. Expect: exactly one display of the message: either one message box within 20 s (the fallback) or the overlay of the new agent (the early restart can start it first), never both.
  7. Let the Allowance Time end (the session locks). While it is locked, grant 15 Bonus Minutes in the web admin. Unlock. Expect: the bonus message as an overlay after the unlock, no message box.
  8. Start a Category Break with a fallback lock (as in `docs/test-runs/2026-12-03-vm102-category-break-messages.md`, step 2). Expect: the start message as an overlay, the overlay hides at the lock, and after the unlock after the end of the break the message does not show again (issue #152).
  9. Lock the session from the web admin with a countdown of 10 s, and then with 30 s. Expect: the 10 s countdown as a message box (as before), the 30 s countdown as an overlay that stays until the lock.
  10. Bedtime Extension and Breaks Off Today (change `bedtime-extension`, merged before this change). While the session is locked, give "+30 Min." in the block "Heute" of the web admin; unlock. Expect: the message "Heute darfst du länger" as an overlay after the unlock, no message box. With a running Break, post "Pausen heute aus"; unlock. Expect: the breaks-off message as an overlay within about 65 s after the unlock (the hold of `bedtime-extension` sends it in the first tick with an unlocked session, design D10), exactly once, no message box.
  11. Expect in all steps: no closed or ended program of `Kid` (service log).
  Record the run in `docs/test-runs/`.
  - Done on 2026-12-08, see `docs/test-runs/2026-12-08-child-overlay-notices-vm103-vm102.md`. Step 7 failed first: the lock of the service disconnects the session, and the grant found no session. Task 2.4 fixed it.
- [x] 4.4 On VM 102 (Windows 10, snapshot `test-base-net10`, VM 103 stopped): repeat steps 2, 3, 5, 6 and 7 of 4.3. Expect the same results. Record the run in `docs/test-runs/`.
  - Done on 2026-12-08 with the final code, in the same run record.

## Workflow follow-up

- The final test is on the child's PC with the next release. This change cuts no release.
- Archive the change in a separate small PR after the VM checks.
