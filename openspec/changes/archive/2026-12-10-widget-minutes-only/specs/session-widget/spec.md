# Spec Delta

## MODIFIED Requirements

### Requirement: The widget shows the Break Countdown
The widget SHALL show the Break Countdown of the last status answer in both forms: in the Compact Counter as a row above the remaining time, and in the big form as a line under the Schedule Window line. The text SHALL give whole minutes, rounded up ("Pause in 12 Min."), and "Pause gleich" for 0 seconds. The number of the minutes SHALL be larger and bolder than the words of the row; "Pause gleich" has no number and keeps one size. The widget SHALL take the words from the text `widget_break_in` of the Language Preset. The widget SHALL hide the row and the line when the status answer has no Break Countdown.

#### Scenario: Break Rule on
- **WHEN** the status answer gives a Break Countdown of 720 seconds and a remaining time of 3923 seconds
- **THEN** the Compact Counter shows "⏸ Pause in 12 Min." and "⏱ Heute noch 1 Std. 6 Min."
- **AND** the number "12" is larger than the words "Pause in" and "Min.", and the row stays on one line

#### Scenario: Break now
- **WHEN** the Break Countdown of the widget is 0 seconds
- **THEN** the row shows "⏸ Pause gleich" in one size

## ADDED Requirements

### Requirement: The widget shows the remaining time in whole minutes
The widget SHALL show the remaining time of today in both forms in whole minutes, rounded up, with no seconds: "42 Min." under 60 minutes, "1 Std. 6 Min." from 60 minutes, "2 Std." for whole hours, and "0 Min." for 0 seconds or less. The Compact Counter SHALL show it in the row "⏱ Heute noch …", and the big form in its countdown line, on one line inside the card. The widget SHALL still count down each second.

#### Scenario: More than one hour
- **WHEN** the remaining time is 3923 seconds
- **THEN** the Compact Counter shows "⏱ Heute noch 1 Std. 6 Min." and the big form shows "1 Std. 6 Min."

#### Scenario: Less than one hour
- **WHEN** the remaining time is 2537 seconds
- **THEN** the Compact Counter shows "⏱ Heute noch 43 Min."

#### Scenario: Whole hours
- **WHEN** the remaining time is between 3541 and 3600 seconds
- **THEN** the widget shows "1 Std.", not "60 Min."

#### Scenario: Last seconds
- **WHEN** the remaining time is 1 to 60 seconds
- **THEN** the widget shows "1 Min.", not "0 Min."

#### Scenario: No time left
- **WHEN** the remaining time is 0 seconds
- **THEN** the widget shows "0 Min."
