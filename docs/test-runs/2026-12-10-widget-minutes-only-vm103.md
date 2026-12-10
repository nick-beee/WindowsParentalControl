# widget-minutes-only on VM 103 (2026-12-10)

This run checks the task 3.2 of the change `widget-minutes-only`.

Result: PASS.

- `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED` on VM 103 (98a6b16, Domain tests 2665 of 2665).
- Both forms of the widget show the remaining time in whole minutes, with no seconds. The widest real texts ("11 Std. 32 Min." and "Heute noch 1 Std. 59 Min.") fit their card and do not clip.
- The number of the Break Countdown is larger and bold, on the baseline of the words. The icon stays centred on the row. In the last 5 minutes the number has the amber colour of the words.
- In the Fullscreen Layout (a fullscreen game in front, the Compact Counter at the opacity 0.6 of the settings), the larger number stays readable over the light game window.
- The service closed no program of `Kid`: the service log has no line with "kill", "terminate" or "closed program".

All times are local time (CET, UTC+1). The images are crops of the console at 1280×800, scaled 200 %.

## Setup

| Item | Value |
|---|---|
| VM 103 | Windows 11 Pro 26300, rolled back to `w11-base` and started before the build. VM 102 was stopped. Console 1280×800, scale 100 %. |
| Build | 98a6b16. Copied and tested with `WINVM=winvm11 scripts/vm-test.sh`, installed with `scripts/vm/guest/deploy.ps1` (VmTest). |
| Restricted User | `Kid` (`VmTool restrict Kid 900`, Schedule Window 00:00–23:59). Break Rule 45/10 (`PUT /api/admin/breaks/1`). `Kid` signed in on the Proxmox console at 12:27 with a temporary password that was kept only in the scratchpad. The rollback restored the password. |
| Text widths | Before the change, WPF `FormattedText` on the VM gave the widths of design D4. |
| After the run | VM 103 stopped and rolled back to `w11-base` at 12:33. Both VMs are stopped. |

## Steps

| Step | Time | Result |
|---|---|---|
| 1. First start, 900 minutes | 12:27 | PASS. The Compact Counter at the top right: "⏸ Pause in **45** Min." and "⏱ Heute noch 11 Std. 32 Min." (the Schedule Window end 23:59 caps the remaining time). The row with two digits of hours fits the card of 250 px. ![Compact Counter, 11 hours](img/2026-12-10-widget-minutes-1-counter-11h.png) |
| 2. "+" | 12:27 | PASS. The big form shows "11 Std. 32 Min." in one line inside the card, and "Pause in **45** Min." under the Schedule Window line. ![Big form, 11 hours](img/2026-12-10-widget-minutes-2-big-form-11h.png) |
| 3. 120 minutes, Break Rule 10/5 | 12:28:22 | PASS. 15 s after the change the big form shows "1 Std. 59 Min." (120 minutes minus the 1 minute of use before the change, rounded up) and "Pause in **9** Min.". ![Big form, 1 Std. 59 Min.](img/2026-12-10-widget-minutes-3-big-form-1h59.png) |
| 4. "−" | 12:28:32 | PASS. The Compact Counter shows "⏱ Heute noch 1 Std. 59 Min." on one line, with space to the "+" button. ![Compact Counter, 1 Std. 59 Min.](img/2026-12-10-widget-minutes-4-counter-1h59.png) |
| 5. 5 minutes before the Break | 12:32:48 | PASS. "⏸ Pause in **5** Min." is amber, the number too. "⏱ Heute noch 1 Std. 55 Min.". ![Compact Counter, amber](img/2026-12-10-widget-minutes-5-counter-amber.png) |
| 6. "+" | 12:32:50 | PASS. The big form shows "1 Std. 55 Min." and the amber "Pause in **5** Min.". ![Big form, amber](img/2026-12-10-widget-minutes-6-big-form-amber.png) |

## Second run: Fullscreen Layout (12:35–12:39)

The parent asked for a check of the Compact Counter during a game, because on one monitor the Fullscreen Layout shows the Compact Counter at the opacity 0.6. VM 103 was started again from `w11-base`, the same tree (a5a16be, the code of 98a6b16) was copied with `tar` as `scripts/vm-test.sh` does, and installed with `deploy.ps1`. `VmTool restrict Kid 120`, Break Rule 45/10, `TestGame` published to `C:\Games\TestGame`. `Kid` signed in with a new temporary password from the scratchpad.

| Step | Time | Result |
|---|---|---|
| 7. Game as `Kid` | 12:38:24 | `TestGame.exe fullscreen=on sound=off` through a scheduled task. The task cannot take the foreground, so the widget stayed in the user layout at full opacity. |
| 8. Click on the game | 12:38:41 | PASS. Agent log: `Widget enters the Fullscreen Layout: … process TestGame`. The Compact Counter at the top right at the opacity 0.6, over the light game window: "⏸ Pause in **40** Min." and "⏱ Heute noch 2 Std." (7200 seconds minus a few seconds, rounded up, gives whole hours). The number "40" is clearly larger than the words and readable; the row stays aligned. ![Compact Counter in the Fullscreen Layout](img/2026-12-10-widget-minutes-7-fullscreen-counter.png) ![Whole screen](img/2026-12-10-widget-minutes-8-fullscreen-screen.png) |

After the second run, VM 103 was stopped and rolled back to `w11-base` at 12:39. Both VMs are stopped. The service log has no line with "kill", "terminate" or "closed program".

Not checked on the VM: "Pause gleich" (the xUnit tests cover the text without a number), the English preset, a display scale other than 100 %, and the Fullscreen Layout over a dark game window.
