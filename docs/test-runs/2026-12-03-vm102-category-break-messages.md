# category-break-messages on VM 102 (2026-12-03)

This run checks the tasks 4.2 and 4.3 of the change `category-break-messages` (issue #136) on Windows 10 (VM 102), with the branch `fix/category-break-messages` at bf1fa96.

Result:

- 4.2 passes. `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED` (with the new checks of `CategoryBreakChecks`), and the Domain tests passed 2350 of 2350.
- 4.3 step 1 passes. During a Games Category Break, the Resume Lock alert and the message after an unlock name the end of the break.
- 4.3 step 2 passes. The service sent no message during the break while the session was locked and none after the first fallback lock. After the unlock after the end, the child saw only the start message from before the first lock (design D3), and no running message.
- 4.3 step 3 passes. The service closed no program of `Kid` because of a limit, a Category Break or a Resume Lock.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 102, Windows 10 22H2. VM 103 was stopped. Rolled back to `test-base-net10` and started at 15:05. |
| Build | The branch at bf1fa96, copied by `scripts/vm-test.sh`. `scripts/vm/guest/deploy.ps1` installed the build (VmTest). |
| Restricted User | `Kid` (`VmTool restrict Kid 300`). |
| Rules | Folder rule 37 `C:\Games\` → Games, through the admin API. The session Break Rule of `Kid` was off. Games Category Break Rule 10/10 for step 1, 10/5 for step 2. |
| Test programs | `TestGame.exe` (`C:\Games\TestGame`, arguments `cpu=on sound=off`, pid 9228) and Notepad (pid 2732), started as `Kid` through a scheduled task with `/ru Kid /it`. |
| Shorter play phase | Step 1: `play_minutes` of `category_break_state` set to 8 with `VmTool sql`. Step 2: the play counted from 0. The update to 9 at about 15:34 came more than 5 minutes (M) after the last counted play (15:28:13, the service start), so the next tick found a Category Rest and set the value to 0, as the rule says. |
| Console | `Kid` signed in on the Proxmox console at 15:12 with a temporary password (`net user`, kept only in the scratchpad and deleted after the run). The rollback restores the password. |
| Telegram | No bot token. Each alert went to the log only ("No Telegram chat configured; alert not sent"). |
| After the run | VM 102 stopped and rolled back to `test-base-net10` at 15:51. VM 103 stayed stopped. |

## Step 1: Resume Lock during a Category Break

1. 15:17:12.838 "Category Break "Games" of Kid starts: 10 min until 15:27". 15:17:23.351 "Suspended … TestGame.exe (pid 9228, "Games", "CategoryBreak")".
2. `resume-process.ps1` as `Kid` at 15:17:48, 15:18:52 and 15:19:54. The service counted "1 of 3" at 15:18:12, "2 of 3" at 15:19:12 and "3 of 3 … Resume Lock starts" at 15:20:12.914, and it suspended the game again after each resume.
3. The parent alert, 15:20:12.921: "Parental Control: Kid auf WIN-VM1 hat pausierte Programme immer wieder fortgesetzt (TestGame.exe). Die Sitzung bleibt bis zum Ende der Pause für Spiele um 15:27 Uhr gesperrt. Bonusminuten beenden die Sperre früher." (The log shows "ü" as "A�" because of the console code page.)
4. 15:20:17.938 "Message of the Resume Lock shown in session 1 (try 1, 5014 ms)". 15:20:18.026 "Session 1 locked: Resume Lock".
5. `Kid` unlocked at 15:21:19.613, during the Resume Lock. 15:21:25.206 "Message of the Resume Lock shown in session 1 (try 2, 5002 ms)". 15:21:25.261 "Session 1 locked: Resume Lock". The screenshot about 3.5 s after the `ret` key shows the message "Du hast pausierte Programme immer wieder fortgesetzt. Darum bleibt der Computer bis zum Ende der Pause für Spiele um 15:27 Uhr gesperrt." (below).
6. 15:27:18.144 "Category Break "Games" of Kid ended (elapsed, suspended a process: true)". 15:27:18.155 "Resumed … TestGame.exe (pid 9228 …)". 15:27:18.156 "Resume Lock of Kid ended: "NoReasonLeft"". The session was locked, so no end message went out.
7. `Kid` unlocked at 15:27:50. No message showed (screenshot 8 s after the unlock), and the session stayed unlocked.

Result: PASS.

![The Resume Lock message during a Category Break](img/2026-12-03-vm102-resume-lock-break-text.png)

## Step 2: fallback lock during a Category Break

1. 15:28:13.466 the service restarted with `PARENTAL_CONTROL_TEST_SUSPEND_FAIL=TestGame.exe` in its `Environment` value: "Category test hook active: a suspension of TestGame.exe fails". The start step logged "suspension record: false" for Games.
2. 15:33:35 the rule went to 10/5. `front.ps1 TestGame` as `Kid` brought the game to the front.
3. 15:39:14 the 5-minute warning. 15:44:14.119 "Category Break "Games" of Kid starts: 5 min until 15:49". The start message went to the unlocked session.
4. 15:44:24 "Could not suspend … TestGame.exe (pid 9228) of Kid: AccessDenied forced by PARENTAL_CONTROL_TEST_SUSPEND_FAIL. Locking session 1". 15:44:24.705 "Fallback lock of the Category Break "Games" of user 1: no message during the break until 2026-12-03T14:49:14Z". The parent alert went to the log.
5. During the lock, the service wrote "No Category Break message for "Games" of user 1: session 1 is locked or not tracked" at 15:45:14, 15:46:14, 15:47:14 and 15:48:14. The run of 2026-12-03 with `main` at 68818e3 sent a message at each of these minutes.
6. `Kid` unlocked at 15:45:55.874, during the break. 15:45:55.887 "No Category Break message for "Games" of user 1: the fallback lock of this break runs". The screen showed the start message from 15:44:14 (below), which Windows kept over the lock. 15:46:06.466 "Session 1 (Kid) locked: Games program cannot be paused": 10.6 s after the unlock.
7. 15:49:14.200 "Category Break "Games" of Kid ended (elapsed, suspended a process: false)". No end message, as the spec says.
8. `Kid` unlocked at 15:49:37, after the end. The screen showed the same start message "Pause für Spiele! … bis 15:49 Uhr …" one more time (below). At 15:50:40 the message was gone, no other message had come, and the session stayed unlocked.
9. The log has no line "Category Break message for … on session" between the start of the break and the end of the run. `TestGame.exe` (pid 9228) and Notepad (pid 2732) still ran at 15:50.

Result: PASS. The child got no stack of old messages after the unlock. The start message from before the first lock still shows after the unlock, also after the end of the break. Windows keeps that message over the lock, and the service cannot close it (design D3, follow-up issue).

![Unlock during the fallback lock: the start message from before the lock](img/2026-12-03-vm102-fallback-unlock-during-break.png)

![Unlock after the end: only the start message from before the lock](img/2026-12-03-vm102-fallback-unlock-after-end.png)

## Programs that ended

| Time | Program | Who ended it |
|---|---|---|
| 15:10:39 | `msedge.exe` (pid 6068) | The service: a Blocked Start at the first sign-in of `Kid` (default block of Edge). |

The operator (`nick`) ended `SystemSettings.exe` and `StartMenu.exe` after the first sign-in, as `docs/vm.md` says.

## Notes

- The `ret` key that dismisses the lock screen reached Notepad after some unlocks: Notepad got empty lines. It kept running.
- The Telegram delivery did not run (no bot, no parent). The unit tests check the alert text (`ResumeLockTextsTests`).
- The child's PC was not touched.
