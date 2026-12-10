# Design

## Context

See proposal.md for the request of the parent and the spec delta for the required behaviour.

The current code (change `widget-break-countdown`):

- `AgentTexts.WidgetTime(seconds)` gives "mm:ss" or "h:mm:ss" with no text set. The big form shows it in `CountdownText` (Consolas 28, ExtraBold). `AgentTexts.TodayLeft` puts it into `widget_today_left` ("Heute noch {time}") for `MiniCountdownText` of the Compact Counter.
- `AgentTexts.BreakIn(texts, seconds)` gives "Pause in {minutes} Min." with the minutes rounded up, or "Pause gleich". The widget sets it as plain text into `MiniBreakText` (14) and `BreakText` (13).
- `WidgetWindow` counts `_remainingSeconds` and `_breakInSeconds` down each second and calls `UpdateDisplay`.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-10.

## Decisions

### D1. The minutes round up, as the Break Countdown does

`WidgetTime(texts, seconds)` computes `minutes = (seconds + 59) / 60` first, then the hours and the rest. So 3541 to 3600 seconds give "1 Std.", 1 to 60 seconds give "1 Min.", and 0 seconds or less give "0 Min.". The widget never shows "0 Min." while time is left, and it shows the same rounding as "Pause in 12 Min.".

The tray tooltip (`RemainingTooltip`) rounds down and stays as it is. The two can differ by 1 minute. This is acceptable: the tooltip shows only on a hover.

Rejected: a round down. It shows "0 Min." in the last minute while the child still can use the PC.

### D2. Three text keys for the minute format

The format comes from three new keys of `AgentTexts`, with the same placeholders in both presets:

| Key | de | en |
|---|---|---|
| `widget_time_minutes` | `{minutes} Min.` | `{minutes} min` |
| `widget_time_hours` | `{hours} Std.` | `{hours} h` |
| `widget_time_hours_minutes` | `{hours} Std. {minutes} Min.` | `{hours} h {minutes} min` |

`WidgetTime` takes the `TextSet` now. The catalog has only the presets "de" and "en"; "id" gives "de" (`remove-indonesian-texts`).

### D3. The Break number as its own Run

`AgentTexts.BreakInParts(texts, seconds)` gives the parts of the row: the text before the number, the number, and the text after it. It finds the placeholder `{minutes}` in the raw text `widget_break_in` and fills the two outer parts with the same values, so a plural form `{minutes|Minute|Minuten}` in the words stays correct. For 0 seconds or less, or for a text without a plain `{minutes}`, it gives the whole text as the first part and no number.

The widget clears the `Inlines` of `MiniBreakText` and `BreakText` and adds three `Run`s. Only the middle Run gets a larger size (18) and the weight Bold. The Runs get no own colour, so the amber colour of the last 5 minutes still comes from the `Foreground` of the `TextBlock`. The Runs share one baseline, and the icon stays centred on the row.

Rejected: two `TextBlock`s in a `StackPanel`. They do not share a baseline, and the text key would have to split into two keys.

### D4. The big countdown line fits the card

The big form has about 194 px for its countdown line. "1 Std. 6 Min." in Consolas 28 needs about 200 px, so the line does not fit. The monospace font was only there for the change of the seconds. The line gets the font of the rest of the card (Segoe UI) at a smaller size, and a `Viewbox` with `StretchDirection="DownOnly"` makes a long text (two digits of hours) smaller instead of a clip. The VM screenshots check the widest real text.

The Compact Counter gets the same check for "Heute noch 1 Std. 59 Min.". If the row does not fit the card, the card gets wider; the row never wraps or clips.

## Risks

- A wider Compact Counter covers a bit more of the screen. The card stays at the corner of the settings.
