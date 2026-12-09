# Design

## Context

See proposal.md for the motivation and the specs for the required behaviour.

The current code has these properties:

- `AgentRequests.Status` builds the status answer. The path of a Restricted User computes `remainingSeconds` as `remMinutes * 60 - min(59, elapsedSec)`, where `elapsedSec` is the time since the last count of the session (`ActiveSession.LastTickMono`). The service counts the Allowance Time and Continuous Use in whole minutes at the same moment (`SessionTracker.SynchronizeSessions`).
- `BreakEnforcer.TickUser` runs each 60 seconds. It builds a `BreakTick` from `PlanInputs` and calls `BreakPlanner.Tick`, which calls `WithBreakPoint` (the Break Point of the cycle, even-break-pacing D4) and starts no Break if the day ends 5 minutes or less after the Break Point (D5).
- `BreakEnforcer.MinutesUntilNextBreak` reads the stored `PlannedUseMinutes ?? N` and ignores the end of the day. `CategoryBreakEnforcer` uses it; this change does not touch it.
- The agent reads the status answer with `JsonSerializer.Deserialize<AgentStatusAnswer>(json, JsonSerializerOptions.Web)`. This option set ignores an unknown property and gives the default value for a missing one.
- `WidgetWindow` has a big form (`ExpandedPanel`, 240 × 192) and a pill (`CollapsedPanel`, 145 × 36). The sizes are fixed in the XAML, in `SetCollapsedState` and in `PositionAtCorner`. The XAML height of the window is 280, but `SetCollapsedState(false)` sets 192, so a taller content is cut after a collapse and an expand.
- `Window_MouseLeftButtonDown` refuses `DragMove` in the Fullscreen Layout and during a preview.
- `NoticeOverlayWindow` is a card with background `#F20F172A`, a border of 2 in the accent colour (`#38BDF8`, `#F59E0B`, `#EF4444`), corner radius 12, padding 18,12, a drop shadow (blur 20, depth 0, opacity 0.75) and text of size 15 in `#F8FAFC`. It sits at the top center of the monitor of the foreground window, 32 DIP below the top edge.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-09. The scope update of the parent (the look of the Notice Overlay, top right, drag, no overlap with the overlay) came on 2026-12-09 through the orchestrator.

## Goals / Non-Goals

**Goals:**

- The countdown shows the start of the Break that the service really starts: the same Break Point, the same suppression at the end of the day.
- The value comes only from the state of the service. No limit reads data from the agent.
- The pure logic is in `ParentalControl.Domain` with xUnit tests on the Mac.
- An older agent and a newer agent both work with each service version.
- The widget never takes the activation or the focus, also during a drag.

**Non-Goals:**

- The time until the next Category Break.
- A change of when a Break starts.
- A second window for the counter.

## Decisions

### D1. The field `breakInSeconds` in the status answer

`AgentStatus` gets the last optional parameter `int? breakInSeconds = null`, and the agent DTO `AgentStatusResponse` gets the same. Only the path of a Restricted User sets it. The path of another user leaves it null.

Wire compatibility: `JsonSerializerOptions.Web` of an older agent ignores the new property. The new agent with an older service gets no property and reads null, so it hides the countdown. The field adds at most 30 bytes; the test `Largest_status_answer_fits_in_one_frame` includes it.

### D2. The value: `BreakCountdown.SecondsUntilBreak` (Domain, pure)

`BreakCountdown.SecondsUntilBreak(BreakRule rule, BreakState state, DateTime nowUtc, BreakTick tick, int secondsSinceCount)` returns `int?`:

1. Null if `rule.Enabled` is false. The caller passes the effective rule, so Breaks Off Today gives null.
2. Null if a Break runs (`state.IsBreakRunning(nowUtc)`).
3. A stored Break whose end is past counts as a new cycle (`state.ResetCycle()`), as the private `Settle` of the planner does at the next step.
4. Null if `tick.MinutesUntilOtherLock` is 0.
5. The Break Point is `BreakPlanner.WithBreakPoint(rule, state, tick).PlannedUseMinutes`, without a store. This is the value of the next `BreakPlanner.Tick`: it keeps a stored point with the same basis or after a warning, and it computes a new point for a new basis (for example after Bonus Minutes), or for a new cycle without a point.
6. `minutesLeft = point - ContinuousUseMinutes`. Null if `MinutesUntilOtherLock <= max(0, minutesLeft) + BreakPacing.EndMarginMinutes`: the planner starts no Break then (even-break-pacing D5).
7. The result is `max(0, minutesLeft * 60 - clamp(secondsSinceCount, 0, 59))`. The correction is the same as for `remainingSeconds`, so the countdown does not jump up by up to 59 seconds at each poll.

Deviation from the brief: the brief said "null when the next Break would start at or after today's end". The planner also starts no Break if the day ends 5 minutes or less after the Break Point. The countdown uses the rule of the planner, so it never promises a Break that does not come.

A value of 0 is possible: the Break Point is reached, and the next break tick (at most 60 seconds later) starts the Break. The agent shows "Pause gleich" for 0.

### D3. `BreakEnforcer.SecondsUntilNextBreak` (Service)

The new method reads the effective rule (`Effective`, with Breaks Off Today), the break state (`ReadState`, with the overlay of unsaved states) and `PlanInputs(userId, ControlTime.Current)`. It builds a `BreakTick` with `SessionUnlocked: true` and calls `BreakCountdown.SecondsUntilBreak`. It never calls `Apply`, so it never writes. `AgentRequests.Status` passes the `elapsedSec` of the session, the same value that it uses for `remainingSeconds`. An exception gives null and a warning in the log; the status answer still goes out.

### D4. Local tick in the agent

The widget stores the value of each status answer and counts it down by 1 each second while the session is unlocked, at least to 0. This is the rule of `_remainingSeconds`. The service counts each unlocked minute as Continuous Use and has no idle detection, so the local tick matches the service. A locked session stops both counts. The next status answer (at most 5 seconds later) sets the value again.

### D5. One window, two forms in the style of the Notice Overlay

The change restyles the existing `WidgetWindow`. Rejected: a second window for the counter. Two topmost windows of the agent would need two drag positions, two Fullscreen Layouts and two rules against an overlap, and the request button and the settings would be in another window.

- **Compact Counter** (before: `CollapsedPanel`, the pill). A card with the look of the Notice Overlay: background `#F20F172A`, border 2 in the accent colour, corner radius 12, drop shadow (blur 20, depth 0, opacity 0.75), margin 10 for the shadow, padding 14,8, width 230 DIP. Row 1: "⏸" and "Pause in 12 Min." (hidden if the value is null). Row 2: "⏱" and "Heute noch 1:05:23". Text size 14, semi-bold, colour `#F8FAFC`; the time in Consolas. A "+" button at the right of the card opens the big form.
- **Big form** (`ExpandedPanel`). The same card style, width 250 DIP. It keeps the header (user name, settings button, collapse button), the label, the big countdown, the Schedule Window line, the Category Break lines and the request button. A new line under the Schedule Window line shows "⏸ Pause in 12 Min." (hidden if null).
- **Decline toast.** The same card style with the red accent.
- **Accent colour.** The border of both forms and the colour of the time follow the remaining time, as before, with the colours of the Notice Overlay: `#38BDF8` (more than 15 minutes), `#F59E0B` (15 minutes or less), `#EF4444` (5 minutes or less, pulse at 1 minute or less). The Break row is amber (`#F59E0B`) at 5 minutes or less before the Break, else `#F8FAFC`.
- **Size.** The window uses `SizeToContent="WidthAndHeight"`. The fixed sizes of `SetCollapsedState` and `PositionAtCorner` go away; `PositionAtCorner` uses the measured size. The cards have a fixed width, so the window width does not change each second; only the form and the Break row change the size. After a change of the size in the Fullscreen Layout (without a drag of the child), the widget runs `PositionAtCorner` again, so that a bottom corner stays correct.
- **Default form.** widget.json gets `UserCollapsed` (default true). The first start shows the Compact Counter at the top right of the work area of the primary monitor. A click on "+" or "−" saves the choice; a close of the window collapses it without a save. The Fullscreen Layout does not save its collapse. A card at the right edge of its work area (at most 20 DIP from it) keeps its right edge when the form changes, so the counter at the top right stays at the top right after an expand and a collapse. The window has no size before its first layout, so the first size change puts it at the top right (found on VM 103).

### D6. Texts

New keys of `AgentTexts` ("de", "en"):

| Key | de | en |
|---|---|---|
| `widget_break_in` | Pause in {minutes} Min. | Break in {minutes} min |
| `widget_break_now` | Pause gleich | Break now |
| `widget_today_left` | Heute noch {time} | {time} left today |

`AgentTexts.BreakIn(texts, seconds)` rounds up to whole minutes; 0 seconds gives `widget_break_now`. `AgentTexts.TodayLeft(texts, seconds)` uses the time format of the widget (`mm:ss`, `h:mm:ss`), which moves to the Domain as `AgentTexts.WidgetTime`. Both have xUnit tests. The icons "⏸" and "⏱" are own text blocks in the XAML, so that they get the colour of the row (WPF draws an emoji as a plain glyph).

### D7. Drag in each layout, without activation

`Window_MouseLeftButtonDown` calls `DragMove` in the user layout and in the Fullscreen Layout, not during a preview, and not on a button. The window keeps `WS_EX_NOACTIVATE` and the `WM_MOUSEACTIVATE` hook with `MA_NOACTIVATE`, so the move loop of Windows does not activate it. After a drag:

- In the user layout: the agent saves `LastUserX` and `LastUserY` in widget.json, as before.
- In the Fullscreen Layout: the agent keeps the new position until the Fullscreen Layout ends. It does not change the saved user layout and not the corner of the settings, so the requirement "The widget leaves the Fullscreen Layout when the Fullscreen Window stops" stays true.

### D8. Position inside a work area (Domain, pure)

`WidgetPlacement.KeepInside(Rect widget, IReadOnlyList<Rect> workAreas)` returns the position of the widget. A widget that is fully inside one work area keeps its position. Else it moves into the work area with the largest overlap (or the nearest one, if no area overlaps), at least 0 DIP from each edge. The agent calls it at the start (after the position of widget.json) and at `SystemEvents.DisplaySettingsChanged`. The work areas come from `System.Windows.Forms.Screen.AllScreens`, divided by the DPI scale of the widget (`VisualTreeHelper.GetDpi`). A moved position in the user layout goes to widget.json.

### D9. Topmost, not in Alt+Tab, not click-through

`Window_SourceInitialized` adds `WS_EX_TOOLWINDOW` to `WS_EX_NOACTIVATE`. The widget does not set `WS_EX_TRANSPARENT`: the child must be able to click and drag it. At each check of the Fullscreen Layout (every 2 seconds) the widget calls `SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE)`, as the Notice Overlay does, so that a game that makes its own window topmost does not cover it.

### D10. No overlap with the Notice Overlay

`WidgetPlacement.NoticeTop(Rect notice, Rect? widget, double monitorBottom, double gap)` returns the top of the Notice Overlay. Without a widget, or if the notice at its normal place does not intersect the widget, it is the normal top. Else it is `widget.Bottom + gap`, or `widget.Top - gap - notice.Height` if the notice does not fit below the widget on the monitor. `NoticeOverlayWindow` gets a function that gives the rectangle of the widget (null if the widget is hidden) and uses `NoticeTop` at each placement and at each `KeepOnTop` (every second while a notice shows), so a drag of the widget during a notice moves the notice too. Because the overlay is placed again each second, it also follows the monitor of the foreground window while it shows; before, it stayed on the monitor of its first placement. The gap is 8 DIP. The widget rectangle is the visible card, without the shadow margin.

### D11. WinAPI and storage

New WinAPI calls: `SetWindowPos` in `WidgetWindow` (D9). The other calls (`GetWindowLongPtrW`, `SetWindowLongPtrW`, `MonitorFromWindow`, `GetMonitorInfoW`) exist already. New field in widget.json (a file of the child in `%LOCALAPPDATA%`): `UserCollapsed`. No new table or column. widget.json is data of the child; it changes only the display, never a limit.

## Risks / Trade-offs

- [The countdown shows 0 for up to 60 seconds] → The Break starts at the next break tick. The text "Pause gleich" covers this time.
- [A Rest of M minutes or more resets Continuous Use only at the unlock] → The widget is not visible during a lock. The first status answer after the unlock gives the new value.
- [A notice below a widget at the top center hides more of a game] → The notice moves only if it would cover the widget. Its normal place stays the top center.
- [Mixed DPI of two monitors] → The agent is system DPI aware, as before. The work areas use the DPI scale of the widget. A small error on a monitor with another scale is possible; the result is still inside the virtual screen.

## Migration Plan

No migration. An older widget.json has no `UserCollapsed` and gets the default (the Compact Counter). An older position outside all work areas moves into a work area at the first start.
