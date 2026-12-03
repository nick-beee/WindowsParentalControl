# widget-fullscreen-layout on VM 103 (2026-12-03)

This run checks task 3.3 of the change `widget-fullscreen-layout` (issue #141) on Windows 11 (VM 103). The run used the branch `fix/widget-fullscreen-layout` at 72816df. The task list is `openspec/changes/widget-fullscreen-layout/tasks.md`.

Result: PASS. All steps of 3.3 pass. The run also checked the Start menu, a virtual desktop, an agent start during the game and, in a second run, the preview of the settings during the game ("Preview run").

The run found no violation of the hard rule. The service log has no lock, no suspension and no close. The operator closed the test game with `WM_CLOSE` in step 6.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 103, Windows 11 Pro 26300, rolled back to `w11-base` at 09:47. VM 102 was stopped. One monitor, 1280×800. |
| Build | `fix/widget-fullscreen-layout` at 72816df, copied with `WINVM=winvm11 scripts/vm-test.sh` and installed with `scripts/vm/guest/deploy.ps1` (VmTest). |
| Restricted User | `Kid` (`VmTool restrict Kid 300`). `Kid` signed in on the Proxmox console with a temporary password from the scratchpad. |
| Widget settings | The defaults: corner top right, opacity 0.6, collapse on one monitor on. |
| Test programs | `C:\Games\TestGame\TestGame.exe fullscreen=on sound=off` (the game: a window without a border over the monitor) and `TestGame.exe sound=off` (a normal window, the "popup"). Both started as `Kid` through a scheduled task. |
| Foreground | A scratchpad script as `Kid` (`SetForegroundWindow` after an Alt tap, `ShowWindow`, `PostMessage WM_CLOSE`), started through a scheduled task. The Start menu and the virtual desktop came from `qm sendkey`. |
| Agent log | `C:\Users\Kid\AppData\Local\ParentalControl\logs\` (the newest file). |
| After the run | VM 103 stopped and rolled back to `w11-base` at 09:58 and again after the preview run at 10:07. The rollback restored the password of `Kid`. |

## Windows test suite

`WINVM=winvm11 scripts/vm-test.sh` (task 3.2): `ALL ASSERTIONS PASSED`, and the Domain tests on the VM passed (2331 of 2331).

## Results

| Step | Time | Result |
|---|---|---|
| 1. Install, `Kid` signs in | 09:51 | PASS. The widget shows the big layout at the top right. |
| 2. Game in front | 09:52:12 | PASS. The widget is the pill in the top right corner. Log: "Widget enters the Fullscreen Layout: foreground class WindowsForms10.Window.8.app.0.2360855_r3_ad1, process TestGame". |
| 3. Popup in front for 7 s | 09:52:31–09:52:39 | PASS. The widget stays the pill (screenshots at 3 s and 5 s, and after the return). Log: one "Widget starts a Fullscreen Hold of at most 20 s" line, no "leaves" line. |
| 3b. Start menu for 4 s | 09:53:00 | PASS. The widget stays the pill. Log: "Widget starts a Fullscreen Hold of at most 20 s: foreground class Windows.UI.Core.CoreWindow, process SearchHost". Before this change, this class always made the widget big. |
| 4. Popup in front for 35 s | 09:53:20–09:53:57 | PASS. The hold started at 09:53:20.721. The widget restored the big layout at its earlier position at 09:53:40.783 (20.06 s later). Log: "Widget leaves the Fullscreen Layout (hold timeout)". After the return of the game: "enters" at 09:53:58.812 and the pill. |
| 5. Game minimized | 09:54:19.2 | PASS. The big widget at its earlier position. Log at 09:54:20.899: "Widget leaves the Fullscreen Layout (minimized)". |
| 6. Game restored, then closed | 09:54:27–09:54:35 | PASS. "enters" at 09:54:28.918 and the pill. After `WM_CLOSE` at 09:54:34.608: "Widget leaves the Fullscreen Layout (closed)" at 09:54:34.940 and the big widget. |
| 6b. Other virtual desktop | 09:55:05–09:55:19 | PASS. A new game, then Ctrl+Win+D. Log at 09:55:10.985: "Widget leaves the Fullscreen Layout (cloaked): foreground class Progman, process explorer", and the big widget on the new desktop. Ctrl+Win+F4 closed the desktop: "enters" at 09:55:19.034. |
| 6c. Popups of the shell for 14 s | 09:55:45–09:56:10 | PASS. The Start menu and the OneDrive flyout of the tray. The widget stays the pill. Two "hold" lines (the game returned between them), no "leaves" line. |
| 6d. Agent start during the game | 09:56:44 | PASS. `taskkill` of the agent as `nick`; the service started it again. The new agent wrote "enters" at 09:56:46.893, and the screenshot after 2 s shows the pill. |
| 7. Hard rule | whole run | PASS. The service log has no lock, no suspension and no close of a process of `Kid`. The agent log has no line for a check without a change: 15 lines in about 5 minutes. |

![Game in front: the pill](img/2026-12-03-widget-fullscreen-layout-vm103-entered.png)

![Popup in front during the game: the widget stays the pill](img/2026-12-03-widget-fullscreen-layout-vm103-popup.png)

![Start menu during the game: the widget stays the pill](img/2026-12-03-widget-fullscreen-layout-vm103-start-menu.png)

![After a hold of 20 seconds: the big widget](img/2026-12-03-widget-fullscreen-layout-vm103-hold-timeout.png)

![Game minimized: the big widget at its earlier position](img/2026-12-03-widget-fullscreen-layout-vm103-minimized.png)

![Other virtual desktop: the big widget](img/2026-12-03-widget-fullscreen-layout-vm103-cloaked.png)

## Preview run

A second run after a rollback (10:00–10:07), with the branch at 4521e63 (only a spec text changed after 72816df). Before the first sign-in of `Kid`, the run wrote `"CornerDock": "TopLeft"` to `widget.json` of `Kid`, so that the big widget in the corner stays on the screen (see "Findings").

| Step | Time | Result |
|---|---|---|
| Game in front | 10:05:38 | PASS. "enters" and the pill at the top left. |
| Expand the pill, open the settings with the gear, click "Position testen (8 Sekunden)" | 10:06:08 | PASS. The click made the dialog the foreground window: "Widget starts a Fullscreen Hold of at most 20 s: foreground class HwndWrapper[ParentalControl.Agent;…], process ParentalControl.Agent". The preview showed the pill. |
| End of the preview | 10:06:17 | PASS. The hold still ran, so the widget took the Fullscreen Layout (the pill), not the big widget (screenshot at 10:06:20). |
| Dialog open for 20 s | 10:06:28.627 | PASS. "Widget leaves the Fullscreen Layout (hold timeout)". |
| Cancel the dialog, game in front again | 10:06:40.680 | PASS. "enters" and the pill. |
| Game minimized | 10:06:50.689 | PASS. "leaves (minimized)". The big widget is at the top right, its position from before the game, not in the top left corner of the preview. |

![End of the preview during the game: the pill](img/2026-12-03-widget-fullscreen-layout-vm103-preview-end.png)

![After the game: the big widget at its position from before the game](img/2026-12-03-widget-fullscreen-layout-vm103-preview-after-game.png)

## Findings

- On Windows 11, each scheduled task that starts `powershell -WindowStyle Hidden` shows a Windows Terminal window for a moment (`CASCADIA_HOSTING_WINDOW_CLASS`, process `WindowsTerminal`), and that window takes the foreground. The log line at 09:53:20.721 shows it. Before this change, such a window made the widget big for some seconds. A program on the child's PC that starts a console window can be the trigger of #141. The "hold" lines of the agent log will show the trigger after the next release.
- The expand button of the pill in the Fullscreen Layout makes the widget big at the position of the pill, so the right part of the big widget is outside the screen. That behaviour is older than this change and is out of its scope.

## Not checked

- The child's PC. It gets the fix only with the next release.
