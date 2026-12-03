# Design

## Context

See proposal.md for the motivation (issue #141) and the spec delta for the required behaviour.

The current code has these properties:

- `WidgetWindow` starts a `DispatcherTimer` of 2 seconds that calls `CheckFullscreen`.
- `FullscreenDetector.IsForegroundFullscreen` reads the foreground window (`GetForegroundWindow`), its class (`GetClassNameW`), its rectangle (`GetWindowRect`) and its monitor (`MonitorFromWindow`, `GetMonitorInfoW`). It gives "fullscreen" if the class is not `Progman`, `WorkerW`, `Shell_TrayWnd` or `Windows.UI.Core.CoreWindow` and the rectangle covers the monitor.
- On "fullscreen", the widget saves its position and collapse state and calls `ApplyFullscreenLayout`. On the first "not fullscreen", it calls `RestoreUserLayout`. So each short foreground change gives the big widget for one or two checks.
- `TriggerPreview` saves the layout again, also during the Fullscreen Layout. Then the end of the preview restores the corner position as the user layout, and the next check sees no change. The widget then stays big over the game.
- The first check runs 2 seconds after the start of the agent.
- The record of VM 103 (`docs/test-runs/2026-12-02-category-breaks-vm103.md`) shows a notification window of `ShellExperienceHost` that took the foreground on Windows 11. That is one plausible trigger. The real trigger on the child's PC is not known.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-03.

## Decisions

### D1. Remember the Fullscreen Window

When a fullscreen foreground window starts the Fullscreen Layout, the widget remembers its handle and its process id. At each check it then asks Windows about that window, not only about the foreground window. The widget keeps the Fullscreen Layout while the Fullscreen Window is valid:

- it still exists (`IsWindow`),
- its process id did not change (`GetWindowThreadProcessId`; Windows can give a freed handle to a new window),
- it is visible (`IsWindowVisible`),
- it is not minimized (`IsIconic`),
- it is not cloaked (`DwmGetWindowAttribute` with `DWMWA_CLOAKED`; a window on another virtual desktop is cloaked, but it is still visible and not minimized),
- it covers its own monitor (`GetWindowRect`, `MonitorFromWindow`, `GetMonitorInfoW`).

If one of these is false, the widget restores the user layout at once, with the first false item as the reason. A restore at once is correct here, because each of these is a state of the Fullscreen Window itself and not a short foreground change.

### D2. A Fullscreen Hold of at most 20 seconds

Another non-fullscreen foreground window while the Fullscreen Window is valid starts a Fullscreen Hold. The hold ends when the Fullscreen Window is in front again. If the hold reaches 20 seconds, the widget restores the user layout. The hold uses a monotonic time (`Environment.TickCount64`), not the number of checks, because a busy UI thread can delay a `DispatcherTimer` tick.

Why 20 seconds: a Windows notification stays for about 5 to 7 seconds, and a short popup or a launcher window for some seconds more. A borderless game often does not minimize on Alt+Tab. Without a limit, the widget would stay the small pill for as long as the child uses another program in front of the game. The pill still shows the countdown, so that is not a security problem, but the child expects the big widget in a normal program.

Rejected:

- A hold without a limit. It gives the pill over a browser for a long time (see above).
- Only a grace of 2 or 3 checks before each restore. It still makes the widget big after a popup of 6 seconds or more, and it delays the restore after a minimize for no reason.
- A grace before a restore because of a closed Fullscreen Window (for a game that recreates its window). D4 covers a new fullscreen window that comes within the same check. A recreate over two checks gives one restore and one new start; that is rare and acceptable.

A check without a foreground window (handle 0, for example during a change of the desktop) keeps the Fullscreen Layout and does not start or end a hold.

### D3. The Windows shell classes

The pure class keeps the list of the current code: `Progman`, `WorkerW`, `Shell_TrayWnd` and `Windows.UI.Core.CoreWindow`. A foreground window of one of these classes never starts the Fullscreen Layout. During the Fullscreen Layout it starts a hold like each other window. So the Start menu or the action center during a game no longer makes the widget big.

### D4. A new fullscreen window

A fullscreen foreground window with another handle or another process id than the Fullscreen Window becomes the new Fullscreen Window. The layout does not change. A running hold ends. This check comes before the validity check of D1, so a game that opens its main window and then closes its launcher stays in the Fullscreen Layout.

### D5. Pure decision in `ParentalControl.Domain`

The new class `FullscreenLayoutTracker` (`src/ParentalControl.Domain/Widget/`, `net10.0`, no WinAPI) takes one snapshot for each check:

- `ForegroundView`: the handle (as `long`), the class, the process id and "covers its monitor".
- `TrackedWindowView`: exists, process id, visible, minimized, cloaked and "covers its monitor" of the Fullscreen Window. The agent reads it only while the Fullscreen Layout is active.
- The monotonic time in milliseconds.

`Update` gives a `FullscreenDecision`: the step (`None`, `Enter`, `Retarget`, `HoldStart`, `Leave`) and, for `Leave`, the reason (`Closed`, `Hidden`, `Minimized`, `Cloaked`, `NotCovering`, `HoldTimeout`). The order of the checks in `Update`:

1. A fullscreen foreground window: `Enter` if no window is tracked, `Retarget` if it is another window, else the hold ends and the step is `None`.
2. No tracked window: `None`.
3. The tracked window is not valid (D1): `Leave` with the reason.
4. The tracked window is the foreground window, or the foreground handle is 0: `None` (the first ends the hold, the second does not change it).
5. Another foreground window: `HoldStart` if no hold runs, `Leave` with `HoldTimeout` if the hold reached 20 seconds, else `None`.

The class also gives the text of each reason for the log and `CleanForLog`, which removes control characters from a class or process name and cuts it to 64 characters. The class name and the process name are data of other programs and are untrusted.

`WidgetWindow` keeps the layout code (`ApplyFullscreenLayout`, `RestoreUserLayout`, `PositionAtCorner`). It reads the probes from `FullscreenDetector`, calls `Update` and applies the step.

### D6. Diagnosis log

The agent writes one Information line to its log (`AgentLog`, in the local app data of the user) for `Enter`, `Retarget`, `HoldStart` and `Leave`, with the reason, the class and the process name of the current foreground window. It writes no line for `None`, so no line comes from each check. It never reads or writes a window title (`GetWindowText`): a title can carry private data. The process name comes from `Process.GetProcessById(pid).ProcessName` only for a line, in a `try`/`catch`; a protected or ended process gives "?". The `HoldStart` line is necessary for a diagnosis: after the fix, a short foreground change no longer ends the Fullscreen Layout, so only that line shows which window took the foreground.

### D7. Preview and the first check

- `TriggerPreview` saves the user layout only if neither the Fullscreen Layout nor another preview is active.
- The checks run during a preview too. The tracker decides as usual, but the widget does not move during the preview. At the end of the preview, the widget takes the Fullscreen Layout if the tracker has a Fullscreen Window, else the user layout.
- The constructor of the widget runs one check at once, so an agent start during a game shows the Fullscreen Layout from the first display.

### D8. Test program

`TestGame` gets the argument `fullscreen=on`: a window without a border (`FormBorderStyle.None`) with the bounds of its monitor. That is the borderless fullscreen of most games. The VM check uses it.

### WinAPI calls

New in `FullscreenDetector`: `IsWindow`, `IsWindowVisible`, `IsIconic`, `GetWindowThreadProcessId` and `DwmGetWindowAttribute` (`dwmapi.dll`, `DWMWA_CLOAKED` = 14). The existing calls stay: `GetForegroundWindow`, `GetClassNameW`, `GetWindowRect`, `MonitorFromWindow`, `GetMonitorInfoW`. No table, column, setting or field of the Agent Channel is new.

## Risks

- The widget sees only the foreground window. A window that takes no foreground (a topmost window without activation) never starts a hold, as before. That does not make the widget big, so it is not a problem.
- An exclusive fullscreen game that minimizes on Alt+Tab leaves the Fullscreen Layout at once (D1). That is the expected behaviour.
- The hold of 20 seconds can still make the widget big if another program keeps the foreground for longer, for example a dialog that waits for a click. The `HoldStart` and `Leave` lines then show the class and the process of that window.
- The trigger on the child's PC is not confirmed. The log lines of D6 give it after the next release.
