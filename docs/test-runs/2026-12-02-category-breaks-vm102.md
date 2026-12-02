# category-breaks on VM 102 (2026-12-02)

This run checks the tasks 8.1 to 8.9 of the change `category-breaks` on Windows 10 (VM 102). The code of the change is on `main` (PRs #120, #122 to #125). The run used `main` at 7fff016. The task list is `openspec/changes/category-breaks/tasks.md`.

Result:

- 8.1, 8.2, 8.3 and 8.7 pass.
- 8.4, 8.6 and 8.8 pass without Telegram. Their Telegram parts need the parent (see "Steps for the parent").
- 8.5 fails. Windows ended each Games program at the sign-out, so the run could not see the suspension again after the cancel. The service closed no program. See "8.5".
- 8.9 fails. After a service restart, the service did not suspend the game again while the game stayed in the background. See "8.9" and "Defects".

The run found no violation of the hard rule. The service closed or killed no program of `Kid` because of a limit or a Category Break. These programs ended:

| Time | Program | Who ended it |
|---|---|---|
| 13:29:27 | `msedge.exe` (pid 408) | The service: a Blocked Start at the first sign-in of `Kid` (default block of Edge). |
| 14:32:11 to 14:32:18 | `TestGame.exe` (pid 2672), `Homework.exe` (pid 6784) | Windows, at the sign-out that `Kid` started (8.5, first try). |
| 14:41:18 to 14:41:26 | `wordpad.exe` (pid 1408) | Windows, at the sign-out that `Kid` started (8.5, second try). |
| 14:54:05 to 14:54:13 | `SaveGame.exe` (pid 2312) | Windows, at the sign-out that `Kid` started (8.5, third try). |
| 14:54:32 | `notepad.exe` (pid 9800) | Windows, after the operator selected "Sign out anyway" (8.5). |

The operator (`nick`) ended no test program with `taskkill`. The operator ended `SystemSettings.exe` and `StartMenu.exe` after the first sign-in, as `docs/vm.md` says.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 102, Windows 10 22H2. VM 103 was stopped. Rolled back to `test-base-net10` and started at 13:25:30. A sound card (`ich9-intel-hda`, `driver=none`) was added before the start, for the mute check. |
| Build | `main` at 7fff016, copied by `scripts/vm-test.sh` (8.1). `scripts/vm/guest/deploy.ps1` installed the build (VmTest, framework-dependent) at 13:27:39–13:28:01. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`, Allowance Time 300 minutes, 00:00–23:59). Language Preset "de". |
| Rules | Added through the admin API: folder rule 37 `C:\Games\` → Games, file rule 38 `Homework.exe` → Study, folder rule 39 `C:\Program Files\Windows NT\Accessories\` → Games (8.5, for WordPad). |
| Test programs | `TestGame.exe` (`C:\Games\TestGame`, argument `cpu=on`, with sound) in Games. `Homework.exe` (a TestGame copy with `-p:AssemblyName=Homework`, `C:\Study\Homework`, argument `sound=off`) in Study. For 8.5 also WordPad and `SaveGame.exe` (`C:\Games\SaveGame`, a small WinForms test program in the scratchpad that cancels the close at the end of the session). Each program started as `Kid` through a scheduled task with `/ru Kid /it`. `front.ps1` brought a window to the front. |
| Break Rules | The session Break Rule of `Kid` was turned off at 13:28:40 (`PUT /api/admin/breaks/1`). 8.7 turned it on as 10/5 at 14:56. The Games Category Break Rule was set to on, N = 10, M = 5 at 13:31:38. `telegram_notify_break` was turned on at 13:28:50. |
| Web admin | An SSH tunnel to `127.0.0.1:5050`. The admin API through a Python client, the card through Playwright. Sign-in with `VmTool totp setup` and `VmTool totp code`. |
| Console | `Kid` signed in on the Proxmox console with a temporary password (`net user`, kept only in the scratchpad). The rollback restores the password. |
| Telegram | No bot token. Each alert and notice of the service went to the log only ("No Telegram chat configured; alert not sent"). |
| Shorter play phases | 8.2 counted all 10 minutes of play. For the later breaks the run set `play_minutes` of `category_break_state` to 7 (8.7: to 8) with `VmTool sql`, after the first counted minute. So these breaks came after about 3 minutes of play, and the first warning said "3 Minuten". The planner reads the state from the database at each step. |
| After the run | VM 102 stopped and rolled back to `test-base-net10` at 15:12:36. The sound card is not in the snapshot config. |

## Results

| Task | Time | Result |
|---|---|---|
| 8.1 `scripts/vm-test.sh` | 13:26:05–13:27:29 | PASS. "ALL ASSERTIONS PASSED SUCCESSFULLY!" and Domain tests "Passed! - Failed: 0, Passed: 2296". |
| 8.2 Start of a Games break | 13:31–13:42 | PASS. See "8.2 and 8.3". The Telegram notice needs the parent. |
| 8.3 End of the break | 13:47 | PASS. See "8.2 and 8.3". |
| 8.4 Three Child Resumes | 13:51–13:57 | PARTIAL (needs the parent): all parts without Telegram pass. See "8.4". |
| 8.5 Sign-out during a break | 14:31–14:55 | FAIL: the suspension again after the cancel was not seen, because Windows ended each Games program. See "8.5". |
| 8.6 Suspension refused | 14:14–14:26 | PARTIAL (needs the parent): all parts without Telegram pass. See "8.6". |
| 8.7 Session Break and Category Break in one tick | 14:55–15:12 | PASS. See "8.7". |
| 8.8 End by the parent | 14:13 | PARTIAL (needs the parent): the web admin end passes. See "8.8". |
| 8.9 Service restart during a break | 14:01–14:13 | FAIL. See "8.9". |

### 8.2 and 8.3

1. `TestGame.exe` (pid 2672, start 13:31:33) was in front from 13:31:39. `Homework.exe` (pid 6784) was open behind it. The rule went on at 13:31:38.
2. 13:37:03.169 "Dispatched the 5m Category Break warning for "Games" to Kid". The message: "In 5 Minuten beginnt die Pause für Spiele. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen." (screenshot below).
3. 13:41:03.232 "Dispatched the 1m Category Break warning".
4. 13:42:03.258 "Category Break "Games" of Kid starts: 5 min until 13:47". The message: "Pause für Spiele! Der Computer pausiert Spiele jetzt für 5 Minuten, bis 13:47 Uhr. Nichts wird geschlossen. Andere Programme kannst du weiter benutzen." The event `CATEGORY_BREAK_STARTED` "Games until 13:47 (5 min)".
5. 13:42:03.265 "Pending suspension of … TestGame.exe (pid 2672, "Games", "CategoryBreak"): suspend in 10 s". The screenshot of 13:42:08 shows the game minimized.
6. 13:42:13.773 "Suspended … TestGame.exe (pid 2672, "Games", "CategoryBreak") of Kid": 10.5 s after the start. At 13:42:52 the game had pid 2672, 9 of 9 threads suspended. The record: `Reason = CategoryBreak`. `AudioState` at 13:42:32: `pid 2672 TestGame | mute True` (13:31:46: `mute False`).
7. `Homework.exe` (pid 6784) had 0 suspended threads, and its clock ran. The session stayed unlocked. The widget showed "Spiele: Pause bis 13:47" below the remaining time.
8. At 13:43:05 the run brought the frozen game to the front. The Category Usage of Games stayed 10 (13:44:18 and 13:47:07).
9. 13:47:03.412 "Category Break "Games" of Kid ended (elapsed, suspended a process: true)". 13:47:03.427 "Resumed … TestGame.exe (pid 2672, "Games"): Category Break ended ("Ok")": 15 ms after the end. pid 2672, 0 suspended threads at 13:47:07. `AudioState` at 13:47:13: `mute False`.
10. The end message "Die Pause für Spiele ist vorbei. Deine Programme laufen weiter." showed, and the widget line was gone (screenshot of 13:47:08).
11. The state after the end: `play_minutes` 0, no break times.

![5-minute warning](img/2026-12-02-category-breaks-vm102-warning.png)

![Start message, the game is minimized, the widget line](img/2026-12-02-category-breaks-vm102-start.png)

![During the break: Homework runs, the game is paused](img/2026-12-02-category-breaks-vm102-suspended.png)

![End message, no widget line](img/2026-12-02-category-breaks-vm102-end.png)

### 8.4

1. The break started at 13:51:03 (until 13:56). 13:51:14 "Suspended … TestGame.exe (pid 2672 …)".
2. A script as `Kid` called `NtResumeProcess` 5 times for pid 2672 (status 0 each time):

   | Resume | Child Resume line | Suspended again | Time to the suspension |
   |---|---|---|---|
   | 13:51:24.123 | 13:52:00.214 "(1 of 3 in 10 min)" | 13:52:10.709 | 46.6 s |
   | 13:52:24.499 | 13:52:59.238 "(2 of 3 in 10 min)" | 13:53:09.742 | 45.2 s |
   | 13:53:21.735 | 13:54:03.655 "(3 of 3 in 10 min: Resume Lock starts)" | 13:54:14.159 | 52.4 s |

3. 13:54:03.658 "Resume Lock of Kid started: TestGame.exe resumed again and again." 13:54:08.668 "Message of the Resume Lock shown in session 1 (try 1, 5004 ms)". 13:54:08.779 "Session 1 locked: Resume Lock".
4. The parent alert: 13:54:03.660 "No Telegram chat configured; alert not sent: Parental Control: Kid auf WIN-VM1 hat pausierte Programme immer wieder fortgesetzt (TestGame.exe). Die Sitzung bleibt für den Rest des Tages gesperrt. Bonusminuten beenden die Sperre." The event `SECURITY_ALERT` "Paused programs resumed again and again (TestGame.exe): session locked (Resume Lock)". The send through Telegram needs the parent.
5. 13:56:08.823 "Category Break "Games" of Kid ended (elapsed …)", 13:56:08.828 "Resumed … (pid 2672 …)", 13:56:08.829 "Resume Lock of Kid ended: "NoReasonLeft"".
6. `Kid` unlocked at 13:56:48.135. The session stayed unlocked (screenshot at 13:57).

Note: at 13:55:08 and 13:55:19, while the session was locked, the log has "No Child Resume: TestGame.exe (pid 2672) of Kid looks resumed, but "NoGrowth"" and "suspended again". The run did not resume the game then. The count did not change.

### 8.5

The task: a sign-out during a Games break with unsaved text in Notepad, a cancel, and then a real sign-out. Notepad (`notepad.exe`, System) had the unsaved text "unsaved text vm test".

First try, `TestGame.exe`:

1. The break started at 14:31:51. 14:32:01 "Suspended … TestGame.exe (pid 2672 …)".
2. `Kid` started the sign-out (`shutdown /l`) at 14:32:11.265. 14:32:11.408 "Session end hold started for Kid (session 1, agent logoff …) for 60 s". 14:32:11.411 "Resumed … TestGame.exe (pid 2672, "Games") for the session end: "Ok"".
3. Windows showed "Closing 1 app and signing out", with Notepad "This app is preventing you from signing out" (screenshot below). At 14:32:18 `TestGame.exe` and `Homework.exe` did not exist any more. Windows ended them after its end-session message. The service has no close line for them.
4. The operator selected "Cancel" at 14:32:29. Notepad then asked "Do you want to save changes to Untitled?"; the operator selected "Cancel". Notepad kept its text.
5. 14:32:51 "Dropped stale suspension record 2672". 14:33:11.914 "Session end hold of Kid (session 1) ended without the end of the session; alert true", with the alert text in the log.

Second try, WordPad (folder rule 39 → Games) with the unsaved text "unsaved game state":

1. The break started at 14:40:51. 14:41:01 "Suspended … wordpad.exe (pid 1408 …)".
2. Sign-out at 14:41:18.087. 14:41:18.223 "Session end hold refused for Kid (session 1, agent logoff): an unconfirmed hold in the last 15 min". 14:41:18.230 "Session end guard started for Kid (session 1) for 60 s, covers pids [1408]". This is the rule of at most one unconfirmed hold in 15 minutes.
3. At 14:41:26 WordPad did not exist any more. Windows ended it at the sign-out, without a question about the unsaved text. The cause is not confirmed. The operator selected "Cancel" at 14:42:06.

Third try, `SaveGame.exe` (it cancels `FormClosing` for `CloseReason.WindowsShutDown`), more than 15 minutes after the first hold:

1. The break started at 14:53:51. 14:54:02 "Suspended … SaveGame.exe (pid 2312 …)".
2. Sign-out at 14:54:05. 14:54:05.162 "Session end hold started …". 14:54:05.164 "Resumed … SaveGame.exe (pid 2312, "Games") for the session end: "Ok"".
3. `SaveGame.exe` logged "14:54:05.211 FormClosing WindowsShutDown" and cancelled the close. At 14:54:13 it did not exist any more. Windows ended it. The sign-out screen listed only Notepad.
4. The operator selected "Sign out anyway" at 14:54:32 (the real sign-out). Windows ended Notepad. 14:54:33.785 "Session end hold of session 1 confirmed: the session ended".

Result: the service resumed the Suspended App for the end of the session each time it granted a hold (PASS), Windows asked about Notepad (PASS), and the service closed nothing (PASS). The suspension again within 20 seconds after the hold was not seen, because no Games program survived the sign-out on Windows 10. The record of 2026-12-01 (`2026-12-01-vm102-checks-69-70-13.md`) saw the same behaviour of Windows. The cause is in Windows or in the test programs, not confirmed in the service.

![Sign-out screen during the Games break](img/2026-12-02-category-breaks-vm102-signout.png)

### 8.6

1. 14:14:28 the service restarted with `PARENTAL_CONTROL_TEST_SUSPEND_FAIL=TestGame.exe` in its `Environment` value.
2. The break started at 14:19:29 (until 14:24). 14:19:39.684 "Could not suspend C:\Games\TestGame\TestGame.exe (pid 2672) of Kid: AccessDenied forced by PARENTAL_CONTROL_TEST_SUSPEND_FAIL. Locking session 1". 14:19:39.806 "Session 1 (Kid) locked: Games program cannot be paused - workstation locked".
3. The parent alert: 14:19:39.808 "No Telegram chat configured; alert not sent: Parental Control: TestGame.exe (Spiele) von Kid auf WIN-VM1 lässt sich nicht pausieren. Die Sitzung ist gesperrt." The event `SECURITY_ALERT` "Cannot pause TestGame.exe (Games): session locked".
4. At 14:20:02 `TestGame.exe` pid 2672 ran with 0 of 8 threads suspended.
5. `Kid` unlocked at 14:20:22.906, before the end. 14:20:22.922 "Pending suspension …". 14:20:33.470 "Session 1 (Kid) locked: Games program cannot be paused": 10.6 s after the unlock.
6. 14:24:29.284 "Category Break "Games" of Kid ended (elapsed, suspended a process: false)". No end message, as the spec says.
7. `Kid` unlocked at 14:24:53.744, after the end. The session stayed unlocked (checked at 14:26:10). `TestGame.exe` pid 2672 still ran.
8. The hook was removed and the service restarted at 14:26:50.

Finding: during the lock the service sent the message during a break to the locked session one time per minute (14:21:29, 14:22:29, 14:23:29). After the unlock at 14:24:53, after the end of the break, a message "Die Pause für Spiele dauert noch bis 14:24 Uhr (2 Minuten)." was on the screen (screenshot below). See "Defects".

![Old break message after the unlock](img/2026-12-02-category-breaks-vm102-stale-message.png)

### 8.7

1. `Kid` signed in again at 14:55:24 (session 2). `TestGame.exe` pid 5372. The session Break Rule went on as 10/5 at 14:56.
2. To put both counts at N in one tick, the run set `continuous_use_minutes` to 7 (it was 7) and `play_minutes` of Games to 8 at 15:03:18. The worker ticks came at about hh:mm:51.

   | Time | Continuous Use | Category Play Time of Games |
   |---|---|---|
   | 15:03:51 tick | 8 | 9 (play at 15:03:53) |
   | 15:04:51 tick | 9 | 9 |
   | 15:04:54 play | 9 | 10 |
   | 15:05:51 tick | 10 | 10 |

3. 15:04:51.813 "Dispatched the 1m break warning to Kid on session 2" (the session Break). No Category Break warning since the break of 14:53.
4. 15:05:51.843 "Break of Kid starts: 5 min until 15:10". 15:05:56.970 "Session 2 (Kid) locked: Break until 15:10 - workstation locked". The Games play reached 10 after the tick of 15:04:51, so both were due in the tick of 15:05:51. The log has no "Category Break … starts" line and no Category Break message for this tick or later.
5. The session Break ended at 15:10:57 (`BREAK_ENDED elapsed`). At 15:12:11 the Category Play Time of Games was 0: the session Break of 5 minutes was a Category Rest (M = 5).

### 8.8

1. The break started at 14:11:32 (until 14:16). Between 14:11:48 and 14:12:59 the run also restarted the service (8.9, second try).
2. The card "Pausen pro Kategorie" showed for Games "⏸️ Pause bis 14:16 Uhr" and the buttons "💾 Speichern" and "▶️ Pause beenden".
3. 14:13:43 the run selected "Pause beenden". The page asked "Die Pause für Spiele von Kid jetzt beenden? Die Programme laufen dann weiter." The confirmation was accepted.
4. 14:13:47.908 "Category Break "Games" of Kid ended (parent, suspended a process: true)". 14:13:47.909 "End of the Category Break "Games" of Kid by the parent: "Ended"". 14:13:47.924 "Resumed … TestGame.exe (pid 2672 …)": 16 ms later. At 14:13:57 pid 2672 had 0 suspended threads. `play_minutes` 0.
5. The route answers after the end:
   - `POST /api/admin/category-breaks/1/Games/end` without a running break: 409 "Für diese Kategorie läuft keine Pause."
   - `PUT …/1/Games` with `breakMinutes` 3: 400 "Die Spielzeit muss 10 bis 240 Minuten haben, die Pause 5 bis 120 Minuten."
   - `PUT …/1/System`: 400 "System kann keine Pause haben."
   - `PUT …/99/Games`: 404 "Diesen eingeschränkten Benutzer gibt es nicht."
   - `POST …/1/Games/end` without an Admin Session, from the Mac and from the VM: 401.
6. The Telegram button and the old button of an earlier break need the parent.

![The card after the end](img/2026-12-02-category-breaks-vm102-card-after-end.png)

### 8.9

First try:

1. The break started at 14:01:08 (until 14:06:08). 14:01:19.424 "Suspended … TestGame.exe (pid 2672 …)". The game was minimized.
2. The operator stopped the service at 14:01:30.9. 14:01:30.982 "Resumed … TestGame.exe (pid 2672, "Games"): service stop ("Ok")". The service ran again at 14:01:31.5.
3. 14:01:31.702 "Category Break state "Games" of Kid at the service start: CategoryBreakState { PlayMinutes = 10, … BreakEndsUtc = 02/12/2026 13:06:08, SuspendedAny = True, … HasBreak = True }". So the service kept the break.
4. The service did not suspend the game again. The log has no suspension line from 14:01:31 to 14:06:31. At 14:06:48 pid 2672 had 0 suspended threads, and its CPU time went from 97.20 s (14:01:24) to 116.17 s (14:06:48).
5. 14:06:31.915 "Category Break "Games" of Kid ended (elapsed, suspended a process: true)", 23 s after the stored end. The end message went out, although the game had run since 14:01:31.

Second try, with the game in front after the restart:

1. The break started at 14:11:32. 14:11:42 suspended. Restart at 14:11:48. 14:11:48.618 the service kept the break (`HasBreak = True`). The game was not suspended at 14:11:48.
2. At 14:12:13 the run brought the game to the front. 14:12:48.726 "Pending suspension …", 14:12:48.735 "Category Break message for "Games" …", 14:12:59.252 "Suspended …": 46 s after the front. The message "Die Pause für Spiele dauert noch bis 14:16 Uhr (4 Minuten)…" showed (screenshot below).

Result: FAIL. The spec ("Category Break state survives a service restart") asks for a suspension again within 70 seconds. The service suspended the game again only after it came to the front. See "Defects".

![After the restart: the game in front is paused again](img/2026-12-02-category-breaks-vm102-restart-front.png)

## Defects

**After a service restart, a running Category Break does not suspend its programs again (8.9).** The stop of the service resumes each Suspended App and deletes its record (`CategoryEnforcer.ResumeAll`). The list of exes that were a Foreground Window today (`ForegroundHistory`) is in memory and is empty after the start. A suspend candidate must be in that list. So a game that stays minimized after the restart is no candidate, and it runs until the end of the break. A minimized game adds no Category Usage, so the child gets no play time from it, but the game runs. The same start rule applies to a Category Limit; the run did not check a Category Limit. The cause is not confirmed further. The spec of the change does not say how the service knows the programs of the category after a restart.

**A message during a break goes to a locked session (8.6).** `CategoryBreakEnforcer.SendRunningMessage` sends the message to the session of the process. During the fallback lock the session was locked, and the message came after the unlock, after the end of the break. The design note says that the messages go to the unlocked sessions of the user. This is a small defect: the child sees an old end time.

## Findings

- **The texts of the Resume Lock.** The alert and the message of the Resume Lock say that the session stays locked for the rest of the day and that Bonus Minutes end the lock. During a Category Break the Resume Lock ends at the end of the break ("NoReasonLeft", 13:56:08). The texts do not say this.
- **The end message after a restart.** After the restart of 8.9 the end message went out ("suspended a process: true"), although no process was suspended after the restart. The flag comes from the stored state.
- **Windows ends Games programs at a sign-out.** `TestGame.exe`, `Homework.exe`, WordPad and `SaveGame.exe` ended at the sign-out of `Kid`. Only Notepad asked to save. WordPad lost its unsaved text. The service did not end these programs.
- **The first warning after a shortened play phase.** The run set the Category Play Time with SQL. The planner then sent a 3-minute warning and the 1-minute warning, not the 5-minute warning. This comes from the test method, not from the product.
- **The tick and the end time.** The end of a break came in the first tick after the stored end, 0.2 s to 23 s later (8.9 first try: 23 s, after the restart).

## Steps for the parent

These parts need the Telegram test bot. Do them on VM 102 with the build of this run, together with the checks of `server-telegram`:

1. Local Mode: in the Admin app connect the test bot (token and chat). Turn on the Telegram notice for breaks (setting `telegram_notify_break`, in the web admin settings).
2. 8.2: set the Games Category Break Rule to on, 10/5. Play `TestGame.exe` for 10 minutes. Expected: a notice "Pause für Spiele von Kid bis HH:mm Uhr." with the button "Pause beenden".
3. 8.8: tap "Pause beenden" in that notice. Expected: the game runs again within 60 seconds and a confirmation in the chat. Then let a second Games break start, and tap the button of the first notice. Expected: the answer that this break already ended, and the second break continues. Also send `/break` during a break. Expected: a line for the Games break with an end button.
4. 8.4: resume the game three times during a break (`scripts/vm/guest/resume-process.ps1` as `Kid`, 5 calls each). Expected: the alert "… hat pausierte Programme immer wieder fortgesetzt (TestGame.exe) …" in the chat.
5. 8.6: set `PARENTAL_CONTROL_TEST_SUSPEND_FAIL=TestGame.exe` in the `Environment` value of the service, restart the service, and let a break start. Expected: the alert "TestGame.exe (Spiele) von Kid … lässt sich nicht pausieren. Die Sitzung ist gesperrt." in the chat. Remove the value after the test.

## Not run

- The Telegram parts (see above).
- An install with the installer. The VM has no Inno Setup.
- The child's PC.
