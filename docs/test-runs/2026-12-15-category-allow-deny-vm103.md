# category-allow-deny on VM 103 (2026-12-15)

This run checks the tasks 7.5 and 7.6 of the change `category-allow-deny` on Windows 11 (VM 103), with the branch `feat/category-allow-deny`. The other checks are in `2026-12-15-category-allow-deny-vm102.md`.

Result: PASS. One finding about Store apps that this change does not cause (see "Finding").

| Check | Result |
|---|---|
| 7.5 Creative "Gesperrt" and Paint | PASS. Paint closed at its start from the Start menu, and the child saw the message. After "Erlaubt" it started normally. |
| 7.6 A Store game in Blocked Games | PASS. The running game was suspended and stayed open. No Child Resume was counted. A new start closed. |

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 103, Windows 11 Pro 26300.9457 (German). VM 102 was stopped. Started from `w11-base`. |
| Build | The same working tree as on VM 102, installed with `scripts/vm/guest/deploy.ps1`. |
| Restricted User | `Kid`, daily allowance 900 minutes, default Break Rule. `Kid` signed in on the Proxmox console with a temporary password that was kept only in the scratchpad. |
| Store game | "Solitaire & Casual Games", which is a part of Windows 11. Package Rule `Microsoft.MicrosoftSolitaireCollection_8wekyb3d8bbwe` in Games with "Wie Kategorie". |
| After the run | VM 103 stopped and rolled back to `w11-base`. Both VMs are stopped. |

## 7.5 Paint

```
14:50:21.079 Web Admin set the mode of "Creative" to "Blocked"
14:50:38.244 Closed Blocked Start …\Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe (pid 6556) of Kid
14:50:55.607 Web Admin set the mode of "Creative" to "Allowed"
```

![The message for Paint](img/2026-12-15-category-allow-deny-vm103-1-paint-blocked.png)

Paint started from the Start menu at 14:51:12 and ran to the end of the run.

![Paint after "Erlaubt"](img/2026-12-15-category-allow-deny-vm103-2-paint-allowed.png)

## 7.6 Solitaire

```
14:52:32.938 Web Admin set the mode of "Games" to "Blocked"
14:52:43.458 Suspended …\Solitaire.exe (pid 11192, "Games", "Blocked") of Kid
14:56:49.703 Resumed …\Solitaire.exe (pid 11192, "Games"): block removed ("Ok")
14:57:42.713 Closed Blocked Start …\Solitaire.exe (pid 10576) of Kid
```

The operator clicked the taskbar button and the minimize button of the suspended game, so that Windows sent its lifecycle events. All threads stayed suspended for 4 minutes. The log had no Child Resume, and the table `resume_locks` was empty.

The window of the game stayed on the screen. The window of a Store app belongs to `ApplicationFrameHost.exe`, and the service did not minimize it.

![Solitaire is suspended](img/2026-12-15-category-allow-deny-vm103-3-solitaire-paused.png)

## Finding

**Windows can end a suspended Store app after the resume.** Solitaire was gone after the resume in 2 of 5 runs. The log of the service has no close, and each close of the service writes a log line.

| Run | Clicks on the suspended window | After the resume |
|---|---|---|
| 14:52 | Minimize, then the taskbar button 20 seconds later | The process was gone. |
| 14:58 | None | The game ran. |
| 15:01 | Minimize, then the taskbar button 5 seconds later | The game ran after a click on the taskbar button. |
| 15:04 | As at 14:52, but with the process of 15:01 | The process stayed. |
| 15:09 | As at 14:52, with a new process | The process ended 1.3 seconds after the resume, exit code 1. |

A control run at 15:16 had the service stopped. A script suspended the game with `NtSuspendProcess`, the operator made the same clicks, and the script resumed the game. The process ended 1.5 seconds after the resume with exit code 1. So the service does not end the game. The probable cause is the lifecycle manager of Windows: it asks a minimized Store app to suspend itself, and the suspended app cannot answer in time. The exact Windows component is not confirmed.

The change does not cause this. It does not change the code of the suspension, so a Category Limit has the same effect. The child can lose the state of a Store game in this case.
