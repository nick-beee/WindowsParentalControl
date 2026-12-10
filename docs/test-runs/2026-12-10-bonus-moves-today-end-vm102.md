# bonus-moves-today-end on VM 102 (2026-12-10)

This run checks the task 6.3 of the change `bonus-moves-today-end` on Windows 10 (VM 102), with the build of `main` at 182c7d3 (PR #172 and PR #173). It also checks the Compact Counter of `widget-break-countdown` with a moved end.

Result: PASS. One finding outside the expectations of 6.3 (see "Finding").

| Step | Result |
|---|---|
| 1. Approve a Grace Request of 30 minutes with the plain approve button | PASS. The end moved from 09:49 to 10:20 (the Fitting End). The child saw one message with the new end. The session did not lock at 09:49, and no program closed. |
| 2. +15 in the grant buttons near the new end | PASS. The end moved from 10:20 to 10:35. The answer was `{"success":true,"todayEnd":"10:35"}`, and the child saw "… +15 Minuten … bis 10:35 Uhr." |
| 3. A second POST of the same `resolve-request` | PASS. 409 `{"error":"already_resolved"}`. The bonus stayed 30, the exception row stayed the same, and no second message came. |
| 4. Compact Counter | PASS. "Pause in 5 Min." and "Heute noch 16:29" after the +15. "Heute noch" is the remaining Allowance Time, and the moved end caps it (04:20 at 10:30:40 with the end 10:35). |

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 102, Windows 10 22H2. VM 103 was stopped. Rolled back to `test-base-net10` and started at 09:30. |
| Build | 182c7d3, copied with `tar` as `scripts/vm-test.sh` does, installed with `scripts/vm/guest/deploy.ps1` (VmTest). The web admin shows v1.7.2. |
| Restricted User | `Kid` (`VmTool restrict Kid 60`): daily allowance 60 minutes, Schedule Window 00:00–23:59. The default Break Rule 45/10 was on. `Kid` signed in on the Proxmox console at 09:34 with a temporary password that was kept only in the scratchpad. The rollback restored the password. |
| Admin | `VmTool totp setup`. The local web admin ran in a browser (Playwright) on the Mac through an SSH tunnel to port 5050 of the VM. |
| Test program | `C:\Games\TestGame\TestGame.exe sound=off cpu=on`, started as `Kid` through a scheduled task: pid 3484 for the whole run. |
| After the run | VM 102 stopped and rolled back to `test-base-net10` at 10:37. Both VMs are stopped. |

## Step 1: the approval moves the end

At 09:39:59 `Kid` sent a Grace Request for 30 minutes through the widget ("Mehr Zeit wünschen", "+30 Minuten", the reason "Test 6.3"). The database had request 1, PENDING, for 2026-12-10.

![The request window after the send](img/2026-12-10-bonus-moves-today-end-vm102-1-request-sent.png)

At 09:40 a SQL update set the used minutes to 54 (6 minutes left) and `limits.schedule_end` to 09:49. The tick at 09:40:57 saw the end 09:49 before the approval. Without this tick the seen end is still 23:59, and the message has no end (the setup trap of the bedtime-extension run).

The card "Anfragen für mehr Zeit" showed one approve button, "Annehmen (bis 10:20)":

![The approve button with the end](img/2026-12-10-bonus-moves-today-end-vm102-2-approve-button.png)

One click at 09:42:04 gave:

```
schedule_exceptions: 1 | 1 | 2026-12-10 | 60 | 00:00 | 10:20 | 2026-12-10T09:42:04.8740546+01:00
usage: session used=56 bonus=30
grace_requests: 1 | APPROVED | 2026-12-10T09:42:04.8257375+01:00
event: 09:42:04  LOGIN Web Admin approved Request #1 (+30m, today until 10:20)
```

The Fitting End 10:20 is 09:42 + 4 minutes left + 30 minutes, rounded up to 5 minutes. The Break Plan of 34 minutes has no Break.

The child saw one Child Notice: "Super! Deine Eltern haben dir für heute +30 Minuten Bildschirmzeit gegeben, und heute darfst du bis 10:20 Uhr." The widget showed 00:00 – 10:20 at once.

![The approval message](img/2026-12-10-bonus-moves-today-end-vm102-3-approval-message.png)

The ticks after the approval sent no message of a later end: the log has no line "Today's end of Kid moved to …", and the console at 09:43:54 showed no second message.

At 09:50:30, after the old end 09:49, `query user` showed `kid console 1 Active`, TestGame pid 3484 ran, and the log had no lock line.

![After the old end](img/2026-12-10-bonus-moves-today-end-vm102-4-past-old-end.png)

## Step 3: the double POST

At 09:42:17 the same page sent a second `POST /api/admin/resolve-request` with `{"requestId":1,"action":"approve","minutes":30}`:

```
409 {"error":"already_resolved"}
```

After it: bonus 30 (not 60), the same exception row, one approval event, and no second message.

## Step 2: +15 near the new end

No SQL change was made between step 1 and step 2. At 10:13:46 the Compact Counter showed "Heute noch 02:10". The button "+15 Min." of the tile "Kid", and "OK" in the confirm dialog, gave at 10:14:23:

```
POST /api/admin/grant → {"success":true,"todayEnd":"10:35"}
event: 10:14:23  LOGIN Web Admin granted +15m bonus, today until 10:35
schedule_exceptions: 1 | 1 | 2026-12-10 | 60 | 00:00 | 10:35 | …
usage: session used=89 bonus=45
```

The child saw "Super! Deine Eltern haben dir für heute +15 Minuten Bildschirmzeit gegeben, und heute darfst du bis 10:35 Uhr."

![The +15 message and the Compact Counter](img/2026-12-10-bonus-moves-today-end-vm102-5-grant15-message.png)

The web admin showed the note of the result for 4 seconds only, so the screenshot 20 seconds later does not have it. The answer above (from the browser network log) names the end. The block "Heute" showed "Heute bis 10:35 Uhr", "verlängert", "sonst 09:49 Uhr":

![The web admin after the +15](img/2026-12-10-bonus-moves-today-end-vm102-6-web-admin-after-grant15.png)

Note: the first click at 10:13:56 did not reach the service, because the SSH tunnel had stopped (`ERR_CONNECTION_REFUSED` in the browser). The tunnel came back, and the second click at 10:14:23 is the grant above. The database has one grant of 15 minutes.

## Step 4: the Compact Counter

| Time | Counter | Check |
|---|---|---|
| 09:50:45 | "Heute noch 25:07", no Break row | The remaining Allowance Time (90 − used). The next Break was after the end of the time, so the counter has no Break row. |
| 10:14:28 | "Pause in 5 Min." (amber), "Heute noch 16:29" | 105 − 88.5 used. The 5-minute break warning came at 10:14:58, and the Break at 10:19:58: the Break row was correct. |
| 10:30:40 | "Heute noch 04:20" | The moved end 10:35 caps the remaining time (11 minutes of Allowance Time were left). |

![The counter without a Break row](img/2026-12-10-bonus-moves-today-end-vm102-7-counter-no-break.png)

## Finding: the Fitting End does not count a Break that is already near

The +15 at 10:14:23 gave the end 10:35. At that time 16.5 minutes of Allowance Time were left, and the continuous use was 39 minutes. The Fitting End counts the Breaks of a new Break Plan of the remaining 16 minutes: none. But the running cycle had a Break 5 minutes later, at about 45 minutes of continuous use:

```
2026-12-10 10:19:58.065 [INF] Break of Kid starts: 10 min until 10:29
2026-12-10 10:20:03.127 [INF] Session 1 (Kid) locked: Break until 10:29 - workstation locked
2026-12-10 10:30:03.268 [INF] Break of Kid ended (elapsed)
2026-12-10 10:30:26.733 [INF] Session 1 (Kid) unlocked
2026-12-10 10:35:03.329 [INF] Outside allowed schedule for Kid (allowed "00:00:00.0000000"-"10:35:00.0000000")
2026-12-10 10:35:08.435 [INF] Session 1 (Kid) locked: Outside allowed schedule - workstation locked
```

At the lock at 10:35 `VmTool usage Kid` gave `used=98 bonus=45`: 7 of the 105 minutes were not usable. The code follows the spec ("plus the Breaks of the Break Plan of that time", `TodayEnd.FittingEnd`), so this is not a defect of the implementation against 6.3. It is a gap of the rule: the Fitting End does not use the continuous use of the running cycle. A follow-up change can add the Break that the current cycle reaches before the time ends.

Side note: at 10:14:45 `GET /api/admin/breaks` gave `breakPointMinutes` 41, and the tile of the web admin showed "Nächste Pause in 2 Min.". The Break came about 3 minutes later than that. The Compact Counter ("Pause in 5 Min.") and the break warnings were correct.

![After the Break: the end caps the time](img/2026-12-10-bonus-moves-today-end-vm102-8-after-break.png)

## No program closed

TestGame ran with the pid 3484 from 09:36 to the end of the run, also through the Break lock and the lock at 10:35. The only "Closed" lines of the service log are Blocked Starts of Edge at the first sign-in (09:34:04), which the block list closes at their start. The log has no line with "kill" or "terminate".

Not covered in this run: Server Mode, the Telegram cards, the Admin app, and Windows 11.
