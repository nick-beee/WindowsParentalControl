## ADDED Requirements

### Requirement: The Break Plan of a category with a Category Limit
If an App Category has a Category Limit today that has not ended, the system SHALL set the Break Point of each cycle of its Category Play Time from a Break Plan: T is the Category Play Time plus the remaining Category Limit with today's Bonus Minutes, k is T / N rounded up, and the Break Point is T / k rounded up. Without a Category Limit, or after it ended, the Break Point SHALL be N.

#### Scenario: Games limit of 100 minutes
- **WHEN** the Games Category Limit of today is 100 minutes, the Games rule is 45/10, and the child starts to play
- **THEN** the Break Point of Games is 34 minutes
- **AND** the child gets blocks of 34, 33 and 33 minutes of Games with 2 Games Category Breaks

#### Scenario: Category without a limit
- **WHEN** Video has no Category Limit and the Video rule is 30/10
- **THEN** the Break Point of Video is 30 minutes

#### Scenario: Games with a longer App Limit
- **WHEN** the Games Category Limit ended, the Minecraft rule has a longer App Limit, and the Games rule is 45/10
- **THEN** the Break Point of the next cycle of Games is 45 minutes

### Requirement: The Break Point of a Category Break stays fixed
The system SHALL keep the Break Point of a cycle of Category Play Time until the cycle ends. It SHALL compute it again only when the Category Limit of today (with its Bonus Minutes) or the day changes, or when the rule changes. After a Category Break warning of the cycle, it SHALL keep the Break Point. Else a new Break Point SHALL be at least the Category Play Time + 5 minutes and at most N.

#### Scenario: Bonus during a Games block
- **WHEN** the Break Point of Games is 34 minutes, the Category Play Time is 10 minutes, and the parent approves Bonus Minutes that give a new plan
- **THEN** the system computes the Break Point of Games again

#### Scenario: Bonus after the warning
- **WHEN** the Break Point of Games is 34 minutes, the 5-minute warning went out, and the parent approves Bonus Minutes
- **THEN** the Games Category Break starts at 34 minutes of Category Play Time

### Requirement: No Category Break shortly before the end of the Category Limit
The system SHALL NOT start a Category Break and SHALL NOT send a Category Break warning if the Category Limit of its category ends 5 minutes or less after the Break Point. The child then plays to the end of the limit without a Category Break.

#### Scenario: Last Games block
- **WHEN** the Break Plan of Games has 3 blocks and the third block runs
- **THEN** the child gets no Category Break warning and no Games Category Break, and the Games Category Limit ends at the end of the block

## MODIFIED Requirements

### Requirement: Warnings before a Category Break
The system SHALL send a session message to the child when 5 minutes and when 1 minute of Category Play Time remain before the Break Point. It SHALL send each warning at most one time per Category Break. It SHALL NOT send a Category Break warning when the Allowance Time, the Schedule Window or the Category Limit of that category ends, or a session Break starts, at the same time as the Category Break would start or before it, or when the Category Limit ends 5 minutes or less after it.

#### Scenario: Five minutes before a Games break
- **WHEN** Games has no Category Limit, the Games rule is 60 minutes of play, and the Category Play Time of Games reaches 55 minutes
- **THEN** the child gets one message that the break for Games starts in 5 minutes

#### Scenario: Games limit ends first
- **WHEN** the Category Play Time of Games is 55 of 60 minutes and 3 minutes of the Games Category Limit remain
- **THEN** the child gets no Category Break warning
- **AND** the child gets the warnings of the Category Limit

#### Scenario: Session Break comes first
- **WHEN** the Category Play Time of Games is 55 of 60 minutes and the session Break starts in 2 minutes
- **THEN** the child gets no Category Break warning

### Requirement: Start a Category Break
When the Category Play Time of a category reaches its Break Point, the system SHALL start a Category Break of that category within 60 seconds. It SHALL send a session message that names the category, the length of the Category Break and its end time in the Control Time Zone, and it SHALL write an event. A failed write of the state or of an event SHALL NOT stop the Category Break.

#### Scenario: Break end after a time zone change
- **WHEN** the Control Time Zone is "W. Europe Standard Time", the child set the system time zone to "Tokyo Standard Time", and a Games Category Break of 15 minutes starts at 15:00 in the Control Time Zone
- **THEN** the message says that the Category Break lasts until 15:15

### Requirement: Bonus Minutes and Grace Requests do not skip a Category Break
Bonus Minutes, a Bonus Grant of the Policy Server and an approved Grace Request SHALL NOT change the Category Play Time, SHALL NOT end a running Category Break and SHALL NOT move a Category Break for which a warning went out. Else they can change the Break Plan of a category with a Category Limit, as "The Break Point of a Category Break stays fixed" states. The child SHALL have no request that ends a Category Break.

#### Scenario: Bonus during a Category Break
- **WHEN** a Games Category Break runs until 15:15 and the parent approves 30 Bonus Minutes at 15:05
- **THEN** the Games Category Break still ends at 15:15 and the game stays suspended until then

### Requirement: Change of a Category Break Rule
When the parent turns a Category Break Rule off or removes it, the system SHALL stop the count of that category and SHALL end its running Category Break at once, with the resume of its processes. When the parent turns it on, the Category Play Time SHALL start at 0. A change of M SHALL NOT change the end of a running Category Break. After a change of N, the Category Play Time SHALL be at most N − 5, so that the 5-minute warning comes before the Category Break, and the system SHALL compute the Break Point again.

#### Scenario: Rule off during a break
- **WHEN** a Games Category Break runs and the parent turns the Games rule off
- **THEN** the Category Break ends, the game resumes within 60 seconds, and no new Games Category Break starts

#### Scenario: Shorter N
- **WHEN** the Category Play Time of Games is 40 minutes and the parent changes N from 60 to 30
- **THEN** the Category Play Time of Games is 25 minutes and the child gets the 5-minute warning
- **AND** the Category Break starts 5 minutes later

### Requirement: Category Break state survives a service restart
The system SHALL store the Category Break Rules, the Category Play Time, the time of the last counted play, the Break Point of the cycle and its basis, the start and the end of a running Category Break, and the warnings sent, per user and category. After a service start, a running Category Break SHALL continue until its stored end time, and the system SHALL suspend the processes of its category again within 70 seconds.

#### Scenario: Restart during a Category Break
- **WHEN** a Games Category Break runs until 15:15 and the service restarts at 15:04
- **THEN** the game is suspended until 15:15, apart from at most 70 seconds after the service start (the stop of the service resumes the Suspended Apps)

#### Scenario: Restart before a Category Break
- **WHEN** the Category Play Time of Games is 30 minutes and the service restarts at once
- **THEN** the Category Play Time of Games is 30 minutes after the restart

### Requirement: Admin card for Category Breaks
The card "Pausen" of the web admin SHALL show, for each Restricted User, the Category Break Rule of each App Category except System (on or off, N, M) with fields that the parent can change, the state (the Category Play Time, or the end time of a running Category Break), and the Break Plan of today of a rule that is on for a category with a Category Limit. For a running Category Break it SHALL show a button that ends it. All texts SHALL be German.

#### Scenario: Parent sets a Games break
- **WHEN** the parent turns on Games for `Kid` with N 60 and M 15 and saves
- **THEN** the page sends `PUT /api/admin/category-breaks/{userId}/Games` with the three fields, and the system stores the rule

#### Scenario: Parent ends a Games break
- **WHEN** a Games Category Break of `Kid` runs and the parent clicks the end button and confirms
- **THEN** the page sends `POST /api/admin/category-breaks/{userId}/Games/end` and the Category Break ends

#### Scenario: Plan of Games
- **WHEN** the Games rule of `Kid` is on with 45/10 and the Games Category Limit of today is 100 minutes
- **THEN** the item of Games has `todayPlan` `{ "blocks": 3, "blockMinutes": 34, "breaks": 2, "playMinutes": 100 }` and `breakPointMinutes`, and the card shows "Heute: 3 × 33–34 Min., 2 Pausen"

### Requirement: Admin card on the Policy Server
On the Policy Server the card SHALL show the Category Break Rules without the live state, with an end button for each rule that is on, and with the Break Plan of today from the Category Limits of the policy and the Bonus Minutes that the PC sent for today. If the selected PC does not have the feature `category_breaks`, the card SHALL say so and SHALL NOT let the parent turn a rule on.

#### Scenario: Older PC selected
- **WHEN** the parent selects a PC on the server that does not have the feature `category_breaks`
- **THEN** the card shows "Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC."
- **AND** the parent cannot turn a Category Break Rule on

#### Scenario: Plan on the server
- **WHEN** the Games rule of `Kid` is on with 45/10 and the Games Category Limit of today in the policy is 90 minutes
- **THEN** the item of Games has `todayPlan` `{ "blocks": 2, "blockMinutes": 45, "breaks": 1, "playMinutes": 90 }`
