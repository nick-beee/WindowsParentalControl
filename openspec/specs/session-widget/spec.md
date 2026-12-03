# session-widget Specification

## Purpose
The widget of the Session Agent shows the remaining time to the Restricted User. This capability defines how the widget behaves while a fullscreen window, for example a game, is in front.

## Requirements

### Requirement: The widget takes the Fullscreen Layout for a fullscreen foreground window
When the foreground window covers its whole monitor and is not a window of the Windows shell (desktop, taskbar, Start), the widget SHALL take the Fullscreen Layout within 2 seconds and SHALL remember that window as the Fullscreen Window. The widget SHALL check the foreground window one time when it starts. The Fullscreen Layout SHALL keep the settings of the widget: the corner, the target monitor, the opacity and the collapse on one monitor.

#### Scenario: Game in borderless fullscreen
- **WHEN** the Restricted User has one monitor, the setting "collapse on one monitor" is on, and a game window that covers the monitor comes to the front
- **THEN** within 2 seconds the widget collapses to the small pill in the corner of the settings, at the opacity of the settings

#### Scenario: Agent start during a game
- **WHEN** the Session Agent starts while a fullscreen game window is in front
- **THEN** the widget shows the Fullscreen Layout from its first display, not the big widget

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
