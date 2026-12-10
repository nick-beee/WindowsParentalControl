# Spec Delta

## MODIFIED Requirements

### Requirement: The widget takes the Fullscreen Layout for a fullscreen foreground window
When the foreground window covers its whole monitor and is not a window of the Windows shell (desktop, taskbar, Start), the widget SHALL take the Fullscreen Layout within 2 seconds and SHALL remember that window as the Fullscreen Window. The widget SHALL check the foreground window one time when it starts. The Fullscreen Layout SHALL keep the settings of the widget: the corner, the target monitor, the opacity and the collapse on one monitor.

#### Scenario: Game in borderless fullscreen
- **WHEN** the Restricted User has one monitor, the setting "collapse on one monitor" is on, and a game window that covers the monitor comes to the front
- **THEN** within 2 seconds the widget shows the Compact Counter in the corner of the settings, at the opacity of the settings

#### Scenario: Agent start during a game
- **WHEN** the Session Agent starts while a fullscreen game window is in front
- **THEN** the widget shows the Fullscreen Layout from its first display, not the big form

#### Scenario: Desktop
- **WHEN** the desktop or the taskbar is the foreground window
- **THEN** the widget does not take the Fullscreen Layout

## ADDED Requirements

### Requirement: The widget shows the Break Countdown
The widget SHALL show the Break Countdown of the last status answer in both forms: in the Compact Counter as a row above the remaining time, and in the big form as a line under the Schedule Window line. The text SHALL give whole minutes, rounded up ("Pause in 12 Min."), and "Pause gleich" for 0 seconds. The widget SHALL hide the row and the line when the status answer has no Break Countdown.

#### Scenario: Break Rule on
- **WHEN** the status answer gives a Break Countdown of 720 seconds and a remaining time of 3923 seconds
- **THEN** the Compact Counter shows "⏸ Pause in 12 Min." and "⏱ Heute noch 1:05:23"

### Requirement: The widget counts the Break Countdown down between two status answers
The widget SHALL count the Break Countdown down by 1 each second while the session is unlocked, never below 0, as it counts the remaining time. It SHALL take the value of each new status answer.

#### Scenario: One minute without a status answer
- **WHEN** the widget shows "Pause in 12 Min." for 720 seconds and gets no status answer for 60 seconds
- **THEN** it shows "Pause in 11 Min."

#### Scenario: Breaks off today
- **WHEN** the parent sets "Pausen heute aus" and the next status answer has no Break Countdown
- **THEN** within 5 seconds the widget hides the Break row and shows only "⏱ Heute noch …"

#### Scenario: Older service
- **WHEN** the agent gets a status answer of a service without this change
- **THEN** the widget shows no Break row and shows the remaining time as before

### Requirement: The Compact Counter in the style of the Notice Overlay
The small form of the widget SHALL be the Compact Counter: a card with the background, the border, the corner radius, the shadow and the text colour of the Notice Overlay, with the row of the Break Countdown and the row "⏱ Heute noch" with the remaining time. The big form and the decline toast SHALL use the same card style. A button on the card SHALL open the big form, which keeps its request button, its settings button and its button back to the Compact Counter.

#### Scenario: Look of the counter
- **WHEN** a Child Notice shows while the Compact Counter shows
- **THEN** both have the same dark card, the same corner radius and the same shadow

### Requirement: The first form is the Compact Counter at the top right
The first start of the widget SHALL show the Compact Counter at the top right of the work area of the primary monitor. The widget SHALL keep the last form that the child chose in widget.json.

#### Scenario: First start
- **WHEN** the Session Agent of the child starts without a widget.json
- **THEN** the Compact Counter shows at the top right of the primary monitor

#### Scenario: Request from the Compact Counter
- **WHEN** the child clicks the button on the Compact Counter
- **THEN** the big form shows with the request button "Mehr Zeit wünschen"
- **AND** after a collapse and an expand the big form shows all of its lines, also the Break line

### Requirement: The child can drag the widget without an activation
The child SHALL be able to drag the widget in the user layout and in the Fullscreen Layout, but not during a preview. A click or a drag SHALL NOT activate the widget and SHALL NOT take the keyboard focus from the foreground window. A drag in the user layout SHALL save the position in widget.json. A drag in the Fullscreen Layout SHALL keep the new position until the Fullscreen Layout ends and SHALL NOT change the saved user layout.

#### Scenario: Drag during a game
- **WHEN** a borderless fullscreen game is the foreground window and the child drags the Compact Counter to another place
- **THEN** the counter stays at the new place
- **AND** the game stays the foreground window and keeps the keyboard input
- **AND** when the game ends, the widget returns to its position from before the game

#### Scenario: Drag on the desktop
- **WHEN** no fullscreen window is in front and the child drags the widget, and then the agent starts again
- **THEN** the widget shows at the new place

### Requirement: The widget stays inside a work area
At the start and after a change of the resolution or of the monitors, the widget SHALL move into the work area of a monitor if it is not fully inside one: into the work area with the largest overlap, or the nearest work area if none overlaps. A widget that is fully inside a work area SHALL keep its position.

#### Scenario: Second monitor removed
- **WHEN** the widget is on a second monitor and the child removes that monitor
- **THEN** the widget moves fully into the work area of the remaining monitor

#### Scenario: Lower resolution
- **WHEN** the saved position is at the right edge of a 1920-pixel screen and the resolution changes to 1280 × 720
- **THEN** the widget shows fully inside the screen

### Requirement: The widget stays on top without an activation
The widget SHALL be a topmost window that is not in the taskbar or in Alt+Tab and that never takes the activation. It SHALL NOT let a click through, so that the child can drag it and use its buttons. The widget SHALL put itself on top of the other topmost windows again at least every 2 seconds, without an activation.

#### Scenario: Game with a topmost window
- **WHEN** a borderless game makes its own window topmost
- **THEN** within 2 seconds the widget shows over the game again
- **AND** the game stays the foreground window

#### Scenario: Alt+Tab
- **WHEN** the child presses Alt+Tab
- **THEN** the list does not show the widget
