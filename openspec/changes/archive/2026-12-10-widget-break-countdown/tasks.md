# Tasks

## 1. Domain: pure logic

- [x] 1.1 Add `BreakCountdown.SecondsUntilBreak` in `src/ParentalControl.Domain/Breaks/` (design D2). Verify with xUnit tests in `tests/ParentalControl.Domain.Tests/Breaks/BreakCountdownTests.cs`: a rule that is off gives null; a running Break gives null; a stored Break whose end is past counts from 0; `MinutesUntilOtherLock` 0 gives null; a day end 5 minutes or less after the Break Point gives null, 6 minutes after it gives a value; a new plan basis gives the new Break Point; a stored point after the 5-minute warning stays; the seconds since the count reduce the value by at most 59; the value is never below 0.
- [x] 1.2 Add the field `breakInSeconds` to `AgentStatus` (design D1). Verify: `Largest_status_answer_fits_in_one_frame` sets it and passes.
- [x] 1.3 Add the keys `widget_break_in`, `widget_break_now`, `widget_today_left` and the methods `AgentTexts.BreakIn` and `AgentTexts.TodayLeft` (design D6). Move the time format of the widget to the Domain (`AgentTexts.WidgetTime`). Verify with xUnit tests: 720 s gives "Pause in 12 Min.", 61 s gives "Pause in 2 Min.", 0 s gives "Pause gleich", 3923 s gives "Heute noch 1:05:23", 59 s gives "Heute noch 00:59"; the English texts follow the same rules.
- [x] 1.4 Add `WidgetPlacement.KeepInside` and `WidgetPlacement.NoticeTop` in `src/ParentalControl.Domain/Widget/` (design D8, D10). Verify with xUnit tests: a widget inside an area keeps its place; a widget on a removed monitor moves into the remaining area; a widget across the right edge moves left; a notice that does not intersect the widget keeps its top; a notice that intersects goes below the widget, or above it at the bottom of the monitor.
- [x] 1.5 Add the terms Break Countdown and Compact Counter to `GLOSSARY.md`.

## 2. Service

- [x] 2.1 Add `BreakEnforcer.SecondsUntilNextBreak(userId, secondsSinceCount)` (design D3) and set `breakInSeconds` in the path of a Restricted User of `AgentRequests.Status`. Verify: the build passes; a source test checks that `AgentRequests.cs` sets `breakInSeconds` and that `SecondsUntilNextBreak` does not call `Apply(`.

## 3. Session Agent

- [x] 3.1 Add `breakInSeconds` to `AgentStatusResponse` and pass it to the widget in `AgentController` (design D1, D4). Verify: the build passes.
- [x] 3.2 Restyle `WidgetWindow.xaml` to the card style of the Notice Overlay with the Compact Counter and the big form, `SizeToContent`, the Break rows, and the local tick (design D4, D5). Add `UserCollapsed` to `WidgetSettings`. Verify: `dotnet build -p:EnableWindowsTargeting=true` passes.
- [x] 3.3 Allow the drag in the Fullscreen Layout without a change of the user layout, add `WS_EX_TOOLWINDOW`, `KeepOnTop` every 2 seconds, and `KeepInside` at the start and at `DisplaySettingsChanged` (design D7, D8, D9). Verify: the build passes; a source test checks that `WidgetWindow.xaml.cs` sets `WS_EX_NOACTIVATE` and `WS_EX_TOOLWINDOW`, does not set `WS_EX_TRANSPARENT`, and does not call `Activate(` or `Focus(`.
- [x] 3.4 Give `NoticeOverlayWindow` the rectangle of the widget and place it with `NoticeTop` at each show and each `KeepOnTop` (design D10). Verify: the build passes.

## 4. Verification

- [x] 4.1 On the Mac: `dotnet build -p:EnableWindowsTargeting=true` passes, `dotnet test tests/ParentalControl.Domain.Tests` passes, `openspec validate widget-break-countdown --strict` passes. CI is green.
- [x] 4.2 Run `scripts/vm-test.sh` on VM 102 (only VM 102 runs). Expect: `ALL ASSERTIONS PASSED`.
  - Done on 2026-12-09 with 624451a.
- [x] 4.3 On VM 103 (Windows 11, snapshot `w11-base`, VM 102 stopped, `Kid` restricted, `Kid` signed in on the Proxmox console, not RDP). Install the build of this branch. Set the Break Rule of `Kid` to on, 10 minutes of use, 5 minutes of break, and a daily allowance large enough that the day does not end near the Break.
  1. Sign in `Kid` without a widget.json. Expect: the Compact Counter at the top right with "⏸ Pause in N Min." and "⏱ Heute noch …", in the card style of the Notice Overlay. Take a console screenshot.
  2. Click "+", then "−", then "+". Expect: the big form with all lines (also the Break line and the request button), not cut. Take a screenshot.
  3. Start `TestGame fullscreen=on` as `Kid`. Expect: within 2 seconds the Compact Counter in the corner of the settings at the opacity of the settings, over the game. Take a screenshot.
  4. During the game, drag the counter. Expect: it moves; the game stays the foreground window (`GetForegroundWindow` probe) and keeps the keyboard input. Close the game. Expect: the widget returns to its place from before the game.
  5. Drag the counter to the top center and send a Child Notice (grant Bonus Minutes). Expect: the overlay shows below the counter, no overlap. Take a screenshot.
  6. Set "Pausen heute aus" in the web admin. Expect: within about 5 seconds the Break row hides; the remaining time stays.
  7. Turn the Breaks on again and wait for the countdown to reach 0. Expect: "Pause gleich", and the Break starts within about 60 seconds (lock with the Break message).
  8. Expect in all steps: no closed or ended program of `Kid` (service log).
  Record the run in `docs/test-runs/`. Roll VM 103 back to `w11-base` afterwards.
  - Done on 2026-12-09, see `docs/test-runs/2026-12-09-widget-break-countdown-vm103.md`. Step 1 first put the counter 5 px from the edge: the window had no size before its first layout. The fix places it at the first size change.

## Workflow follow-up

- The final test is on the child's PC with the next release. This change cuts no release.
- Archive the change in a separate small PR after the VM checks.
