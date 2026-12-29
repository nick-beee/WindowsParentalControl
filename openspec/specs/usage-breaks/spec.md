# usage-breaks Specification

## Purpose
Gives a Restricted User a Break of M minutes after N minutes of Continuous Use. A Break locks the session and keeps all programs open.

## Requirements

### Requirement: One Break Rule per Restricted User
Each Restricted User SHALL have one Break Rule for the whole session: on or off, N minutes of use (10 to 240) and M minutes of break (5 to 120). A Restricted User without a stored Break Rule SHALL get the default rule: on, 45 minutes of use, 10 minutes of break. An Administrator or an unrestricted user SHALL get no Break.

#### Scenario: New install
- **WHEN** the service starts with a new database and the parent marks the account `Kid` as a Restricted User
- **THEN** `Kid` has the Break Rule "on, 45 minutes of use, 10 minutes of break"

#### Scenario: Update of an earlier install
- **WHEN** an install without break tables gets this version and has the Restricted User `Kid`
- **THEN** `Kid` has the Break Rule "on, 45 minutes of use, 10 minutes of break"

#### Scenario: Administrator
- **WHEN** an Administrator uses the computer for 3 hours without a lock
- **THEN** the Administrator gets no break warning and no Break

### Requirement: Count Continuous Use in the service
The system SHALL count Continuous Use per Restricted User in whole minutes. It SHALL count the same unlocked session minutes that it adds to the Allowance Time, and nothing more. It SHALL NOT use data from the Session Agent for this count. A locked or disconnected session, a signed-out user and a sleeping PC SHALL add no Continuous Use.

#### Scenario: Unlocked use
- **WHEN** the Restricted User uses an unlocked session for 30 minutes without a lock
- **THEN** Continuous Use is 30 minutes

#### Scenario: Agent samples do not count
- **WHEN** a process of the child sends false Foreground Window samples to `POST /api/agent/activity`
- **THEN** Continuous Use does not change because of these samples

#### Scenario: Locked session
- **WHEN** the session is locked for 5 minutes
- **THEN** Continuous Use does not increase in these 5 minutes

### Requirement: A Rest resets Continuous Use
A Rest is a time without use: the session is locked or disconnected, the user is signed out, or the PC sleeps or is off. When a Rest of at least M minutes ends, the system SHALL set Continuous Use to 0. A shorter Rest SHALL keep the value. A lock of a session that is already locked SHALL NOT move the start of a Rest.

#### Scenario: Lock for 12 minutes
- **WHEN** the Break Rule has M = 10, Continuous Use is 30 minutes, and the child locks the session for 12 minutes
- **THEN** Continuous Use is 0 after the unlock

#### Scenario: Rest one minute too short
- **WHEN** the Break Rule has M = 10, Continuous Use is 30 minutes, and the child locks the session for 9 minutes
- **THEN** Continuous Use is still 30 minutes after the unlock

#### Scenario: Sign-out and sign-in
- **WHEN** Continuous Use is 40 minutes and the child signs out and signs in again 15 minutes later, with M = 10
- **THEN** Continuous Use is 0

#### Scenario: PC off overnight
- **WHEN** the child used the PC for 40 minutes in the evening and starts it again the next morning
- **THEN** Continuous Use is 0

### Requirement: Rest at a service start
A time while the service did not run and the session of the user was unlocked SHALL count neither as use nor as a Rest. If the PC started after the last use, the time from the last use SHALL be a Rest, also if the session is already unlocked at the service start.

#### Scenario: Sign-in before the service runs
- **WHEN** the child used the PC for 40 minutes, the PC was off for 30 minutes, and the child signs in before the service starts, with M = 10
- **THEN** Continuous Use is 0

#### Scenario: Service restart while the child plays
- **WHEN** Continuous Use is 30 minutes and the service restarts after 15 minutes of down time, while the session of the child stays unlocked
- **THEN** Continuous Use is still 30 minutes

### Requirement: Warnings before a Break
The system SHALL send a session message to the child when 5 minutes and when 1 minute of Continuous Use remain before the Break Point. It SHALL send each warning at most one time per Break. It SHALL NOT send a break warning when the Allowance Time or the Schedule Window ends at the same time as the Break starts, before it, or 5 minutes or less after it.

#### Scenario: Five minutes before a Break
- **WHEN** the Break Point is 45 minutes and Continuous Use reaches 40 minutes
- **THEN** the child gets one message that the Break starts in 5 minutes

#### Scenario: Allowance Time ends first
- **WHEN** Continuous Use is 40 of 45 minutes and the Allowance Time ends in 3 minutes
- **THEN** the child gets no break warning

### Requirement: Start a Break with the Enforced Workstation Lock
When Continuous Use reaches the Break Point, the system SHALL start a Break within 60 seconds. It SHALL send a session message that says the length of the Break and the time of its end in the Control Time Zone, and then lock the session with the Enforced Workstation Lock. A failed write of the break state or of an event SHALL not stop the lock. The system SHALL NOT close, kill or suspend a program because of a Break. A Lock Deferral delays this lock (capability session-lock).

#### Scenario: Break after 45 minutes
- **WHEN** the Break Rule is "45 minutes of use, 10 minutes of break", the Break Point is 45 minutes, and Continuous Use reaches 45 minutes at 15:00
- **THEN** the child gets a message that the Break lasts 10 minutes, until 15:10
- **AND** the session is locked

#### Scenario: Break after 40 minutes
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 45/10, and Continuous Use reaches 40 minutes at 15:00
- **THEN** the child gets a message that the Break lasts 10 minutes, until 15:10
- **AND** the session is locked

#### Scenario: Game stays open
- **WHEN** a Steam game and a Study program run and a Break starts
- **THEN** after the Break, both programs still run with the same process IDs

#### Scenario: Break end after a time zone change
- **WHEN** the Control Time Zone is "W. Europe Standard Time", the child set the system time zone to "Tokyo Standard Time", and a Break of 10 minutes starts at 15:00 in the Control Time Zone
- **THEN** the message says that the Break lasts until 15:10

#### Scenario: Break starts on a full disk
- **WHEN** Continuous Use reaches the Break Point while the database cannot write
- **THEN** the session is locked in the same tick

### Requirement: Keep the session locked during a Break
Until a Break ends, the system SHALL lock the session again after each unlock and after each sign-in of the Restricted User. It SHALL first send a message with the end of the Break in the Control Time Zone and the remaining minutes, at most one time in 10 seconds. It SHALL NOT sign the child out. It SHALL also lock the session within 60 seconds if a tick finds the session unlocked during a Break. A Lock Deferral delays this lock (capability session-lock).

#### Scenario: Unlock during a Break
- **WHEN** a Break runs until 15:10 and the child unlocks the session at 15:04
- **THEN** the child gets a message that the Break lasts until 15:10
- **AND** the session is locked again

#### Scenario: Sign-in during a Break
- **WHEN** a Break runs and the child signs out and signs in again before the Break ends
- **THEN** the session is locked after the sign-in
- **AND** the system does not sign the child out

### Requirement: End of a Break
At the end time of a Break, the system SHALL end the Break and SHALL set Continuous Use to 0. After that, an unlock SHALL work as before the Break. The system SHALL NOT unlock the session itself.

#### Scenario: Unlock after the Break
- **WHEN** a Break ended at 15:10 and the child unlocks the session at 15:12
- **THEN** the session stays unlocked and Continuous Use is 0

### Requirement: A Break uses no Allowance Time
During a Break, the Allowance Time and the Category Usage SHALL NOT increase. The Break SHALL NOT change the daily Allowance Time or a Category Limit.

#### Scenario: Ten minutes of Break
- **WHEN** the child has used 60 of 120 minutes of Allowance Time and a Break of 10 minutes starts
- **THEN** after the Break, the child has used 60 of 120 minutes

### Requirement: A Break ends at the Schedule Window end
A Break SHALL end at the earlier of two times: the start of the Break plus M minutes, or the end of today's Schedule Window in the Control Time Zone. After the Schedule Window end, the lock of the Schedule Window SHALL apply as before. A Break SHALL NOT continue into the next Schedule Window.

#### Scenario: Break near the end of the evening
- **WHEN** the Schedule Window ends at 20:00 and a Break of 10 minutes starts at 19:55
- **THEN** the Break ends at 20:00
- **AND** the session stays locked because the Schedule Window ended

#### Scenario: Next morning
- **WHEN** a Break ended at the Schedule Window end yesterday and the child signs in this morning in the Schedule Window
- **THEN** there is no Break and Continuous Use is 0

#### Scenario: Schedule Window end after a time zone change
- **WHEN** the Schedule Window ends at 20:00 in the Control Time Zone, the child set a system time zone that is 3 hours behind, and a Break of 10 minutes starts at 19:55 in the Control Time Zone
- **THEN** the Break ends at 20:00 in the Control Time Zone

### Requirement: Allowance Time and Schedule Window come first
The system SHALL check the end of the Allowance Time and of the Schedule Window before a Break. If one of them locks the session in a tick, no Break SHALL start in that tick, and the child SHALL get only the message of the Allowance Time or of the Schedule Window. No Break SHALL start in a tick less than 1 minute before or after the end of the Allowance Time or the Schedule Window, also if a Lock Deferral keeps the session unlocked.

#### Scenario: Allowance Time and Break end together
- **WHEN** Continuous Use reaches N minutes in the same tick in which the Allowance Time ends
- **THEN** the child gets the message that the daily screen time is over
- **AND** no Break starts and the child gets no break message

#### Scenario: Deferred lock at the Schedule Window end
- **WHEN** the Schedule Window ended at 20:00, a Lock Deferral keeps the session unlocked, and Continuous Use reaches N minutes at 20:00
- **THEN** no Break starts and the lock of the Schedule Window applies at the end of the deferral

#### Scenario: Use limit reached in the last minute of the Schedule Window
- **WHEN** the Schedule Window ends at 20:00 and Continuous Use reaches N minutes at 19:59:30
- **THEN** no Break starts and the lock of the Schedule Window applies at 20:00

### Requirement: Bonus Minutes do not skip a Break
Bonus Minutes SHALL NOT change Continuous Use and SHALL NOT end a running Break. They SHALL NOT add a Break and SHALL NOT move a Break earlier. New Bonus Minutes SHALL go into the current block: the system SHALL move the Break Point of the running cycle later by their minutes, also after a break warning. Bonus Minutes during a Break SHALL go into the next block.

#### Scenario: Bonus during a Break
- **WHEN** a Break runs until 15:10 and the parent approves 15 Bonus Minutes at 15:05
- **THEN** the Break still ends at 15:10
- **AND** the next block is 15 minutes longer than the Break Plan gives

#### Scenario: Bonus before a Break
- **WHEN** the daily allowance is 90 minutes, the Break Rule is 45/10, Continuous Use is 44 of 45 minutes, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point is 75 minutes and the Break starts within 60 seconds after Continuous Use reaches 75 minutes

#### Scenario: Bonus without a daily allowance
- **WHEN** the daily allowance is 1440 minutes, the Break Rule is 45/10, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point stays 45 minutes

#### Scenario: Bonus early in the first block
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 60/15, Continuous Use is 2 minutes, and the parent approves 15 Bonus Minutes
- **THEN** the Break Point is 75 minutes and the Break Countdown shows 73 minutes
- **AND** the child gets blocks of 75 and 60 minutes with 1 Break

#### Scenario: Bonus after the 5-minute warning
- **WHEN** the Break Point is 40 minutes, the 5-minute warning went out at 35 minutes, and the parent approves 30 Bonus Minutes at 37 minutes
- **THEN** the Break Point is 70 minutes
- **AND** the child gets the 5-minute warning at 65 minutes and the 1-minute warning at 69 minutes again

#### Scenario: Bonus in the last block
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 45/10, the third block of 40 minutes runs, and the parent approves 30 Bonus Minutes
- **THEN** the third block is 70 minutes, and the child gets no break warning and no Break before the Allowance Time ends

#### Scenario: Large bonus
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 60/15, and the parent approves 60 Bonus Minutes in the first block
- **THEN** the first block is 120 minutes and the second block is 60 minutes

### Requirement: The parent ends a running Break
The parent SHALL be able to end a running Break from the Remote Admin Interface and from Telegram. Then the system SHALL end the Break at once and SHALL set Continuous Use to 0. The session SHALL stay locked until the child unlocks it, and the unlock SHALL work.

#### Scenario: End a Break from the web admin
- **WHEN** a Break of `Kid` runs and the parent sends `POST /api/admin/breaks/{userId}/end` with a valid Admin Session
- **THEN** the Break ends and the child can unlock the session

#### Scenario: End a Break from Telegram
- **WHEN** a Break of `Kid` runs and the parent sends `/break` in the configured Telegram chat and taps the button to end the Break of `Kid`
- **THEN** the Break ends and the parent gets a confirmation

### Requirement: An old Telegram button does not end a later Break
A Telegram button to end a Break SHALL end only the Break for which the system made the button. The system SHALL accept the button only from the configured Telegram chat.

#### Scenario: Old button
- **WHEN** the parent taps a button of a Break that already ended, while a later Break runs
- **THEN** the later Break continues and the parent gets a message that the Break of the button already ended

#### Scenario: Other chat
- **WHEN** a Telegram user in another chat sends the callback of the button
- **THEN** the Break continues

### Requirement: Change of the Break Rule
When the parent turns the Break Rule off, the system SHALL stop the count and SHALL end a running Break at once. When the parent turns it on, Continuous Use SHALL start at 0. A change of N or M SHALL not change the end of a running Break. After a change of N, Continuous Use SHALL be at most N − 5, so that the 5-minute warning comes before the Break, and the system SHALL compute the Break Point again. After a change of M, it SHALL compute the Break Point again if no warning of the cycle went out.

#### Scenario: Rule off during a Break
- **WHEN** a Break runs and the parent turns the Break Rule off
- **THEN** the Break ends and no new Break starts

#### Scenario: Shorter N
- **WHEN** Continuous Use is 40 minutes and the parent changes N from 60 to 30
- **THEN** Continuous Use is 25 minutes and the child gets the 5-minute warning
- **AND** the Break starts 5 minutes later

### Requirement: Break state survives a service restart
The system SHALL store the Break Rule, Continuous Use, the time of the last use, the Break Point of the cycle and its basis, the Bonus Minutes of the day that a Break Point already has with their day, the Bonus Minutes of the cycle, the end time of a running Break and the warnings sent. After a service start, a running Break SHALL continue until its stored end time, and the system SHALL lock an unlocked session of that user within 60 seconds.

#### Scenario: Restart during a Break
- **WHEN** a Break runs until 15:10 and the service restarts at 15:04
- **THEN** the session stays locked until 15:10 and an unlock before 15:10 is locked again

#### Scenario: Restart before a Break
- **WHEN** Continuous Use is 30 minutes and the service restarts at once
- **THEN** Continuous Use is 30 minutes after the restart

#### Scenario: Restart after a warning
- **WHEN** the Break Point is 40 minutes, the 5-minute warning went out, and the service restarts
- **THEN** the Break Point is still 40 minutes after the restart

#### Scenario: Restart after a bonus
- **WHEN** 15 Bonus Minutes moved the Break Point from 60 to 75 minutes and the service restarts
- **THEN** the Break Point is still 75 minutes after the restart, and the same 15 Bonus Minutes do not move it again

#### Scenario: State from before the change
- **WHEN** the service starts with a stored Break Point from a version without the stored Bonus Minutes
- **THEN** the system counts today's Bonus Minutes as already in that Break Point

### Requirement: Admin API for Breaks
The system SHALL have the routes `GET /api/admin/breaks` (Break Rule, state and Break Plan of today of each Restricted User), `PUT /api/admin/breaks/{userId}` (`enabled`, `useMinutes`, `breakMinutes`) and `POST /api/admin/breaks/{userId}/end`. Each route SHALL require an Admin Session. A value out of range SHALL give status 400 and no change. A user that is not a Restricted User SHALL give 404. `todayPlan` SHALL show today's Bonus Minutes apart from the blocks.

#### Scenario: Read the rules
- **WHEN** the parent sends `GET /api/admin/breaks` with a valid Admin Session
- **THEN** the response lists `Kid` with `enabled`, `useMinutes`, `breakMinutes`, `continuousUseMinutes`, `breakEndsAt` (null when no Break runs), `breakPointMinutes` (the Break Point of the cycle; null for a rule that is off and on the Policy Server) and `todayPlan`

#### Scenario: Plan of today
- **WHEN** the Break Rule of `Kid` is on with 45/10, the daily allowance of today is 120 minutes, and the Schedule Window is 08:00 to 20:00
- **THEN** `todayPlan` is `{ "blocks": 3, "blockMinutes": 40, "breaks": 2, "playMinutes": 120, "bonusMinutes": 0 }`

#### Scenario: Plan of today with Bonus Minutes
- **WHEN** the Break Rule of `Kid` is on with 60/15, the daily allowance of today is 120 minutes, today's Bonus Minutes are 15, and the Schedule Window is 08:00 to 20:00
- **THEN** `todayPlan` is `{ "blocks": 2, "blockMinutes": 60, "breaks": 1, "playMinutes": 135, "bonusMinutes": 15 }`

#### Scenario: No plan
- **WHEN** the Break Rule of `Kid` is off, or the daily allowance of today is 1440 minutes
- **THEN** `todayPlan` is null

#### Scenario: Value out of range
- **WHEN** the parent sends `PUT /api/admin/breaks/{userId}` with `useMinutes` 5
- **THEN** the system answers with status 400 and keeps the old Break Rule

#### Scenario: Child ends its own Break
- **WHEN** a process of the Restricted User sends `POST /api/admin/breaks/{userId}/end` to `127.0.0.1:5050` without an Admin Session
- **THEN** the system answers with status 401 and the Break continues

#### Scenario: No Break runs
- **WHEN** the parent sends `POST /api/admin/breaks/{userId}/end` and no Break of that user runs
- **THEN** the system answers with status 409 and changes nothing

### Requirement: Admin page for Breaks
The web admin SHALL show for each Restricted User the Break Rule (on or off, N, M) with fields that the parent can change, the state (the Continuous Use and the Break Point, or the end time of a running Break), and the Break Plan of today when there is one, with today's Bonus Minutes apart. For a running Break, it SHALL show a button that ends the Break. The settings of the web admin SHALL include `telegram_notify_break` and the three break texts.

#### Scenario: Parent changes the rule on the page
- **WHEN** the parent sets N to 30 and M to 5 for `Kid` on the page and saves
- **THEN** the page sends `PUT /api/admin/breaks/{userId}` with the three fields, and the system stores the new Break Rule

#### Scenario: Parent ends a Break on the page
- **WHEN** a Break of `Kid` runs and the parent clicks the end button and confirms
- **THEN** the page sends `POST /api/admin/breaks/{userId}/end`, the Break ends, and the session stays locked until the child unlocks it

#### Scenario: Plan on the page
- **WHEN** `todayPlan` of `Kid` is 3 blocks of 40 minutes with 2 Breaks
- **THEN** the page shows "Heute: 3 × 40 Min., 2 Pausen"

#### Scenario: Blocks of two lengths on the page
- **WHEN** `todayPlan` of `Kid` is 3 blocks for 130 minutes with 2 Breaks
- **THEN** the page shows "Heute: 3 × 43–44 Min., 2 Pausen"

#### Scenario: Plan with Bonus Minutes on the page
- **WHEN** `todayPlan` of `Kid` is 2 blocks of 60 minutes with 1 Break and 15 Bonus Minutes
- **THEN** the page shows "Heute: 2 × 60 Min. + 15 Min. Bonus, 1 Pause"

### Requirement: Breaks in Server Mode
In Server Mode the routes of "Admin API for Breaks" on the PC SHALL be off as server-mode "The local web admin is off in Server Mode" states. The Policy Server SHALL offer the same routes and the page of "Admin page for Breaks" for each device. It SHALL compute `todayPlan` from the policy of the device and the usage of today that the PC sent, with the same rule for the Bonus Minutes as the PC. The end of a Break SHALL reach the PC as the Server Command `end_break`.

#### Scenario: Local Break change refused
- **WHEN** a client sends `PUT /api/admin/breaks/{userId}` to the local web admin in Server Mode
- **THEN** the service answers 403 and keeps the old Break Rule

#### Scenario: Parent ends a Break on the server
- **WHEN** a Break of `Kid` runs and the parent clicks the end button in the web admin of the Policy Server
- **THEN** the server sends the Server Command `end_break`, and the PC ends the Break as with the end button of the local web admin

#### Scenario: Plan on the server
- **WHEN** the policy of the device gives `Kid` a daily allowance of 180 minutes today, the PC sent no Bonus Minutes for today, and the Break Rule is 45/10
- **THEN** the server answers `todayPlan` `{ "blocks": 4, "blockMinutes": 45, "breaks": 3, "playMinutes": 180, "bonusMinutes": 0 }`

#### Scenario: Plan on the server with Bonus Minutes
- **WHEN** the policy of the device gives `Kid` a daily allowance of 120 minutes today, the PC sent 15 Bonus Minutes for today, and the Break Rule is 60/15
- **THEN** the server answers `todayPlan` `{ "blocks": 2, "blockMinutes": 60, "breaks": 1, "playMinutes": 135, "bonusMinutes": 15 }`

### Requirement: Break texts follow the Language Preset
The child message keys `msg_break_warn`, `msg_break_start` and `msg_break_running` SHALL have a default text in each Language Preset ("de", "en", "id") with the same placeholders. The parent SHALL be able to edit them like the other child message keys. `{break_end}` SHALL be the end of the Break in the Control Time Zone in the format `HH:mm`. The title of the three messages SHALL be the fixed session text `break_title` of the Language Preset.

#### Scenario: German warning
- **WHEN** the preset is "de" and 5 minutes remain before a Break
- **THEN** the child gets the message "In 5 Minuten ist Pause. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen."

#### Scenario: German Break start
- **WHEN** the preset is "de" and a Break of 10 minutes starts at 15:00
- **THEN** the child gets the message "Zeit für eine Pause! Der Computer wird jetzt für 10 Minuten gesperrt, bis 15:10 Uhr. Deine Programme bleiben offen."

#### Scenario: German unlock during a Break
- **WHEN** the preset is "de", a Break runs until 15:10, and the child unlocks the session at 15:09
- **THEN** the child gets the message "Die Pause dauert noch bis 15:10 Uhr (1 Minute). Der Computer wird wieder gesperrt."

### Requirement: Telegram notice at a Break start
When the setting `telegram_notify_break` is on and Telegram is configured, the system SHALL send a notice to the parent at each Break start. The notice SHALL name the user and the end time in the Control Time Zone and SHALL have a button that ends this Break. The setting SHALL be off by default.

#### Scenario: Notice on
- **WHEN** `telegram_notify_break` is on and a Break of `Kid` starts at 15:00
- **THEN** the parent gets a Telegram notice that the Break of `Kid` lasts until 15:10, with a button to end it

#### Scenario: Default
- **WHEN** the parent did not change `telegram_notify_break` and a Break starts
- **THEN** the parent gets no Telegram notice

### Requirement: The Break Plan sets the Break Point
For a Restricted User with a daily allowance below 1440 minutes today, the system SHALL set the Break Point of each cycle from the Break Plan. T is Continuous Use plus the remaining Allowance Time, without the Bonus Minutes of the cycle. k is T / N, rounded up. The Break Point is T / k, rounded up, plus the Bonus Minutes of the cycle. Only Bonus Minutes SHALL make the Break Point higher than N. Without a daily allowance below 1440 minutes, the Break Point SHALL be N.

#### Scenario: 120 minutes with 45/10
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 45/10, and the child starts the day
- **THEN** the Break Point is 40 minutes
- **AND** the child gets 3 blocks of 40 minutes with 2 Breaks, and no Break after the third block

#### Scenario: 180 minutes with 45/10
- **WHEN** the daily allowance is 180 minutes and the Break Rule is 45/10
- **THEN** the child gets 4 blocks of 45 minutes with 3 Breaks

#### Scenario: 90 minutes with 45/10
- **WHEN** the daily allowance is 90 minutes and the Break Rule is 45/10
- **THEN** the child gets 2 blocks of 45 minutes with 1 Break

#### Scenario: 100 minutes with 30/10
- **WHEN** the daily allowance is 100 minutes and the Break Rule is 30/10
- **THEN** the child gets 4 blocks of 25 minutes with 3 Breaks

#### Scenario: Division with a remainder
- **WHEN** the daily allowance is 130 minutes and the Break Rule is 45/10
- **THEN** the first Break Point is 44 minutes, and the child gets blocks of 44, 43 and 43 minutes

#### Scenario: Allowance of 1440 minutes
- **WHEN** the daily allowance is 1440 minutes and the Break Rule is 45/10
- **THEN** the Break Point is 45 minutes, also if the Schedule Window ends at 20:00

#### Scenario: Part of the day already used
- **WHEN** the daily allowance is 120 minutes, the child used 30 minutes this morning, and a new cycle starts after a Rest
- **THEN** the Break Point is 45 minutes and the child gets 2 blocks of 45 minutes

#### Scenario: Bonus Minutes before the day starts
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 60/15, and the parent approves 15 Bonus Minutes before the first use of the day
- **THEN** the first Break Point is 75 minutes and the second block is 60 minutes

### Requirement: The Schedule Window caps the Break Plan
A Break uses time of the Schedule Window. If the blocks and Breaks of the Break Plan do not fit before today's Schedule Window end, the system SHALL use the smallest k for which min(A, W − (k − 1) × M) ≤ k × N, and T = min(A, W − (k − 1) × M). A is Continuous Use plus the remaining Allowance Time; W is Continuous Use plus the minutes until the Schedule Window end. A Schedule Window end at 23:59 SHALL NOT cap the plan.

#### Scenario: Evening window
- **WHEN** the Schedule Window is 18:00 to 20:00, the daily allowance is 120 minutes, the Break Rule is 45/10, and the child starts at 18:00
- **THEN** the first Break Point is 34 minutes
- **AND** the child gets blocks of 34, 33 and 33 minutes with 2 Breaks, and the third block ends at 20:00

#### Scenario: Window with enough time
- **WHEN** the Schedule Window is 08:00 to 20:00, the daily allowance is 120 minutes, the Break Rule is 45/10, and the child starts at 14:00
- **THEN** the Break Point is 40 minutes

### Requirement: The Break Point of a cycle stays fixed
The system SHALL keep the Break Point until the cycle ends. It SHALL compute it again only when the daily allowance, the Schedule Window end or the day changes, or when the Break Rule changes. A change of the Bonus Minutes alone SHALL NOT give a new plan. After a break warning of the cycle, it SHALL keep the Break Point, except that new Bonus Minutes move it later. Else a new Break Point SHALL be at least Continuous Use + 5 minutes and at most N plus the Bonus Minutes of the cycle.

#### Scenario: Bonus early in a block
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 45/10, Continuous Use is 20 of 40 minutes, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point is 70 minutes and the child gets the 5-minute warning at 65 minutes
- **AND** the next blocks are 40 and 40 minutes

#### Scenario: Bonus late in a block
- **WHEN** the Break Point is 40 minutes, Continuous Use is 34 minutes, no warning went out, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point is 70 minutes and the child gets the 5-minute warning before the Break

#### Scenario: New basis after a bonus
- **WHEN** the Break Point is 75 minutes with 15 Bonus Minutes of the cycle, no warning went out, and the Schedule Window end moves later
- **THEN** the new Break Point keeps the 15 Bonus Minutes, and no Break comes earlier than the Break Plan without the bonus gives

#### Scenario: Short Rest
- **WHEN** the Schedule Window caps the plan and the child locks the session for 3 minutes with M = 10
- **THEN** the Break Point does not change

### Requirement: No Break shortly before the end of the day
The system SHALL NOT start a Break and SHALL NOT send a break warning if the Allowance Time or the Schedule Window ends 5 minutes or less after the Break Point. The child then uses the rest of the day without a Break.

#### Scenario: Window ends 3 minutes after the Break Point
- **WHEN** the daily allowance is 1440 minutes, the Break Rule is 45/10, and the Schedule Window ends 3 minutes after Continuous Use reaches 45 minutes
- **THEN** no Break starts and the lock of the Schedule Window applies at its end

#### Scenario: Last block of the plan
- **WHEN** the Break Plan has 3 blocks of 40 minutes and the third block runs
- **THEN** the child gets no break warning and no Break, and the Allowance Time ends at the end of the block

### Requirement: No Break on a day with Breaks Off Today
On a day with Breaks Off Today of the user (change `bedtime-extension`), the service SHALL apply the Break Rule as off: no Continuous Use count, no warning and no Break. The stored rule, the admin API and the policy keep the rule of the parent. When the day off starts, the service ends a running Break as the end by the parent does. When it ends (next day or the parent), a new cycle starts at 0.

#### Scenario: Day off
- **WHEN** the user has Breaks Off Today and uses the PC for 60 minutes with the Break Rule 45/10
- **THEN** no warning and no Break comes, and `GET /api/admin/breaks` still shows the rule 45/10 on with `offToday` true

#### Scenario: Next day
- **WHEN** the next day of the Control Time Zone starts
- **THEN** Continuous Use is 0 and the Break Rule applies

#### Scenario: Running Break at the start of the day off
- **WHEN** a Break runs and the day off starts
- **THEN** the Break ends and the session stays locked until the child unlocks it

### Requirement: The breaks routes show the day off
Each item of `GET /api/admin/breaks` on the PC and on the Policy Server SHALL contain `offToday` (true on a day with Breaks Off Today), and the admin card SHALL show "Heute aus" for such a user.

#### Scenario: Admin card
- **WHEN** the parent opens the breaks card on a day with Breaks Off Today
- **THEN** the card shows "Heute aus" and the stored rule
