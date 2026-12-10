# Proposal

## Why

The parent wants a small counter on the screen of the child that is always visible and that the child can move. It shows two values: the time until the next Break, and the time that is left today. The default place is the top right corner.

The Session Widget already shows the remaining time of today (`remainingSeconds`, with the Schedule Window cap), the Schedule Window, the running Category Breaks, and a small pill in the Fullscreen Layout. The child can drag it, and widget.json keeps the position. But the widget does not show when the next Break starts: the status answer of the Agent Channel has no such field. The child sees the Break only from the warnings 5 minutes and 1 minute before it.

The parent also saw the Notice Overlay of the change `child-overlay-notices` and likes its look. The counter must look like that overlay (the same dark card, fonts, accent colours, rounded corners and shadow), not like the old widget.

## What Changes

- **Break Countdown in the status answer.** The status answer of the Agent Channel gets the optional field `breakInSeconds`: the seconds until the next Break of the Restricted User starts. The service computes it from its own state only: the effective Break Rule (with Breaks Off Today), the break state and the same Break Point that the next break tick uses (even break pacing). The field is null if the Break Rule is off, Breaks Off Today applies, a Break runs, or the planner starts no Break before the end of the day (the Allowance Time or the Schedule Window ends at the Break Point, before it, or 5 minutes or less after it). An agent without this change ignores the field. The new agent reads a missing field as null.
- **Compact Counter.** The small form of the widget (before: the mini pill) becomes the Compact Counter: a card in the style of the Notice Overlay with two rows, "⏸ Pause in 12 Min." and "⏱ Heute noch 1:05:23". Without a Break Countdown, the card has only the second row. A small button opens the big form. The Compact Counter is the default form at the first start; widget.json keeps the last choice of the child.
- **Big form in the same style.** The big form keeps its contents (the remaining time, the Schedule Window, the Category Breaks, the request button, the settings button, the decline toast) and gets the card style of the Notice Overlay. It shows the Break Countdown as a line under the countdown.
- **Local tick.** The agent sets both values from each status answer (every 5 seconds) and counts both down each second while the session is unlocked, as it does now for the remaining time.
- **Drag in each layout, without activation.** The child can drag the widget in the user layout and in the Fullscreen Layout. A drag never activates the widget and never takes the focus from a game. A drag in the user layout saves the position in widget.json. A drag in the Fullscreen Layout moves the widget until the Fullscreen Layout ends; the user layout from before the game stays.
- **Visible after a display change.** At the start and after a change of the resolution or of the monitors, the agent moves the widget into the work area of a monitor if it is not fully inside one.
- **Topmost like the overlay.** The widget sets `WS_EX_TOOLWINDOW` in addition to `WS_EX_NOACTIVATE`, and puts itself on top again every 2 seconds (`SetWindowPos` with `HWND_TOPMOST` and `SWP_NOACTIVATE`). It is not click-through, because the child must be able to drag it.
- **No overlap with the Notice Overlay.** If the Notice Overlay at its normal place (top center) covers the widget, the overlay moves below the widget (or above it, if there is no space below).
- Decided by the orchestrator under the user's delegation, 2026-12-09: the field and its null rules, the restyle of the one existing widget window (rejected: a second counter window), the Compact Counter as the default form, the drag in the Fullscreen Layout without a change of the user layout, and the rule against overlap. See design.md.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `session-agent-channel`: the status answer carries the Break Countdown.
- `session-widget`: the Compact Counter, the Break Countdown in both forms, the card style, the drag in each layout, the position after a display change, topmost without activation. The requirement "The widget takes the Fullscreen Layout for a fullscreen foreground window" names the Compact Counter instead of the pill.
- `child-notices`: the requirement "The Notice Overlay never takes the focus" gets the rule against an overlap with the widget.

## Out of scope

- The time until the next Category Break. The widget keeps its lines for the running Category Breaks only.
- The Break Countdown in the tray tooltip.
- A change of a limit, a lock, a suspension, a Break or a Break Point. The countdown is a display only. The change does not lock a session, suspend a process or close a program.
- A new setting in the web admin, the Admin app or the Policy Server, and a new Policy Feature. The field comes from the state of the PC; in Server Mode the PC computes it the same way.
- A release, a tag or a version change. The child's PC gets the change with the next release.

## Impact

- `src/ParentalControl.Domain/Breaks/BreakCountdown.cs` (new, pure, xUnit tests).
- `src/ParentalControl.Domain/Sessions/AgentStatus.cs`: the field `breakInSeconds`.
- `src/ParentalControl.Domain/Messages/AgentTexts.cs`: new keys and the format of the two rows.
- `src/ParentalControl.Domain/Widget/WidgetPlacement.cs` (new, pure, xUnit tests): the position inside a work area and the place of the Notice Overlay next to the widget.
- `src/ParentalControl.Service/BreakEnforcer.cs` and `AgentRequests.cs`: the value in the status answer.
- `src/ParentalControl.Agent/WidgetWindow.xaml(.cs)`, `WidgetSettings.cs`, `NoticeOverlayWindow.xaml.cs`, `AgentController.cs`.
- `GLOSSARY.md`: the terms Break Countdown and Compact Counter.
- No change of the database, the web admin, the Admin app, the Policy Server or the installer.
