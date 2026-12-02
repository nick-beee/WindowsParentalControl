# Foreground history and sign-out checks on VM 102 (2026-12-02)

This run checks the fix of #133 (PR #139, branch `fix/foreground-history-restart` at 9f2f82a) and the sign-out during a Games Category Break of #135 on Windows 10 (VM 102). Check 1 repeats task 8.9 of `category-breaks`. Checks 2 and 3 repeat task 8.5 with a WordPad that `Kid` started from the own shell. Check 3 answers the open question of #135: does the Session Agent resume a Suspended App at the sign-out when the service refuses the Session End Hold?

Result:

- Check 1 (8.9, #133): PASS. After a service restart, the service suspended the minimized game again 10.8 s after the start. A Games program that was never in front stayed unsuspended.
- Check 2 (8.5, granted hold): PASS. WordPad came back, blocked the sign-out and asked to save. After the hold, the service suspended it again 10.5 s after the end of the hold.
- Check 3 (refused hold): PASS, three times. The Session Agent resumed WordPad 6 ms to 7 ms after `WM_QUERYENDSESSION`. WordPad blocked the sign-out, asked to save and kept its text. The service suspended it again 10.5 s after the end of each Session End Guard.
- Check 4 (`SaveGame.exe`, granted hold): PASS. `SaveGame.exe` cancelled the close and blocked the sign-out. It did not die. The service suspended it again 10.5 s after the end of the hold.

The run did not repeat the loss of WordPad of the record `2026-12-02-category-breaks-vm102.md` (8.5, second try). See "Findings".

The run found no violation of the hard rule. The service closed or killed no program of `Kid` because of a limit or a Category Break. The only close lines are four Blocked Starts of `msedge.exe` at the first sign-in of `Kid` (19:30:17, default block of Edge). At each sign-out, Windows ended the programs that did not object (`TestGame.exe`, `Other.exe`, `Tray.exe`, `Homework.exe`). This is normal Windows behaviour (see the findings of the experiment without Parental Control below).

All times are local time (CET, UTC+1). The service log, the agent log and the watcher use the clock of the VM.

## Setup

| Item | Value |
|---|---|
| VM | VM 102, Windows 10 22H2. VM 103 was stopped. Rolled back to `test-base-net10` and started at 19:26:43. No sound card. |
| Build | `fix/foreground-history-restart` at 9f2f82a. `scripts/vm-test.sh` copied it and ran the tests (19:27:09–19:28:28). `scripts/vm/guest/deploy.ps1` installed it (VmTest, framework-dependent) at 19:28:33–19:29:03. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`, Allowance Time 300 minutes, 00:00–23:59). |
| Rules | Added through the admin API at 19:30:49: folder rule 37 `C:\Games\` → Games, file rule 38 `Homework.exe` → Study, folder rule 39 `C:\Program Files\Windows NT\Accessories\` → Games (for WordPad). |
| Break Rules | The session Break Rule of `Kid` was turned off at 19:30:50. The Games Category Break Rule was set to on, N = 10, M = 5 at 19:30:50. Before check 2 it was set to N = 10, M = 30 (19:46:40), so that checks 2, 3 and 4 fit in one break. |
| Shorter play phases | The run set `play_minutes` of `category_break_state` with `VmTool sql`: to 8 at 19:34:29 (check 1) and to 9 at about 19:46:30 (checks 2 to 4). So the breaks started after 2 and 1 counted minutes. |
| Test programs | `TestGame.exe` (`C:\Games\TestGame`, `cpu=on sound=off`) and `Other.exe` (a TestGame copy, `C:\Games\Other`) in Games. `Tray.exe` (a TestGame copy, `C:\Games\Tray`, started hidden) in Games. `Homework.exe` (`C:\Study\Homework`) in Study. These started as `Kid` through a scheduled task with `/ru Kid /it`. WordPad and `SaveGame.exe` (`C:\Games\SaveGame`, the test program of the earlier record: it cancels `FormClosing` for `CloseReason.WindowsShutDown`) started from the shell of `Kid` (Win+R on the console). Their parent was `explorer.exe` (pid 7272). |
| Console | `Kid` signed in on the Proxmox console at 19:30:14 with a temporary password (`net user`, kept only in the scratchpad). The sign-outs used Ctrl+Alt+Del → "Sign out" on the console. |
| Watcher | A PowerShell script as `nick` over SSH held a handle to the watched process. It logged each change of the thread count and of the suspended threads, and the exit time and exit code. |
| After the run | See "After the run". |

## Tests

`scripts/vm-test.sh` (19:27:09–19:28:28): "✅ Foreground history survives a service restart (#133) Passed.", "🎉 ALL ASSERTIONS PASSED SUCCESSFULLY!" and Domain tests "Passed! - Failed: 0, Passed: 2301".

## Check 1: service restart during a Games Category Break (8.9, #133)

1. `Other.exe` (pid 10188) started minimized at 19:32:39, `Homework.exe` (pid 2632) at 19:32:41, and `TestGame.exe` (pid 2248) at 19:32:46. `front.ps1` brought `TestGame.exe` to the front.
2. `Tray.exe` (pid 7400) started hidden at 19:34:17. At 19:34:24 `foreground_history` had `C:\Games\TestGame\TestGame.exe` and `C:\Games\Other\Other.exe`, but not `Tray.exe`. `Other.exe` is in the table because a minimized start activates the window one time. So `Tray.exe` is the control for "never in front".
3. 19:36:59.646 "Category Break "Games" of Kid starts: 5 min until 19:41". 19:37:10.165 "Suspended C:\Games\Other\Other.exe (pid 10188 …)", 19:37:10.167 "Suspended C:\Games\TestGame\TestGame.exe (pid 2248 …)". `Tray.exe` had 0 suspended threads. `front.ps1` then brought `Homework.exe` to the front. The game stayed minimized.
4. The operator stopped the service at 19:37:28.9 (`sc stop`). 19:37:28.967 "Resumed C:\Games\TestGame\TestGame.exe (pid 2248, "Games"): service stop ("Ok")". At 19:37:30.2 the game had 0 suspended threads. `sc start` at about 19:37:30.2.
5. 19:37:30.766 "Process start watcher started" (the first line of the new run).
6. 19:37:30.929 "Foreground history of "2026-12-02": 9 stored exe paths restored, 0 rows of older days deleted".
7. 19:37:31.033 "Category Break state "Games" of Kid at the service start: CategoryBreakState { PlayMinutes = 10, … BreakEndsUtc = 02/12/2026 18:41:59, SuspendedAny = True, … HasBreak = True }".
8. 19:37:31.098 "Pending suspension of C:\Games\TestGame\TestGame.exe (pid 2248, "Games", "CategoryBreak"): suspend in 10 s". 19:37:41.557 "Suspended C:\Games\TestGame\TestGame.exe (pid 2248, "Games", "CategoryBreak") of Kid". This is 10.8 s after the first line of the new run. `Other.exe` was suspended at 19:37:41.555.
9. At 19:38:49 `TestGame.exe` and `Other.exe` had 7 of 7 threads suspended. `Homework.exe` was in front and ran (screenshot below). `Tray.exe` had 0 suspended threads.
10. `Tray.exe` was never suspended. Its CPU time grew from 10.89 s (19:37:14) to 16.56 s (19:38:49) and 30.19 s (19:42:36).
11. 19:42:31.272 "Category Break "Games" of Kid ended (elapsed, suspended a process: true)". 19:42:31.289 "Resumed C:\Games\TestGame\TestGame.exe (pid 2248, "Games"): Category Break ended ("Ok")".

Result: PASS. The spec asks for a suspension again within 70 seconds after the restart. The service suspended the minimized game 10.8 s after its start. It did not suspend the Games program that was never in front.

![After the restart: Homework in front, the game is paused](img/2026-12-02-fg-signout-vm102-restart.png)

## Check 2: sign-out with a granted Session End Hold (8.5, #135)

1. WordPad (pid 8088) started at 19:42:53 through Win+R. `Kid` typed "unsaved game state".
2. 19:47:31.342 "Category Break "Games" of Kid starts: 30 min until 20:17". 19:47:41.857 "Suspended C:\Program Files\Windows NT\Accessories\wordpad.exe (pid 8088, "Games", "CategoryBreak") of Kid". `TestGame.exe` and `Other.exe` were suspended in the same tick.
3. `Kid` selected Ctrl+Alt+Del → "Sign out". The agent log:

   | Time | Agent line |
   |---|---|
   | 19:48:29.282 | WPF SessionEnding "Logoff": the hidden window got the query already false |
   | 19:48:29.287 | WM_QUERYENDSESSION lParam=0x80000000: "Logoff" |
   | 19:48:29.294 | Resumed pid 10188 for the session end: "Ok" |
   | 19:48:29.296 | Resumed pid 2248 for the session end: "Ok" |
   | 19:48:29.298 | Resumed pid 8088 for the session end: "Ok" |
   | 19:48:29.303 | Session end request sent through the channel: true |

4. The service log:

   | Time | Service line |
   |---|---|
   | 19:48:29.305 | Lock Deferral started for Kid (session 1, agent logoff, trusted false) for 75 s |
   | 19:48:29.308 | Session end hold started for Kid (session 1, agent logoff, trusted false) for 60 s |
   | 19:48:29.312 | Resumed C:\Program Files\Windows NT\Accessories\wordpad.exe (pid 8088, "Games") for the session end: "Ok" |
   | 19:48:29.313 | Session end request of the agent in session 1 (Kid): "Granted" |

5. The watcher saw 0 suspended threads at 19:48:29.350.
6. Windows showed "Closing 2 apps and signing out" with WordPad "This app is preventing you from signing out" (screenshot below). The operator selected "Cancel". WordPad asked "Do you want to save changes to Document?". The operator selected "Cancel". WordPad kept its text. `TestGame.exe`, `Other.exe`, `Tray.exe` and `Homework.exe` did not exist any more: Windows ended them at the sign-out.
7. 19:49:29.804 "Session end hold of Kid (session 1) ended without the end of the session; alert true". 19:49:29.816 "Pending suspension of … wordpad.exe (pid 8088 …) again: suspend in 10 s". 19:49:40.305 "Suspended … wordpad.exe (pid 8088, "Games", "CategoryBreak") of Kid again". The watcher saw 4 of 4 threads suspended at 19:49:40.364.

Result: PASS. WordPad came back for the end of the session, blocked the sign-out and asked to save. The service suspended it again 10.5 s after the end of the hold (8.5 asks for 20 s).

![Granted hold: WordPad blocks the sign-out](img/2026-12-02-fg-signout-vm102-granted-hold.png)

## Check 3: sign-out with a refused Session End Hold (#135)

The question: the service does not resume anything when it refuses a hold (the `Refused` branch of `CategoryEnforcer.ResumeSessionForEnd` returns before its resume loop). Does the Session Agent resume the Suspended App in its `WM_QUERYENDSESSION` handler, and how fast?

First try, 1 min 48 s after the hold of check 2:

1. WordPad (pid 8088) was suspended since 19:49:40. The agent of the sign-out (pid 4572) started at 19:49:31, so it had made status polls (every 5 s) after the suspension.
2. `Kid` selected Ctrl+Alt+Del → "Sign out". The agent log:

   | Time | Agent line |
   |---|---|
   | 19:50:17.485 | WPF SessionEnding "Logoff": the hidden window got the query already false |
   | 19:50:17.512 | WM_QUERYENDSESSION lParam=0x80000000: "Logoff" |
   | 19:50:17.518 | Resumed pid 8088 for the session end: "Ok" |
   | 19:50:17.523 | Session end request sent through the channel: true |

3. The service log:

   | Time | Service line |
   |---|---|
   | 19:50:17.522 | Lock Deferral started for Kid (session 1, agent logoff, trusted false) for 75 s |
   | 19:50:17.523 | Session end hold refused for Kid (session 1, agent logoff): an unconfirmed hold in the last 15 min |
   | 19:50:17.529 | Session end guard started for Kid (session 1) for 60 s, covers pids [8088] |
   | 19:50:17.529 | Session end request of the agent in session 1 (Kid): "Refused" |

4. The watcher saw 0 suspended threads at 19:50:17.544, 32 ms after the query.
5. Windows showed "Closing 1 app and signing out" with "Document - WordPad" "This app is preventing you from signing out" (screenshot below). The operator selected "Cancel". WordPad asked to save (screenshot below). The operator selected "Cancel". WordPad kept its text and did not exit.
6. 19:51:18.022 "Session end guard of session 1 ended by its time without the end of the session: the next guard of the user in 15 min is repeated". 19:51:28.525 "Suspended … wordpad.exe (pid 8088 …) of Kid again": 10.5 s later.

Second try, 3 min 32 s after the hold of check 2:

1. 19:52:01.100 "WM_QUERYENDSESSION lParam=0x80000000: "Logoff"". 19:52:01.107 "Resumed pid 8088 for the session end: "Ok"". 19:52:01.111 "Session end request sent through the channel: true".
2. 19:52:01.111 "Session end hold refused …". 19:52:01.112 "Session end guard started for Kid (session 1) for 60 s, covers pids [8088], repeated: an earlier guard in the last 15 min ended without the end of the session". 19:52:01.113 the parent alert went to the log only ("No Telegram chat configured; alert not sent: Parental Control: Kid auf WIN-VM1 hat immer wieder eine Abmeldung gestartet und nicht beendet. …").
3. The watcher saw 0 suspended threads at 19:52:01.208. WordPad blocked the sign-out and asked to save again. The operator selected "Cancel" two times.
4. 19:53:01.611 the guard ended. 19:53:12.115 "Suspended … wordpad.exe (pid 8088 …) of Kid again": 10.5 s later.

Third try, with `SaveGame.exe` (pid 6904, suspended since 19:54:41) beside WordPad:

1. Sign-out A: 19:56:55.191 "WM_QUERYENDSESSION …". 19:56:55.197 "Resumed pid 8088 …: "Ok"", 19:56:55.199 "Resumed pid 6904 …: "Ok"". 19:56:55.203 "Session end hold refused …". 19:56:55.204 "Session end guard started … covers pids [8088, 6904], repeated …". `SaveGame.exe` logged "19:56:55.233 FormClosing WindowsShutDown". Windows listed "SaveGame.exe (pid 6904) - unsaved" as "preventing you from signing out" and "Document - WordPad". The operator selected "Cancel" two times.
2. 19:58:06.202 the service suspended both programs again after the guard.
3. Sign-out B, 4.6 s after this suspension: 19:58:10.873 "WM_QUERYENDSESSION …". 19:58:10.879 "Resumed pid 8088 …: "Ok"", 19:58:10.881 "Resumed pid 6904 …: "Ok"". 19:58:10.885 "Session end hold refused …". The watcher saw 0 suspended threads in both programs at 19:58:10.970. `SaveGame.exe` logged "19:58:10.915 FormClosing WindowsShutDown". The same two programs blocked the sign-out. The operator selected "Cancel" two times.
4. 19:59:21.881 both programs suspended again, 10.5 s after the end of the guard (19:59:11.377).

Result: PASS. Answer: yes. The Session Agent resumed WordPad in its `WM_QUERYENDSESSION` handler, 6 ms to 7 ms after the query, in all four sign-outs. The resume came before the request to the service. WordPad did not die and kept its text. The watchers have no exit for pid 8088 or pid 6904. In the first two tries an agent ran that had made status polls after the suspension. Sign-out B of the third try came 4.6 s after the suspension, so a poll after the suspension is not shown. The resume worked because the suspension records stay during the hold and the guard, and agent 9380 (start 19:57:31) polled while they existed. See "Findings" for the time without a working agent.

![Refused hold: WordPad blocks the sign-out](img/2026-12-02-fg-signout-vm102-refused-hold.png)

![WordPad asks to save after the cancel](img/2026-12-02-fg-signout-vm102-save-prompt.png)

## Check 4: `SaveGame.exe` with a granted Session End Hold

The hold of check 2 started at 19:48:29, so the next hold could be granted after 20:03:29.

1. `SaveGame.exe` (pid 6904) started at 19:54:08 through Win+R (parent `explorer.exe`). 19:54:41.946 "Suspended C:\Games\SaveGame\SaveGame.exe (pid 6904, "Games", "CategoryBreak") of Kid". After check 3 both programs were suspended again since 19:59:21.
2. `Kid` signed out at 20:04:07. The agent log:

   | Time | Agent line |
   |---|---|
   | 20:04:07.646 | WPF SessionEnding "Logoff": the hidden window got the query already false |
   | 20:04:07.671 | WM_QUERYENDSESSION lParam=0x80000000: "Logoff" |
   | 20:04:07.678 | Resumed pid 8088 for the session end: "Ok" |
   | 20:04:07.681 | Resumed pid 6904 for the session end: "Ok" |
   | 20:04:07.685 | Session end request sent through the channel: true |

3. The service log: 20:04:07.685 "Session end hold started for Kid (session 1, agent logoff, trusted false) for 60 s". 20:04:07.691 "Resumed C:\Games\SaveGame\SaveGame.exe (pid 6904, "Games") for the session end: "Ok"". 20:04:07.691 "Session end request of the agent in session 1 (Kid): "Granted"".
4. `SaveGame.exe` logged "20:04:07.720 FormClosing WindowsShutDown" and cancelled the close. Windows listed "SaveGame.exe (pid 6904) - unsaved" as "preventing you from signing out", and "Document - WordPad". The operator selected "Cancel", then "Cancel" in the save question of WordPad.
5. 20:05:08.188 "Session end hold of Kid (session 1) ended without the end of the session; alert false" (the alert of the day went out at 19:49:29). 20:05:18.693 "Suspended C:\Games\SaveGame\SaveGame.exe (pid 6904, "Games", "CategoryBreak") of Kid again": 10.5 s later.

Result: PASS. In 8.5 of the earlier record (third try) Windows ended `SaveGame.exe` 8 s after its `FormClosing`. In this run it survived three sign-outs (19:56:55, 19:58:10, 20:04:07).

## Findings

- **The losses of the earlier record are not repeated, and their cause is still unknown.** In 8.5 of `2026-12-02-category-breaks-vm102.md`, WordPad (second try, refused hold) and `SaveGame.exe` (third try, granted hold) died at the sign-out. In this run WordPad and `SaveGame.exe` survived each sign-out. The agent of the earlier run cannot explain the WordPad loss: its service log has an agent (pid 4676) from 14:32:51 to 14:41:20, and "Session end request of the agent in session 1 (Kid): "Refused"" at 14:41:18.230. So the agent had run for more than 8 minutes, and WordPad was suspended 17 s before the sign-out (14:41:01). `SaveGame.exe` logged its own `FormClosing` at 14:54:05.211 after the resume of the service, so it was not suspended at that time. One common factor remains: in the earlier run a scheduled task (`/ru Kid /it`, parent `svchost.exe`) started both programs, and the service suspended and resumed them. In this run both started from the shell of `Kid` (parent `explorer.exe`). The experiment without Parental Control did not suspend a WordPad that a scheduled task started. The earlier run has no agent log.
- **After each sign-out there is a time without a working Session Agent.** WPF ends the agent at each sign-out, also at a cancelled one. The service started a new agent 2 s later (19:48:31 two agents, 19:50:19, 19:52:03, 19:56:57, 19:58:12, 20:04:09). These agents did not stay: the process list showed only the later agent. Some agents of the start check at hh:mm:31 did not stay either (19:50:31, 19:52:31). The agents that stayed started 36 s to 90 s after the sign-out (19:49:31, 19:51:31, 19:53:31, 19:57:31, 19:59:31). A new agent knows the Suspended Apps only after its first status poll (5 s).
- **This time can follow the suspension again.** The hold or the guard lasts 60 s, and the service suspends again 10.5 s after its end. After three sign-outs the suspension again came before the next agent that stayed: 19:51:28 (agent 19:51:31), 19:53:12 (agent 19:53:31), 19:59:21 (agent 19:59:31). A sign-out in this time, plus up to 5 s for the first poll, gets no local resume. If the service refuses the hold, it resumes nothing either. Then Windows ends a program with unsaved data (see the experiment below). The run did not test a sign-out in this time. This is a separate risk. It does not explain the losses of the earlier record (see the finding above).
- **The Session Probe ends at each sign-out.** 19:48:29.347, 19:50:17.557 and 19:52:01.143 "Session Probe of session 1 … ended without a request ("Other"), exit code 0x40010004". The service restarted it 1 s to 5 s later.
- **New threads in a suspended program.** The watcher and the service saw threads in a suspended program that were not suspended (WordPad: 4 threads, 2 suspended, at 19:47:55). The service logged "No Child Resume: TestGame.exe (pid 2248) of Kid looks resumed, but "NoGrowth" (CPU time +0 ms, at least 50 ms needed); suspended again" at 19:38:31, 19:38:37 and 19:38:41. Nobody resumed the game. The new threads come from outside the program. The cause is not confirmed. The service handled it correctly: no Child Resume, suspended again.
- **The message of the break on the Ctrl+Alt+Del screen.** At about 19:48:00 the start message of the break ("Pause für Spiele! … bis 20:17 Uhr …") showed on top of the Ctrl+Alt+Del screen. The operator selected "OK" before "Sign out".
- **The tick and the end time.** The break of check 1 ended at 19:42:31, 32 s after the stored end (19:41:59). The record of 8.9 saw up to 23 s.

## Experiment without Parental Control (earlier on 2026-12-02)

An earlier experiment on VM 102 (`test-base-net10`, no Parental Control) found:

- Task Scheduler does not end a task with `/it` at a sign-out.
- Programs that do not object (TestGame, Homework, an empty Notepad, an empty Paint) end at once at a sign-out, also if the user cancels it later. This is normal Windows.
- A WordPad with unsaved text that is still suspended about 5 s after the start of the sign-out is ended by Windows without a save question (exit code 0x40010004). A WordPad that is resumed within 1.5 s survives, blocks the sign-out and asks to save.

## After the run

- VM 102 stopped and rolled back to `test-base-net10` at 20:05:51. The rollback restores the password of `Kid`.
- The password file in the scratchpad is deleted. The SSH tunnel to `127.0.0.1:5050` is closed.

## Not run

- VM 103 (Windows 11). #135 asks for the same checks there.
- A sign-out in the time without a working agent (see "Findings").
- 8.5 again on this build with WordPad and `SaveGame.exe` started by a scheduled task (`/ru Kid /it`), with the agent log, for a granted hold and for a refused hold. This checks the common factor of the earlier losses.
- A completed sign-out ("Sign out anyway") during a break.
- The child's PC.
