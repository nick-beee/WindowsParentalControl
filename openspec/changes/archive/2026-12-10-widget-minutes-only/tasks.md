# Tasks

## 1. Domain (pure, xUnit on the Mac)

- [x] 1.1 `AgentTexts`: the keys `widget_time_minutes`, `widget_time_hours` and `widget_time_hours_minutes` (de, en); `WidgetTime(texts, seconds)` with the minutes rounded up; `TodayLeft` uses it (design D1, D2).
- [x] 1.2 `AgentTexts.BreakInSplit(texts, seconds)`: the split of `widget_break_in` at `{minutes}` (design D3).
- [x] 1.3 xUnit tests: `WidgetTime` and `TodayLeft` for 0, 1, 60, 61, 2537, 3541, 3600, 3923 and 7200 seconds in "de" and "en"; `BreakInSplit` for a number, for 0 seconds and for a text with a plural form.

## 2. Session Agent (WPF)

- [x] 2.1 `WidgetWindow`: `CountdownText` and `MiniCountdownText` use the minute text (design D1).
- [x] 2.2 `WidgetWindow`: the Break rows are three Runs with a larger, bold number (design D3).
- [x] 2.3 `WidgetWindow.xaml`: the big countdown line in Segoe UI in a `Viewbox` with `StretchDirection="DownOnly"`; the Compact Counter 250 wide (design D4).
- [x] 2.4 A source test in `tests/ParentalControl.Domain.Tests/Widget`: the widget uses `BreakInSplit` and `WidgetTime(_texts, …)`, and the big line is in a `Viewbox` that only shrinks.

## 3. Checks

- [x] 3.1 `dotnet test tests/ParentalControl.Domain.Tests` and `dotnet build -p:EnableWindowsTargeting=true` on the Mac.
- [x] 3.2 VM 103 (Windows 11): install the build, sign in as `Kid` with a Break Rule on, and take screenshots of the Compact Counter and the big form. The number must not clip and the row must stay aligned. Record in `docs/test-runs/2026-12-10-widget-minutes-only-vm103.md`.
  - Done: PASS on 2026-12-10, see `docs/test-runs/2026-12-10-widget-minutes-only-vm103.md`. `WINVM=winvm11 scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED`.
  - Done: the Compact Counter in the Fullscreen Layout (opacity 0.6) on VM 103 too, on request of the parent: the larger number stays readable.
