# Proposal

## Why

The parent looked at the widget of the change `widget-break-countdown` on 2026-12-10 and asked for two changes:

1. The widget shows the remaining time of today with seconds: "⏱ Heute noch 1:05:23" in the Compact Counter and "1:05:23" or "42:17" in the big form. The seconds have no use for a child of 10 years. They change each second and pull the attention of the child from the game or the homework.
2. The number of the Break Countdown ("⏸ Pause in 12 Min.") is the important part of the row. It must be a bit larger than the words, so that the child sees it at a glance.

## What Changes

- **Remaining time in whole minutes.** Both forms of the widget show the remaining time of today in whole minutes, rounded up, with no seconds: "42 Min." under 60 minutes, "1 Std. 6 Min." from 60 minutes, "2 Std." for whole hours, and "0 Min." for 0 seconds or less. The rounding is the same as that of the Break Countdown, so the widget never shows "0 Min." while time is left. The Compact Counter shows "⏱ Heute noch 1 Std. 6 Min.". The big form shows the same text in its big countdown line. The English preset gets the same shape ("42 min", "1 h 6 min", "2 h").
- **Larger number of the Break Countdown.** In both forms the number of "Pause in 12 Min." is larger and bold. The words keep their size. "Pause gleich" has no number and does not change. The widget builds the row from the text key `widget_break_in` with a split at the placeholder `{minutes}`, so the text stays in the text catalog of the Language Preset.
- The widget still counts both values down each second between two status answers. Only the shown text changes, one time per minute.
- Decided by the orchestrator under the user's delegation, 2026-12-10: the rounding up, the formats of both presets, the size of the number, and a smaller font of the big countdown line only if the text does not fit. See design.md.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `session-widget`: the requirement "The widget shows the Break Countdown" gets the larger number and the new scenario text "⏱ Heute noch 1 Std. 6 Min.". A new requirement gives the minute format of the remaining time.

## Out of scope

- The tray tooltip ("Parental Control: noch 1 Std. 5 Min."). It rounds down and does not change.
- The time of the decline toast (a clock time) and the countdown of the Interactive Session Prompt.
- A change of a limit, a lock, a suspension or a Break. The change is a display only. It does not lock a session, suspend a process or close a program.
- A new setting in the web admin, the Admin app or the Policy Server.
