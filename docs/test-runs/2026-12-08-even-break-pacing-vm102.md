# even-break-pacing on VM 102 (2026-12-08)

This run checks the tasks 6.2 and 6.3 of the change `even-break-pacing` on Windows 10 (VM 102). The self-check used the branch `t3/even-break-pacing-build` at ed58f90. The console run used 368dca7, the head that merged as 4376213 (#157).

Result:

- 6.2 passes. `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED`, and the Domain tests passed 2421 of 2421 (ed58f90). The fix commit 368dca7 changed only the category plan basis. CI ran the same checks on it: `ALL ASSERTIONS PASSED`, Domain 2423 of 2423.
- 6.3 step 1 passes. `GET /api/admin/breaks` gave `todayPlan` `{"blocks":2,"blockMinutes":15,"breaks":1,"playMinutes":30}`.
- 6.3 step 2 passes, with one note. The 5-minute break warning came after 10 minutes of use, and the Break with the Enforced Workstation Lock came after 15 minutes. The console did not show the Break message "für 5 Minuten gesperrt": the 15-minute warning of the Allowance Time came in the same tick and was on top (see the note below).
- 6.3 step 3 passes. The second block ran 15 minutes with no break warning and no Break. Only the warnings of the Allowance Time came (5 and 1 minute). Then the Allowance Time ended (30/30) and locked the session.
- 6.3 step 4 passes. The service closed no program of `Kid` because of the Break or the Allowance Time. Notepad ran for the whole run.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 102, Windows 10 22H2. VM 103 was stopped. Rolled back to `test-base-net10` before the install. |
| Build | 368dca7, copied with `tar` as `scripts/vm-test.sh` does. `scripts/vm/guest/deploy.ps1` installed the build (VmTest) at 10:48. |
| Restricted User | `Kid` (`VmTool restrict Kid 30`): daily allowance 30 minutes, Schedule Window 00:00 to 23:59 (no cap), no use today before the test. |
| Break Rule | 20/5 through `PUT /api/admin/breaks/1` at 10:49:09 (the minimum M is 5, so 20/2 of the request is not possible). The response had the plan of step 1. |
| Test program | Notepad, started as `Kid` through a scheduled task with `/ru Kid /it` at about 11:01. |
| Console | `Kid` signed in on the Proxmox console at 10:59 with a temporary password (`net user`, kept only in the scratchpad and deleted after the run). The secret card got no answer. The rollback restores the password. |
| Watch | A script on the Mac read `GET /api/admin/breaks`, the Notepad process and `query user` every 50 seconds and took a console screenshot each time. |
| After the run | VM 102 stopped and rolled back to `test-base-net10` at 11:39. VM 103 stayed stopped. |

## Step 1: the plan

`GET /api/admin/breaks` before the first minute of use:

```json
{"userId":1,"username":"Kid","enabled":true,"useMinutes":20,"breakMinutes":5,"continuousUseMinutes":0,"breakEndsAt":null,"breakPointMinutes":20,"todayPlan":{"blocks":2,"blockMinutes":15,"breaks":1,"playMinutes":30}}
```

At 11:01:30, after 1 minute of use, `breakPointMinutes` was 15. Before the first minute of use the service has no stored Break Point, so the field shows N (20).

## Step 2: warning and Break of the first block

Service log:

```
2026-12-08 11:10:32.998 [INF] Dispatched the 5m break warning to Kid on session 1
2026-12-08 11:14:33.068 [INF] Dispatched the 1m break warning to Kid on session 1
2026-12-08 11:15:33.087 [INF] Dispatched 15m warning to Kid on session 1
2026-12-08 11:15:33.089 [INF] Break of Kid starts: 5 min until 11:20
2026-12-08 11:16:08.165 [INF] Session 1 (Kid) locked: Break until 11:20 - workstation locked
2026-12-08 11:21:08.566 [INF] Break of Kid ended (elapsed)
2026-12-08 11:21:13.699 [INF] Session 1 (Kid) unlocked
```

![The 5-minute break warning at 11:10](img/2026-12-08-even-break-pacing-vm102-warning.png)

![11:15: the 15-minute warning of the Allowance Time at the start of the Break](img/2026-12-08-even-break-pacing-vm102-break-start.png)

![The locked session during the Break](img/2026-12-08-even-break-pacing-vm102-locked.png)

Note: with an even plan, the Break of the first block starts when the remaining Allowance Time is 15 minutes. So the 15-minute warning of the Allowance Time and the Break message come in the same tick. The screenshot at 11:15:48 shows the 15-minute warning; the Break message was not visible. The lock came 35 seconds after the start of the Break. This change does not change the messages. This run did not check the text of the Break message.

## Step 3: the second block

`Kid` unlocked the session on the console at 11:21. The widget showed 14:49 left, and Notepad was still open.

![After the unlock at 11:21](img/2026-12-08-even-break-pacing-vm102-after-unlock.png)

The watch showed `breakPointMinutes` 15 from 11:22:33 on (the remaining Allowance Time; the end margin of 5 minutes stops a Break and its warnings). Service log:

```
2026-12-08 11:32:08.738 [INF] Dispatched 5m warning to Kid on session 1
2026-12-08 11:36:08.767 [INF] Dispatched 1m warning to Kid on session 1
2026-12-08 11:37:08.786 [INF] Daily limit reached for Kid (30/30 min, bonus: 0 min)
2026-12-08 11:37:13.873 [INF] Session 1 (Kid) locked: Daily limit reached - workstation locked
```

The log has no break warning and no Break after 11:21.

## Step 4: no program closed

The watch found one `notepad.exe` at each of the 44 reads from 11:01 to 11:37. After the Allowance Time lock, `tasklist` showed `notepad.exe` with pid 7536. The service log has no "Closed" line for a program of `Kid` after the Break or the limit. The only "Closed" lines are for the Blocked Start of Edge at the sign-in at 10:59:55, which the block list closes at its start.
