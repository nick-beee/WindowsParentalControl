# child-notices Specification

## Purpose
Shows the session messages of the service to the user of a session without a change of the keyboard focus: the Session Agent shows them as Child Notices in the Notice Overlay, and the service falls back to the message box of Windows when no agent takes them.

## Requirements

### Requirement: The service sends a message without a wait as a Child Notice
For each session message without a wait, the service SHALL make a Child Notice for the Session Agent of that session, if that agent sent a status poll in the last 12 seconds and the message has a title of at most 100 and a text of at most 300 characters. Else it SHALL send the message box of Windows at once, as before. A session message with a wait SHALL stay a message box.

#### Scenario: Allowance warning during a game
- **WHEN** the agent of the child polls every 5 seconds and 5 minutes of the Allowance Time remain
- **THEN** the child gets the warning as a Child Notice
- **AND** the service sends no message box for it

#### Scenario: No agent in the session
- **WHEN** the last status poll of the agent of the session is 30 seconds old and a Break warning is due
- **THEN** the service sends the warning as a message box of Windows at once

#### Scenario: Long parent message
- **WHEN** the parent locks the session with a countdown and a message of 400 characters
- **THEN** the child gets the whole message as a message box of Windows

#### Scenario: Limit reached
- **WHEN** the Allowance Time ends and the service sends its message before the lock
- **THEN** the message is a message box of Windows, as before

### Requirement: A Child Notice that the agent does not confirm falls back to the message box
The service SHALL send a Child Notice as a message box of Windows, and drop it, if the Session Agent did not confirm it within 20 seconds after its creation. It SHALL send each message at most once: either as a Child Notice that the agent confirmed, or as a message box.

#### Scenario: Agent hangs
- **WHEN** the agent stops to poll right after the service made a Child Notice
- **THEN** the child gets the message as a message box of Windows 20 seconds after its creation

#### Scenario: Confirmed notice
- **WHEN** the agent confirms a Child Notice 5 seconds after its creation
- **THEN** the service sends no message box for it

### Requirement: The service keeps a cap of Child Notices per session
The service SHALL keep at most 10 open Child Notices per session. For an 11th notice it SHALL send the oldest open notice as a message box of Windows and drop it. At the end of a session it SHALL drop the open notices of that session.

#### Scenario: Many messages at once
- **WHEN** the agent confirms nothing and the service makes 11 Child Notices for one session within one second
- **THEN** the oldest notice goes out at once as a message box
- **AND** 10 notices stay open

### Requirement: The Notice Overlay never takes the focus
The Session Agent SHALL show each Child Notice in the Notice Overlay: a topmost window at the top center of the monitor of the foreground window. The overlay SHALL NOT take the activation or the keyboard focus, SHALL let each mouse click through to the window below it, SHALL have no button, and SHALL NOT show in the taskbar or in Alt+Tab.

#### Scenario: Warning over a borderless fullscreen game
- **WHEN** a game in borderless fullscreen is the foreground window and a Break warning comes
- **THEN** the overlay shows the warning over the game
- **AND** the game stays the foreground window, keeps the keyboard input and is not minimized

#### Scenario: Click on the overlay
- **WHEN** the child clicks on the overlay during a game
- **THEN** the click goes to the game and the game stays the foreground window

### Requirement: The Notice Overlay keeps clear of the widget
If the overlay at the top center would cover the visible widget, the overlay SHALL move below the widget, or above it if there is no space below the widget on the monitor. The overlay SHALL follow a drag of the widget within 1 second.

#### Scenario: Widget at the top center
- **WHEN** the child dragged the Compact Counter to the top center of the monitor and a Child Notice comes
- **THEN** the overlay shows below the Compact Counter, and the two do not overlap

#### Scenario: Widget at the top right
- **WHEN** the Compact Counter is at the top right of a monitor of 1920 × 1080 and a Child Notice comes
- **THEN** the overlay shows at the top center, as before

### Requirement: The display time depends on the kind of the notice
The Notice Overlay SHALL show an information notice for 10 seconds and a warning for 15 seconds. A final warning SHALL stay for its hold time, at most 90 seconds. A final warning is a warning 1 minute or less before a Break, the end of the Allowance Time or the Schedule Window end (hold time 60 seconds), and a remote lock countdown of 15 seconds or more (hold time: the countdown).

#### Scenario: Request answer
- **WHEN** the parent approves 15 Bonus Minutes
- **THEN** the overlay shows the message for 10 seconds and then hides

#### Scenario: Short countdown
- **WHEN** the parent locks the session with a countdown of 10 seconds
- **THEN** the child gets the countdown as a message box of Windows, as before

#### Scenario: Last minute
- **WHEN** 1 minute of the Allowance Time remains
- **THEN** the overlay shows the warning for 60 seconds, unless another notice or a lock ends it earlier

### Requirement: Warnings play a short sound
The Session Agent SHALL play a short system sound when the overlay shows a warning or a final warning. It SHALL play no sound for an information notice, except in exclusive fullscreen.

#### Scenario: Information notice
- **WHEN** a game in borderless fullscreen is in front and the parent approves a request
- **THEN** the overlay shows the answer without a sound

### Requirement: The overlay shows one notice at a time
The Notice Overlay SHALL show one Child Notice at a time and keep at most 3 waiting notices, in the order of their creation. A waiting notice SHALL end the shown notice after it showed for 5 seconds. A new notice with the same title and the same text as a waiting notice SHALL replace it. For a 4th waiting notice, the overlay SHALL drop the oldest waiting information notice, else the oldest waiting notice.

#### Scenario: Two messages in one poll
- **WHEN** the agent gets a request answer and a warning in the same status answer
- **THEN** the overlay shows the request answer for 5 seconds and then the warning

#### Scenario: Same title, other text
- **WHEN** two Category Limit warnings with the same title and different texts come in the same status answer
- **THEN** the overlay shows both, one after the other

### Requirement: The overlay drops old notices and warnings at a lock
The Session Agent SHALL NOT show a Child Notice that waited more than 60 seconds. At a lock of the session, it SHALL hide the overlay and drop each warning and final warning, also one that comes during the lock. It SHALL keep each information notice and show it after the unlock; its 60 seconds start at the unlock. A dropped notice SHALL NOT show later, also not as a message box.

#### Scenario: Category Break message before a lock
- **WHEN** a Category Break starts, the agent shows its message, and the fallback lock comes 10 seconds later
- **THEN** the overlay hides at the lock
- **AND** after the unlock, after the end of the Break, the child does not see the message again

#### Scenario: Request answer during a lock
- **WHEN** the session locked at the end of the Allowance Time and the parent then approves 15 Bonus Minutes
- **THEN** the overlay shows the answer after the unlock

### Requirement: Exclusive fullscreen keeps the overlay and adds the sound
When Windows reports a running exclusive Direct3D fullscreen application, the Session Agent SHALL still show the Child Notice in the Notice Overlay, SHALL play the sound for each notice also for an information notice, and SHALL NOT show a message box. It SHALL NOT inject code into the game or hook it.

#### Scenario: Exclusive fullscreen game
- **WHEN** a game runs in exclusive Direct3D fullscreen and a Break warning comes
- **THEN** the agent plays the sound
- **AND** the game is not minimized and keeps the keyboard input

### Requirement: The prompt dialog does not take the focus when it shows
The Session Agent SHALL show the dialog of an Interactive Session Prompt as a topmost window without activation. It SHALL NOT take the keyboard focus when it shows. A click of the user on the dialog SHALL activate it, so that the user can type a reason.

#### Scenario: Parent asks a question during a game
- **WHEN** the parent sends a prompt and a game in borderless fullscreen is the foreground window
- **THEN** the dialog shows over the game and the game keeps the keyboard input

#### Scenario: Child answers
- **WHEN** the child clicks "Nein" in the dialog
- **THEN** the dialog is active and the child can type a reason

### Requirement: Child Notices change no limit
A Child Notice and its confirmation SHALL change no limit, no lock, no Break and no suspension, and SHALL NOT close or end a program. A confirmation of the agent SHALL only stop the fallback of that notice.

#### Scenario: Agent confirms each notice without a display
- **WHEN** code of the child in the agent confirms each Child Notice and shows none
- **THEN** the limits, the Breaks and the locks of the child still apply on time
