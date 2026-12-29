## MODIFIED Requirements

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
The system SHALL have the routes `GET /api/admin/breaks` (Break Rule, state and Break Plan of today of each Restricted User), `PUT /api/admin/breaks/{userId}` (`enabled`, `useMinutes`, `breakMinutes`) and `POST /api/admin/breaks/{userId}/end`. Each route SHALL require an Admin Session. A value out of range SHALL give status 400 and no change. A user that is not a Restricted User SHALL give 404. The Break Plan of today SHALL have the blocks and Breaks of the daily allowance without the Bonus Minutes, and today's Bonus Minutes apart.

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
