# bedtime-extension on VM 102 (2026-12-08)

This run checks the tasks 6.1 to 6.7 of the change `bedtime-extension` on Windows 10 (VM 102). The self-check used the branch `feat/bedtime-extension` at 40437bf, and again at the end of the run on the final head (see "Final self-check"). The console run started with the build of 40437bf. The fixes of 6.3 and 6.4 went onto the VM at 21:05, 21:34, 21:47 and 22:02.

Result:

- 6.1 passes. `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED` (with the new block "Today overrides (bedtime-extension)"), and the Domain tests passed 2483 of 2483 (40437bf). The run before it failed in the shared Admin API cases: the PC sends `fitEnd` in the request items of the dashboard, and the cases did not have the key. 40437bf added it.
- 6.2 passes. "+30 Min." in the block "Heute" moved today's end from 20:59 to 21:29. The child saw "Heute darfst du länger: bis 21:29 Uhr.", and the session did not lock at the old end. The first try had no message because of the test setup (see 6.2).
- 6.3 passes after a fix. "Pausen heute aus" ended a running Break at once, and no Break came in 11 minutes of use. But the child did not see the breaks-off message: Windows did not show it in the locked session. b7af4f8 holds the message and sends it in the first tick after the unlock. The last try showed it 57 seconds after the unlock.
- 6.4 passes after a fix. "Pausen heute aus" ended a running Category Break of Games, and the suspended test game resumed at once with the same pid. The child also got the end message of the Category Break, against design D5. 4f2b303 removes it; the check at 22:00 showed no end message.
- 6.5 passes. After a service restart, `GET /api/admin/breaks` showed `offToday` true, and no Break came.
- 6.6 passes. At the day change of the Control Time Zone, the service logged "Breaks Off Today of Kid: on again" and sent no message. `offToday` became false, and the Break Rule applied again from 0.
- 6.7 passes. The request card showed "+30 Min. und bis 22:05 Uhr". One click gave 30 Bonus Minutes and the end 22:05, and the child saw one message with both.
- The service closed no program of `Kid` because of a Break, a Category Break or Breaks Off Today. The test game ran with the pid 9108 for the whole run. The only "Closed" lines are Blocked Starts of Edge (a click on the taskbar), which the block list closes at their start.

All times are local time (CET, UTC+1), except where a line names the Control Time Zone.

Not covered live in this run:

- Server Mode end to end (the server command, the Policy Revision, the PC ends the Break). The xUnit tests of the server (`TodayServerTests`) and the Windows checks (`TodayChecks`: a revision with `BreaksOffDate`) cover it.
- Windows 11. The finding of the locked session (no session message) comes from Windows 10 only.

## Setup

| Item | Value |
|---|---|
| VM | VM 102, Windows 10 22H2. VM 103 was stopped. Rolled back to `test-base-net10` before the run. |
| Build | `scripts/vm-test.sh` copied the tree (40437bf). `scripts/vm/guest/deploy.ps1` installed the build (VmTest) at 20:22. At 21:05 it installed the files of 8985fe7 (the restart of 6.5). |
| Restricted User | `Kid` (`VmTool restrict Kid 60`): daily allowance 60 minutes, Schedule Window 00:00 to 23:59. The default Break Rule 45/10 was on. |
| Admin | `VmTool totp setup`. The local web admin ran in a browser on the Mac through an SSH tunnel to port 5050 of the VM. |
| Test program | `TestGame` (`sound=off cpu=on`) in `C:\Games\TestGame`, started as `Kid` through a scheduled task with `/ru Kid /it`. The App Rule `TestGame.exe` → Games came through `POST /api/admin/app-rules` (a folder rule that `VmTool` wrote into the database did not reach the cache of the running service). |
| Console | `Kid` signed in on the Proxmox console at 20:23 with a temporary password (`net user`, kept only in the scratchpad). The rollback restores the password. |
| After the run | `ControlTimeZone` set back to `W. Europe Standard Time`. VM 102 stopped and rolled back to `test-base-net10` at 22:15, then the final `scripts/vm-test.sh`, then stopped and rolled back again. VM 103 stayed stopped. |

## 6.7: the approval with a later end

Setup at 20:24: today's end 20:34 (`limits.schedule_end`), and a pending Grace Request of `Kid` for 30 minutes (`VmTool grace Kid 30`). The remaining Allowance Time was 59 minutes, so the bonus did not fit before 20:34.

The card "Anfragen für mehr Zeit" showed the extra button with the Fitting End:

![The extra button "+30 Min. und bis 22:05 Uhr"](img/2026-12-08-bedtime-extension-vm102-fit-end.png)

The Fitting End 22:05 is 20:25 + 59 + 30 minutes + one Break of 10 minutes of the default rule 45/10, rounded up to 5 minutes. One click at 20:25:20 gave:

```
schedule_exceptions: 1 | 1 | 2026-12-08 | 60 | 00:00 | 22:05 | 2026-12-08T20:25:20.0698812+01:00
usage: session used=1 bonus=30
grace_requests: 1 | APPROVED
```

The child saw one message with the minutes and the end, and the widget showed 1:28:30 and 00:00 – 22:05. No second message for the end came at the next tick.

![The approval message](img/2026-12-08-bedtime-extension-vm102-approval-message.png)

## 6.2: bedtime +30

At 20:25:51 a SQL update set the end of the exception to 20:29 (4 minutes ahead). At 20:26:05 "+30 Min." in the block "Heute" of the tile moved the end to 20:59. The widget showed 00:00 – 20:59 at once, but no message came.

Cause (test setup, not a defect): the approval of 6.7 had given the service the seen end 22:05. The SQL update moved the end earlier between two ticks, so the tick saw 20:59 after 22:05, and an earlier end gives no message (design D7). The tick at 20:26:51 then stored 20:59 as the seen end.

Second try at 20:29:21: "+30 Min." moved the end from 20:59 to 21:29. The old end 20:29 passed with no lock (`query user`: `kid console Active`).

```
2026-12-08 20:29:21.492 [INF] Web Admin moved today's end of Kid to "21:29:00.0000000"
2026-12-08 20:29:51.913 [INF] Today's end of Kid moved to "21:29:00.0000000"; message sent
```

![The bedtime message](img/2026-12-08-bedtime-extension-vm102-bedtime-message.png)

At 20:30:42 "Kein Ende heute" moved the end to 23:59. The block showed "Heute bis 23:59 Uhr", "verlängert", "sonst 20:34 Uhr", and the three bedtime buttons were off.

The log showed the end as the raw value (`"21:29:00.0000000"`). c7b7906 logs it as `HH:mm`.

## 6.4: Category Break and Breaks Off Today

The Category Break Rule of Games was 10/5 (`PUT /api/admin/category-breaks/1/Games`), and the Break Rule was off for this step, so that no Break of the session came at the same time.

```
2026-12-08 20:51:52.314 [INF] Category Break "Games" of Kid starts: 5 min until 20:56
2026-12-08 20:52:02.829 [INF] Suspended C:\Games\TestGame\TestGame.exe (pid 9108, "Games", "CategoryBreak") of Kid
2026-12-08 20:52:10.419 [INF] Breaks Off Today of Kid: off today
2026-12-08 20:52:10.424 [INF] Category Break "Games" of Kid ended (rule off, suspended a process: true)
2026-12-08 20:52:10.425 [INF] Web Admin set Breaks Off Today of Kid to true
2026-12-08 20:52:10.432 [INF] Resumed C:\Games\TestGame\TestGame.exe (pid 9108, "Games"): Category Break ended ("Ok")
```

`state.ps1` showed `TestGame pid=9108 threads=5 suspended=5` at 20:52:03 and `suspended=0` at 20:52:11. The clock of the game ran again (00:22:16, then 00:22:17).

![The running Category Break at 20:52, before the click](img/2026-12-08-bedtime-extension-vm102-category-break.png)

![The breaks-off message](img/2026-12-08-bedtime-extension-vm102-breaks-off-message.png)

![The game runs again](img/2026-12-08-bedtime-extension-vm102-game-resumed.png)

Finding: the child saw three messages: the Category Break message (still open from 20:51), the breaks-off message and the end message of the Category Break ("Die Pause für Spiele ist vorbei. Deine Programme laufen weiter."). Design D5 says that the child gets the message of D8, not the end message of a Break. Fix 4f2b303: `CategoryBreakEnforcer` sends no end message if the rule is off because of Breaks Off Today. See "Re-check of the fixes" below.

At 20:53:06 "Pausen wieder an" cleared the day ("Breaks Off Today of Kid: on again").

## 6.3: Break and Breaks Off Today

The Break Rule was 10/5 from 20:53:15, and the Category Break Rule of Games was off.

```
2026-12-08 20:56:52.406 [INF] Dispatched the 5m break warning to Kid on session 1
2026-12-08 21:00:52.420 [INF] Dispatched the 1m break warning to Kid on session 1
2026-12-08 21:01:52.430 [INF] Break of Kid starts: 5 min until 21:06
2026-12-08 21:01:57.514 [INF] Session 1 (Kid) locked: Break until 21:06 - workstation locked
2026-12-08 21:03:49.052 [INF] Break of Kid ended (rule off)
2026-12-08 21:03:49.052 [INF] Breaks Off Today of Kid: off today
2026-12-08 21:03:49.054 [INF] Web Admin set Breaks Off Today of Kid to true
2026-12-08 21:04:14.409 [INF] Session 1 (Kid) unlocked
```

The Break ended 2 minutes early, and the session stayed locked until `Kid` unlocked it (hard rule). `GET /api/admin/breaks` gave `"breakEndsAt":null` and `"offToday":true`. The test game ran on.

Finding: after the unlock at 21:04:14 the console showed no breaks-off message. The service sent it at 21:03:49, while the session was locked. See "Re-check of the fixes" below for the cause and the fix.

From 21:05:56 to 21:17:14 `Kid` used the PC for 11 minutes (`session used` 38 → 49). The log has no break warning and no Break in that time, and `continuousUseMinutes` stayed 0.

## 6.5: restart with Breaks Off Today

At 21:05:14 `deploy.ps1` stopped the service and started the new build at 21:05:35.

```
2026-12-08 21:05:35.696 [INF] Break state of Kid at the service start: BreakState { ContinuousUseMinutes = 0, ..., HasBreak = False } (unlocked session: true, ...)
```

`GET /api/admin/breaks` after the start: `"enabled":true,"useMinutes":10,"breakMinutes":5,"continuousUseMinutes":0,"breakEndsAt":null,"breakPointMinutes":10,"todayPlan":null,"offToday":true`. No Break came until the day change (see 6.3).

## 6.6: day change

At 21:17:41 the admin-only value `ControlTimeZone` became `Iran Standard Time` (UTC+03:30, 23:47 there), and the service restarted:

```
2026-12-08 21:17:51.731 [INF] Control Time Zone: Iran Standard Time ((UTC+03:30) Tehran)
```

`offToday` was still true (the date in Tehran was still 2026-12-08). At the day change:

```
2026-12-08 21:29:52.205 [INF] Outside allowed schedule for Kid (allowed "00:00:00.0000000"-"23:59:00.0000000")
2026-12-08 21:29:57.341 [INF] Session 1 (Kid) locked: Outside allowed schedule - workstation locked
2026-12-08 21:30:57.363 [INF] Breaks Off Today of Kid: on again
2026-12-08 21:30:57.369 [INF] Foreground history of "2026-12-09": 0 stored exe paths restored, 6 rows of older days deleted
```

At 21:31:12 `GET /api/admin/breaks` gave `"continuousUseMinutes":0,"breakPointMinutes":10,"todayPlan":{"blocks":6,"blockMinutes":10,"breaks":5,"playMinutes":60},"offToday":false`. The service sent no message at the day change.

Note: the end "Kein Ende heute" is 23:59, so the last minute of the day (23:59 in Tehran) locked the session. This is the existing cap of a Schedule Window at 23:59 (no window over midnight), not a part of this change; the release note names it.

The Break Rule 10/5 applied again from 0 in the new day: the 5-minute warning came at 21:39:08 and the Break at 21:44:08 (`Break of Kid starts: 5 min until 00:19`, Tehran time).

## Re-check of the fixes

Four tries of the breaks-off message after a Break:

| Try | Build | Result |
|---|---|---|
| 21:03:49 | The message with a timeout of 20 s. | Not visible after the unlock at 21:04:14. |
| 21:44:54 | 8985fe7: no timeout if a Break ran. | Not visible after the unlock at 21:45:47. So Windows does not show a session message in a locked session; the timeout was not the cause. |
| 22:00:30 | 5a3ce79: the message waits and goes out at the unlock event. | Not visible after the unlock at 22:01:23 (an Open-Shell window opened at the same time). That build did not log the send, so the cause is not confirmed. b7af4f8 moves the send to the tick and logs it. |
| 22:13:05 | b7af4f8: the message waits for the first tick with an unlocked session. | Shown at 22:14:50, 57 seconds after the unlock at 22:13:53. |

```
2026-12-08 22:12:45.657 [INF] Break of Kid starts: 5 min until 00:47
2026-12-08 22:12:50.754 [INF] Session 1 (Kid) locked: Break until 00:47 - workstation locked
2026-12-08 22:13:05.279 [INF] Break of Kid ended (rule off)
2026-12-08 22:13:05.279 [INF] Breaks Off Today of Kid: off today
2026-12-08 22:13:05.279 [INF] Breaks Off Today message to Kid waits for the unlock
2026-12-08 22:13:53.632 [INF] Session 1 (Kid) unlocked
2026-12-08 22:14:50.806 [INF] Breaks Off Today message to Kid sent after the unlock
```

![The breaks-off message after the unlock](img/2026-12-08-bedtime-extension-vm102-breaks-off-after-unlock.png)

The try at 22:00:30 also re-checked 4f2b303. The Category Break Rule of Games was 10/10 and the Break Rule 15/5, and both Breaks ran. Both ended, the game resumed, and the log and the console had no end message of the Category Break.

```
2026-12-08 22:00:30.141 [INF] Break of Kid ended (rule off)
2026-12-08 22:00:30.142 [INF] Breaks Off Today message to Kid waits for the unlock
2026-12-08 22:00:30.145 [INF] Category Break "Games" of Kid ended (rule off, suspended a process: true)
2026-12-08 22:00:30.161 [INF] Resumed C:\Games\TestGame\TestGame.exe (pid 9108, "Games"): Category Break ended ("Ok")
```

"Pausen wieder an" at 21:47 showed "Die Pausen gelten heute wieder." in the unlocked session:

![The message of breaks on again](img/2026-12-08-bedtime-extension-vm102-breaks-on-message.png)

Limit: the message waits only after a Break that the service ended. If the child locked the session for another reason, the message goes out at once, and Windows does not show it.

## Final self-check

After the console run, VM 102 went back to `test-base-net10`, and `scripts/vm-test.sh` ran on the head b7af4f8 (with the fixes): `ALL ASSERTIONS PASSED`, and the Domain tests passed 2483 of 2483. Then VM 102 stopped and went back to `test-base-net10` again at 22:18. The temporary password of `Kid` is gone with the rollback and from the scratchpad.

