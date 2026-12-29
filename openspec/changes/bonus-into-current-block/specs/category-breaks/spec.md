## MODIFIED Requirements

### Requirement: Bonus Minutes and Grace Requests do not skip a Category Break
Bonus Minutes, a Bonus Grant of the Policy Server and an approved Grace Request SHALL NOT change the Category Play Time, SHALL NOT end a running Category Break, SHALL NOT add a Category Break and SHALL NOT move a Category Break earlier. For a category with a Category Limit, new Bonus Minutes SHALL go into the current block: the system SHALL move the Break Point later by their minutes, also after a warning. The child SHALL have no request that ends a Category Break.

#### Scenario: Bonus during a Category Break
- **WHEN** a Games Category Break runs until 15:15 and the parent approves 30 Bonus Minutes at 15:05
- **THEN** the Games Category Break still ends at 15:15 and the game stays suspended until then
- **AND** the next Games block is 30 minutes longer than the Break Plan gives

#### Scenario: Bonus in the last Games block
- **WHEN** the Games Category Limit is 100 minutes, the Games rule is 45/10, the third Games block of 33 minutes runs, and the parent approves 30 Bonus Minutes
- **THEN** the third Games block is 63 minutes, and the child gets no Category Break warning and no Games Category Break before the Games Category Limit ends

#### Scenario: Category without a limit
- **WHEN** Video has no Category Limit, the Video rule is 30/10, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point of Video stays 30 minutes

### Requirement: The Break Plan of a category with a Category Limit
If an App Category has a Category Limit today that has not ended, the system SHALL set the Break Point of each cycle of its Category Play Time from a Break Plan: T is the Category Play Time plus the remaining Category Limit, without the Bonus Minutes of the cycle. k is T / N rounded up, and the Break Point is T / k rounded up, plus the Bonus Minutes of the cycle. Without a Category Limit, or after it ended, the Break Point SHALL be N.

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
The system SHALL keep the Break Point of a cycle of Category Play Time until the cycle ends. It SHALL compute it again only when the Category Limit of today without its Bonus Minutes or the day changes, or when the rule changes. A change of the Bonus Minutes alone SHALL NOT give a new plan. After a Category Break warning of the cycle, it SHALL keep the Break Point, except that new Bonus Minutes move it later. Else a new Break Point SHALL be at least the Category Play Time + 5 minutes and at most N plus the Bonus Minutes of the cycle.

#### Scenario: Bonus during a Games block
- **WHEN** the Games Category Limit is 100 minutes, the Games rule is 45/10, the Break Point of Games is 34 minutes, the Category Play Time is 10 minutes, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point of Games is 64 minutes
- **AND** the next Games blocks are 33 and 33 minutes

#### Scenario: Bonus after the warning
- **WHEN** the Break Point of Games is 34 minutes, the 5-minute warning went out at 29 minutes, and the parent approves 30 Bonus Minutes at 31 minutes
- **THEN** the Games Category Break starts at 64 minutes of Category Play Time
- **AND** the child gets the 5-minute and the 1-minute Category Break warnings again before it

### Requirement: Category Break state survives a service restart
The system SHALL store the Category Break Rules, the Category Play Time, the time of the last counted play, the Break Point of the cycle and its basis, the Bonus Minutes of the day that a Break Point already has with their day, the Bonus Minutes of the cycle, the start and the end of a running Category Break, and the warnings sent, per user and category. After a service start, a running Category Break SHALL continue until its stored end time, and the system SHALL suspend the processes of its category again within 70 seconds.

#### Scenario: Restart during a Category Break
- **WHEN** a Games Category Break runs until 15:15 and the service restarts at 15:04
- **THEN** the game is suspended until 15:15, apart from at most 70 seconds after the service start (the stop of the service resumes the Suspended Apps)

#### Scenario: Restart before a Category Break
- **WHEN** the Category Play Time of Games is 30 minutes and the service restarts at once
- **THEN** the Category Play Time of Games is 30 minutes after the restart

#### Scenario: Restart after a bonus
- **WHEN** 30 Bonus Minutes moved the Break Point of Games from 34 to 64 minutes and the service restarts
- **THEN** the Break Point of Games is still 64 minutes after the restart, and the same 30 Bonus Minutes do not move it again

### Requirement: Admin card for Category Breaks
The card "Pausen" of the web admin SHALL show, for each Restricted User, the Category Break Rule of each App Category except System (on or off, N, M) with fields that the parent can change, the state (the Category Play Time, or the end time of a running Category Break), and the Break Plan of today of a rule that is on for a category with a Category Limit, with today's Bonus Minutes apart. For a running Category Break it SHALL show a button that ends it. All texts SHALL be German.

#### Scenario: Parent sets a Games break
- **WHEN** the parent turns on Games for `Kid` with N 60 and M 15 and saves
- **THEN** the page sends `PUT /api/admin/category-breaks/{userId}/Games` with the three fields, and the system stores the rule

#### Scenario: Parent ends a Games break
- **WHEN** a Games Category Break of `Kid` runs and the parent clicks the end button and confirms
- **THEN** the page sends `POST /api/admin/category-breaks/{userId}/Games/end` and the Category Break ends

#### Scenario: Plan of Games
- **WHEN** the Games rule of `Kid` is on with 45/10 and the Games Category Limit of today is 100 minutes
- **THEN** the item of Games has `todayPlan` `{ "blocks": 3, "blockMinutes": 34, "breaks": 2, "playMinutes": 100, "bonusMinutes": 0 }` and `breakPointMinutes`, and the card shows "Heute: 3 × 33–34 Min., 2 Pausen"

#### Scenario: Plan of Games with Bonus Minutes
- **WHEN** the Games rule of `Kid` is on with 45/10, the Games Category Limit of today is 100 minutes, and today's Bonus Minutes are 30
- **THEN** the item of Games has `todayPlan` `{ "blocks": 3, "blockMinutes": 34, "breaks": 2, "playMinutes": 130, "bonusMinutes": 30 }`, and the card shows "Heute: 3 × 33–34 Min. + 30 Min. Bonus, 2 Pausen"

### Requirement: Admin card on the Policy Server
On the Policy Server the card SHALL show the Category Break Rules without the live state, with an end button for each rule that is on, and with the Break Plan of today from the Category Limits of the policy and the Bonus Minutes that the PC sent for today, with the same rule for the Bonus Minutes as the PC. If the selected PC does not have the feature `category_breaks`, the card SHALL say so and SHALL NOT let the parent turn a rule on.

#### Scenario: Older PC selected
- **WHEN** the parent selects a PC on the server that does not have the feature `category_breaks`
- **THEN** the card shows "Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC."
- **AND** the parent cannot turn a Category Break Rule on

#### Scenario: Plan on the server
- **WHEN** the Games rule of `Kid` is on with 45/10 and the Games Category Limit of today in the policy is 90 minutes
- **THEN** the item of Games has `todayPlan` `{ "blocks": 2, "blockMinutes": 45, "breaks": 1, "playMinutes": 90, "bonusMinutes": 0 }`

#### Scenario: Plan on the server with Bonus Minutes
- **WHEN** the Games rule of `Kid` is on with 45/10, the Games Category Limit of today in the policy is 90 minutes, and the PC sent 30 Bonus Minutes for today
- **THEN** the item of Games has `todayPlan` `{ "blocks": 2, "blockMinutes": 45, "breaks": 1, "playMinutes": 120, "bonusMinutes": 30 }`
