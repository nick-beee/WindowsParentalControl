# widget-break-countdown on VM 103 and VM 102 (2026-12-09)

This run checks the tasks 4.2 and 4.3 of the change `widget-break-countdown`.

Result: PASS, after one fix.

- 4.2 passes. `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED` on VM 102 (624451a, Domain tests 2630 of 2630).
- 4.3 passes on VM 103 (Windows 11). The first start put the Compact Counter at the edge of the screen (5 px, not 16 px). The fix (see "Finding") put it 16 px from the edge after a restart of the agent.
- The service closed no program of `Kid`: the service log has no line with "kill", "terminate" or "closed program".

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM 102 | Windows 10 22H2, started for `scripts/vm-test.sh` only, then stopped. VM 103 was stopped. |
| VM 103 | Windows 11 Pro 26300, rolled back to `w11-base` and started at about 19:37. VM 102 was stopped. Console 1280×800. |
| Build | 624451a, then the fix of the first position from 19:56. Copied with `tar` as `scripts/vm-test.sh` does, installed with `scripts/vm/guest/deploy.ps1` (VmTest). |
| Restricted User | `Kid` (`VmTool restrict Kid 300`, Schedule Window 00:00–23:59). Break Rule on, 10 minutes of use, 5 minutes of break (`PUT /api/admin/breaks/1`). The Break Plan of the day: 30 blocks of 10 minutes. `Kid` signed in on the Proxmox console with a temporary password that was kept only in the scratchpad. The rollback restored the password. |
| Test program | `C:\Games\TestGame\TestGame.exe fullscreen=on sound=off`, started as `Kid` through a scheduled task. |
| Foreground probe | `fg-watch.ps1` as `Kid` for 40 s (`C:\Users\Public\fg-watch.txt`). |
| Mouse | A left-button drag through the QMP socket of the VM (20 steps of 50 ms), as `qclick.py` does for a click. |
| After the run | VM 103 stopped and rolled back to `w11-base` at about 20:03. Both VMs are stopped. |

## 4.3 on VM 103 (Windows 11)

| Step | Time | Result |
|---|---|---|
| 1. First start without widget.json | 19:41 | PASS. The Compact Counter at the top right in the card style of the Notice Overlay: "⏸ Pause in 10 Min." and "⏱ Heute noch 4:16:39" (the Schedule Window end 23:59 caps the remaining time). The card was 5 px from the right edge; see "Finding". ![Compact Counter](img/2026-12-09-break-countdown-1-counter.png) |
| 2. "+", "−", "+" | 19:42 | PASS. The big form shows all lines after the collapse and the expand: the label, the countdown, the Schedule Window, "Pause in 9 Min." and the request button. Nothing is cut. ![Big form](img/2026-12-09-break-countdown-2-big-form.png) |
| 3. Fullscreen game | 19:43 | PASS. Within 2 s the widget took the Fullscreen Layout: the Compact Counter (on one monitor, also after the child chose the big form) at the top right at 60 % opacity, over the game. ![Fullscreen Layout](img/2026-12-09-break-countdown-3-fullscreen.png) |
| 4. Drag during the game | 19:43:58 | PASS. The counter moved to the top center and stayed there. `fg-watch.txt` has one line `fg=TestGame` from 19:43:54 to the end at 19:44:34: the drag did not change the foreground window. After Alt+F4 of the game (19:44:42) the widget returned to the big form at its place from before the game. ![Drag during the game](img/2026-12-09-break-countdown-4-drag-in-game.png) |
| 5. Child Notice with the counter at the top center | 19:44:25 | PASS. The overlay "+15 Minuten" showed 8 DIP below the counter. They do not overlap. The game stayed the foreground window. ![Notice below the counter](img/2026-12-09-break-countdown-5-notice-below.png) |
| 6. "Pausen heute aus" | 19:45:06 | PASS. The next status answer had no Break Countdown: the Break line of the big form and the Break row of the counter were hidden within 7 s. The remaining time stayed. ![Breaks off today](img/2026-12-09-break-countdown-6-breaks-off.png) |
| 7. Breaks on again, wait for the Break | 19:45:39–19:55:25 | PASS. The new cycle started at 0: "Pause in 9 Min." at 19:46:50. The row turned amber at 5 minutes or less ("Pause in 3 Min." at 19:52:40). Service log: 5-minute warning 19:50:19, 1-minute warning 19:54:19, Break start 19:55:19, lock 19:55:24. The counter showed "Pause in 1 Min." at 19:55:19 (the last second, rounded up) and the lock screen at 19:55:33. So the Break started when the countdown reached 0. The 1-minute warning overlay at the top center and the counter at the top right did not overlap. ![Final warning and counter](img/2026-12-09-break-countdown-7-final-warning.png) |
| 8. After the Break | 20:01 | PASS. After the unlock at 20:01 (the Break ended at 20:00) the counter showed "Pause in 10 Min." (a new cycle). |
| 9. Drag on the desktop | 20:01 | PASS. The drag saved `LastUserX` 314 and `LastUserY` 260 in widget.json of `Kid`. |

## Re-check of the right edge (20:08–20:12)

After the review, two small fixes followed: a close of the window does not save the form, and a card at the right edge keeps its right edge when the form changes. VM 103 was rolled back to `w11-base` again, the build was installed, and `Kid` signed in without a widget.json. The default Break Rule (45/10) with 300 minutes gave "Pause in 43 Min." (even break pacing: 7 blocks of 43 minutes). After "+" and "−" the card stayed 16 px from the right edge in both forms. VM 103 was rolled back to `w11-base` at 20:12. ![Right edge](img/2026-12-09-break-countdown-8-right-edge.png)

Not checked on the VM: a change of the resolution or of the monitors (the console of VM 103 has one fixed monitor; the xUnit tests of `WidgetPlacement.KeepInside` cover the rule), Alt+Tab, a game that makes its own window topmost, and a display scale other than 100 %.

## Finding: the first position before the first layout

At the first start, the agent computed the top-right position from the measured size of the window before its first show. That size was 0, so the window went past the right edge, and the check of the work area moved the card back to the edge: 5 px from the edge, not 16 px. The fix puts the widget at the top right at the first size change, when the real size is known (`_needsDefaultPlacement`). After the deploy of the fix at 19:56 and the restart of the agent, the card was 16 px from the right edge (step 8).
