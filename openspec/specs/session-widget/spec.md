# session-widget Specification

## Purpose
The widget of the Session Agent shows the remaining time to the Restricted User. This capability defines how the widget behaves while a fullscreen window, for example a game, is in front.

## Requirements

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

### Requirement: A short foreground change keeps the Fullscreen Layout
While the Fullscreen Window still exists, is visible, is not minimized, is not cloaked and covers its monitor, another foreground window SHALL start a Fullscreen Hold. During the hold the widget SHALL keep the Fullscreen Layout. The hold SHALL end when the Fullscreen Window is in front again. A check without a foreground window SHALL keep the Fullscreen Layout and SHALL NOT start a hold.

#### Scenario: Notification during a game
- **WHEN** the game is the Fullscreen Window and a notification window of Windows takes the foreground for 5 seconds, and then the game is in front again
- **THEN** the widget stays in the Fullscreen Layout during and after the notification

#### Scenario: Popup of another program
- **WHEN** the game is the Fullscreen Window and a popup window of another program is in front for 10 seconds while the game stays open over the monitor
- **THEN** the widget stays in the Fullscreen Layout

#### Scenario: Two short changes
- **WHEN** a popup is in front for 15 seconds, the game is in front again for one check, and then another popup is in front for 15 seconds
- **THEN** the widget stays in the Fullscreen Layout, because each return of the game ends the hold

### Requirement: The Fullscreen Hold lasts at most 20 seconds
If windows other than the Fullscreen Window stay in front for 20 seconds without a return of the Fullscreen Window, the widget SHALL restore the user layout at the next check.

#### Scenario: Child changes to another program behind the game
- **WHEN** the child changes with Alt+Tab from a borderless game to a browser, and the game window stays open, not minimized and over the monitor
- **THEN** the widget restores the user layout between 20 and 22 seconds after the change

#### Scenario: Back to the game
- **WHEN** the widget restored the user layout after a hold, and the child brings the game to the front again
- **THEN** within 2 seconds the widget takes the Fullscreen Layout again

### Requirement: The widget leaves the Fullscreen Layout when the Fullscreen Window stops
The widget SHALL restore the user layout at the first check after the Fullscreen Window closed, was minimized, was hidden, was cloaked (for example on another virtual desktop) or stopped to cover its monitor. A window handle that now belongs to another process SHALL count as a closed Fullscreen Window. The user layout SHALL be the position and the collapse state of the widget from before the Fullscreen Layout.

#### Scenario: Game minimized
- **WHEN** the child minimizes the game
- **THEN** within 2 seconds the widget returns to its position and size from before the game

#### Scenario: Game closed
- **WHEN** the child closes the game
- **THEN** within 2 seconds the widget returns to its position and size from before the game

#### Scenario: Other virtual desktop
- **WHEN** the child changes to another virtual desktop while the game stays open on the first one
- **THEN** within 2 seconds the widget returns to its user layout

#### Scenario: Game changes to a window
- **WHEN** the game changes from fullscreen to a window that does not cover the monitor
- **THEN** within 2 seconds the widget returns to its user layout

### Requirement: A new fullscreen window becomes the Fullscreen Window
When a fullscreen foreground window other than the Fullscreen Window comes to the front, the widget SHALL keep the Fullscreen Layout and SHALL remember the new window as the Fullscreen Window. A running Fullscreen Hold SHALL end.

#### Scenario: Game opens its main window after a fullscreen launcher
- **WHEN** a fullscreen launcher window of a game is the Fullscreen Window, and the game opens its fullscreen main window and closes the launcher
- **THEN** the widget stays in the Fullscreen Layout, and the end of the main window later restores the user layout

### Requirement: The agent logs each change of the Fullscreen Layout
The Session Agent SHALL write one Information line to its log when the Fullscreen Layout starts, when a new window becomes the Fullscreen Window, when a Fullscreen Hold starts and when the Fullscreen Layout ends. Each line SHALL name the reason, the window class of the foreground window and its process name. A line SHALL NOT contain a window title. A check without a change SHALL write no line.

#### Scenario: Notification during a game
- **WHEN** a notification window takes the foreground during a game for 5 seconds
- **THEN** the agent log has one line for the start of the hold with the class and the process name of the notification window, and no line for each check

#### Scenario: Game minimized
- **WHEN** the child minimizes the game
- **THEN** the agent log has one line for the end of the Fullscreen Layout with the reason "minimized"

### Requirement: The preview returns to the current layout
The preview of the settings SHALL show the Fullscreen Layout of the new settings for 8 seconds. At its end the widget SHALL take the Fullscreen Layout if a Fullscreen Window is still in front or held, and the user layout if not. A preview SHALL NOT replace the saved user layout with a corner position.

#### Scenario: Preview during a game
- **WHEN** the child opens the settings during a fullscreen game and clicks the preview
- **THEN** after 8 seconds the widget takes the Fullscreen Layout if the game is still the Fullscreen Window, and the user layout if a Fullscreen Hold ended in the meantime
- **AND** when the game ends, the widget returns to its position from before the game, not to a corner

#### Scenario: Preview without a game
- **WHEN** the child clicks the preview while no fullscreen window is in front
- **THEN** after 8 seconds the widget returns to its position and size from before the preview

### Requirement: The Fullscreen Layout changes only the widget
The Fullscreen Layout, the Fullscreen Hold and their end SHALL change only the position, the size and the opacity of the widget. They SHALL NOT lock the session, suspend a process, close a program or change a time.

#### Scenario: Game minimized during a Category Break
- **WHEN** the widget leaves the Fullscreen Layout during a running Category Break
- **THEN** the Category Break, the Suspended Apps and the remaining time stay as they were

### Requirement: The widget shows the Break Countdown
The widget SHALL show the Break Countdown of the last status answer in both forms: in the Compact Counter as a row above the remaining time, and in the big form as a line under the Schedule Window line. The text SHALL give whole minutes, rounded up ("Pause in 12 Min."), and "Pause gleich" for 0 seconds. The widget SHALL hide the row and the line when the status answer has no Break Countdown.

#### Scenario: Break Rule on
- **WHEN** the status answer gives a Break Countdown of 720 seconds and a remaining time of 3923 seconds
- **THEN** the Compact Counter shows "⏸ Pause in 12 Min." and "⏱ Heute noch 1 Std. 6 Min."
- **AND** the number "12" is larger than the words "Pause in" and "Min.", and the row stays on one line

### Requirement: The look of the Break Countdown row
The number of the minutes SHALL be larger and bolder than the words of the row; "Pause gleich" has no number and keeps one size. The widget SHALL take the words from the text `widget_break_in` of the Language Preset.

#### Scenario: Break now
- **WHEN** the Break Countdown of the widget is 0 seconds
- **THEN** the row shows "⏸ Pause gleich" in one size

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
