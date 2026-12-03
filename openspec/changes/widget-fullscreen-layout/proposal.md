# Proposal

## Why

During a fullscreen game on the child's PC (Windows 11, v1.6.0, a Store game in borderless fullscreen), the big widget of the Session Agent appears for some seconds and then disappears again (issue #141). The widget checks the foreground window every 2 seconds. On the first check that does not see a fullscreen foreground window, it restores the big layout at once. So each short change of the foreground window makes the widget big for 2 to 4 seconds: a notification window, a popup of another program, a launcher window of the game, or a window of the class `Windows.UI.Core.CoreWindow`. The agent writes no log line for these changes, so the trigger on the child's PC is not known. No spec describes the widget during a fullscreen window.

## What Changes

- The widget remembers the Fullscreen Window: the window that made it take the Fullscreen Layout. It keeps the Fullscreen Layout while that window still exists, is visible, is not minimized, is not cloaked (another virtual desktop) and still covers its monitor.
- Another window in front starts a Fullscreen Hold of at most 20 seconds. The widget keeps the Fullscreen Layout during the hold. If the Fullscreen Window comes back to the front, the hold ends. If the other windows stay in front for 20 seconds, the widget restores the user layout (design D2).
- The widget restores the user layout at once when the Fullscreen Window closes, is minimized, is hidden, is cloaked or no longer covers its monitor.
- A different fullscreen foreground window becomes the new Fullscreen Window, without a change of the layout.
- The agent writes one Information line for each start of the Fullscreen Layout, each new Fullscreen Window, each start of a Fullscreen Hold and each end of the Fullscreen Layout. The line has the reason, the class of the foreground window and its process name, never the window title. The agent writes no line for a check without a change.
- A preview from the settings during the Fullscreen Layout returns to the Fullscreen Layout at its end, not to the big widget.
- The widget checks the foreground window one time at its start, so an agent start during a game does not show the big widget for 2 seconds.
- The decision logic moves to a pure class in `ParentalControl.Domain`, with xUnit tests. The agent keeps only the WinAPI probes.
- Decided by the orchestrator under the user's delegation, 2026-12-03: the remembered window with a hold of at most 20 seconds. Rejected: a hold without a limit, and a grace of some checks before each restore. See design.md.

## Capabilities

### New Capabilities

- `session-widget`: the widget of the Session Agent during a fullscreen window: the Fullscreen Layout, the Fullscreen Window, the Fullscreen Hold, the restore, the diagnosis log and the preview.

### Modified Capabilities

None. The requirement "The widget of the Session Agent does not take the activation" stays in `category-limits`.

## Out of scope

- The look of the widget, its sizes, its texts and the settings dialog.
- The Fullscreen Layout on more than one monitor. The widget still goes to the monitor of the settings; this change only changes when it enters and leaves the layout.
- A window that is in front of the game but does not take the foreground (a topmost window without activation). The widget does not see it, as before.
- Each lock, suspension, close or block. The change does not lock a session, suspend a process or close a program.
- A release. The child's PC gets the fix with the next release.

## Impact

- `src/ParentalControl.Domain/Widget/FullscreenLayoutTracker.cs` (new, pure): the decision, the reasons and the clean text for the log, with xUnit tests in `tests/ParentalControl.Domain.Tests/Widget/`.
- `src/ParentalControl.Agent/FullscreenDetector.cs`: probes of the foreground window and of the Fullscreen Window (WinAPI only).
- `src/ParentalControl.Agent/WidgetWindow.xaml.cs`: uses the tracker, writes the log lines, the preview fix and the first check at the start.
- `scripts/vm/tools/TestGame`: the argument `fullscreen=on` (a borderless window over the monitor) for the VM check.
- `GLOSSARY.md`: the terms Fullscreen Layout, Fullscreen Window and Fullscreen Hold.
- No change of the service, the Agent Channel, the database, the web admin, the Admin app or `widget.json`.
