## ADDED Requirements

### Requirement: The Break Plan sets the Break Point
For a Restricted User with a daily allowance below 1440 minutes today, the system SHALL set the Break Point of each cycle from the Break Plan. T is Continuous Use plus the remaining Allowance Time with today's Bonus Minutes. k is T / N, rounded up. The Break Point is T / k, rounded up. Without a daily allowance below 1440 minutes, the Break Point SHALL be N.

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
The system SHALL keep the Break Point until the cycle ends. It SHALL compute it again only when the daily allowance, today's Bonus Minutes, the Schedule Window end or the day changes, or when the Break Rule changes. After a break warning of the cycle, it SHALL keep the Break Point. Else a new Break Point SHALL be at least Continuous Use + 5 minutes and at most N.

#### Scenario: Bonus early in a block
- **WHEN** the daily allowance is 120 minutes, the Break Rule is 45/10, Continuous Use is 20 of 40 minutes, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point is 38 minutes and the child gets the 5-minute warning at 33 minutes

#### Scenario: Bonus late in a block
- **WHEN** the Break Point is 40 minutes, Continuous Use is 34 minutes, no warning went out, and a bonus gives a new plan with a Break Point of 38 minutes
- **THEN** the Break Point is 39 minutes and the child gets the 5-minute warning before the Break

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

## MODIFIED Requirements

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

### Requirement: Bonus Minutes do not skip a Break
Bonus Minutes SHALL NOT change Continuous Use and SHALL NOT end a running Break. They SHALL NOT move a Break for which a warning went out. Else they change the Break Plan, and the system SHALL compute the Break Point again as "The Break Point of a cycle stays fixed" states.

#### Scenario: Bonus during a Break
- **WHEN** a Break runs until 15:10 and the parent approves 15 Bonus Minutes at 15:05
- **THEN** the Break still ends at 15:10

#### Scenario: Bonus before a Break
- **WHEN** Continuous Use is 44 of 45 minutes and the parent approves 30 Bonus Minutes
- **THEN** the Break starts within 60 seconds after Continuous Use reaches 45 minutes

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
The system SHALL store the Break Rule, Continuous Use, the time of the last use, the Break Point of the cycle and its basis, the end time of a running Break and the warnings sent. After a service start, a running Break SHALL continue until its stored end time, and the system SHALL lock an unlocked session of that user within 60 seconds.

#### Scenario: Restart during a Break
- **WHEN** a Break runs until 15:10 and the service restarts at 15:04
- **THEN** the session stays locked until 15:10 and an unlock before 15:10 is locked again

#### Scenario: Restart before a Break
- **WHEN** Continuous Use is 30 minutes and the service restarts at once
- **THEN** Continuous Use is 30 minutes after the restart

#### Scenario: Restart after a warning
- **WHEN** the Break Point is 40 minutes, the 5-minute warning went out, and the service restarts
- **THEN** the Break Point is still 40 minutes after the restart

### Requirement: Admin API for Breaks
The system SHALL have the routes `GET /api/admin/breaks` (Break Rule, state and Break Plan of today of each Restricted User), `PUT /api/admin/breaks/{userId}` (`enabled`, `useMinutes`, `breakMinutes`) and `POST /api/admin/breaks/{userId}/end`. Each route SHALL require an Admin Session. A value out of range SHALL give status 400 and no change. A user that is not a Restricted User SHALL give 404.

#### Scenario: Read the rules
- **WHEN** the parent sends `GET /api/admin/breaks` with a valid Admin Session
- **THEN** the response lists `Kid` with `enabled`, `useMinutes`, `breakMinutes`, `continuousUseMinutes`, `breakEndsAt` (null when no Break runs), `breakPointMinutes` (the Break Point of the cycle; null for a rule that is off and on the Policy Server) and `todayPlan`

#### Scenario: Plan of today
- **WHEN** the Break Rule of `Kid` is on with 45/10, the daily allowance of today is 120 minutes, and the Schedule Window is 08:00 to 20:00
- **THEN** `todayPlan` is `{ "blocks": 3, "blockMinutes": 40, "breaks": 2, "playMinutes": 120 }`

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
The web admin SHALL show for each Restricted User the Break Rule (on or off, N, M) with fields that the parent can change, the state (the Continuous Use and the Break Point, or the end time of a running Break), and the Break Plan of today when there is one. For a running Break, it SHALL show a button that ends the Break. The settings of the web admin SHALL include `telegram_notify_break` and the three break texts.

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

### Requirement: Breaks in Server Mode
In Server Mode the routes of "Admin API for Breaks" on the PC SHALL be off as server-mode "The local web admin is off in Server Mode" states. The Policy Server SHALL offer the same routes and the page of "Admin page for Breaks" for each device. It SHALL compute `todayPlan` from the policy of the device and the usage of today that the PC sent. The end of a Break SHALL reach the PC as the Server Command `end_break`.

#### Scenario: Local Break change refused
- **WHEN** a client sends `PUT /api/admin/breaks/{userId}` to the local web admin in Server Mode
- **THEN** the service answers 403 and keeps the old Break Rule

#### Scenario: Parent ends a Break on the server
- **WHEN** a Break of `Kid` runs and the parent clicks the end button in the web admin of the Policy Server
- **THEN** the server sends the Server Command `end_break`, and the PC ends the Break as with the end button of the local web admin

#### Scenario: Plan on the server
- **WHEN** the policy of the device gives `Kid` a daily allowance of 180 minutes today, the PC sent no Bonus Minutes for today, and the Break Rule is 45/10
- **THEN** the server answers `todayPlan` `{ "blocks": 4, "blockMinutes": 45, "breaks": 3, "playMinutes": 180 }`
