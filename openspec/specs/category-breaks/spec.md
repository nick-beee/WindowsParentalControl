# category-breaks Specification

## Purpose
Gives the programs of one App Category a Category Break of M minutes after N minutes of Category Play Time. A Category Break suspends the programs of that category and keeps them open. The session stays unlocked, and the other categories keep working.

## Requirements

### Requirement: One Category Break Rule per Restricted User and App Category
Each Restricted User SHALL have at most one Category Break Rule for each App Category except System: on or off, N minutes of play (10 to 240) and M minutes of break (5 to 120). Without a stored rule, a category SHALL have no Category Break; there is no default rule. System SHALL never have a Category Break Rule. An Administrator or an unrestricted user SHALL get no Category Break. The session Break Rule of `usage-breaks` SHALL stay independent of the Category Break Rules.

#### Scenario: Update of an earlier install
- **WHEN** an install without the category break tables gets this version and has the Restricted User `Kid`
- **THEN** `Kid` has no Category Break Rule and no Category Break starts

#### Scenario: Games rule
- **WHEN** the parent sets the Games Category Break Rule of `Kid` to "on, 60 minutes of play, 15 minutes of break"
- **THEN** after 60 minutes of Category Play Time of Games, a Games Category Break of 15 minutes starts

#### Scenario: Rule for System refused
- **WHEN** the parent sends a Category Break Rule for System
- **THEN** the system refuses it and stores nothing

#### Scenario: Administrator
- **WHEN** an Administrator plays a game for 3 hours and the Restricted User `Kid` has a Games Category Break Rule
- **THEN** the Administrator gets no Category Break

### Requirement: Count the Category Play Time from the Category Usage
The system SHALL count the Category Play Time per Restricted User and App Category in whole minutes. It SHALL add exactly the whole minutes that it adds to the Category Usage of that category from the samples of the Session Probe, at the same moment. So only a Counted Process adds play time, never a process that only runs in the background. The time of an exe with an App Limit SHALL count toward its category.

#### Scenario: Game in front
- **WHEN** the Games Category Break Rule is on and the child plays a game in front for 20 minutes
- **THEN** the Category Play Time of Games is 20 minutes

#### Scenario: Game in the background
- **WHEN** a game launcher runs in the tray for 30 minutes and a Study program is the Foreground Window
- **THEN** the Category Play Time of Games does not increase
- **AND** the Category Play Time of Study increases by 30 minutes

#### Scenario: Idle in front of a game
- **WHEN** a game stays the Foreground Window for 10 minutes and the child does not touch the mouse or the keyboard
- **THEN** the Category Play Time of Games increases by 10 minutes, as the Category Usage does

### Requirement: Only the Session Probe adds Category Play Time
The system SHALL NOT use data from the Session Agent for the Category Play Time. A correction of the Category Usage by the parent, the sync of a Policy Revision and a Bonus Grant SHALL NOT change the Category Play Time.

#### Scenario: Agent samples do not count
- **WHEN** a process of the child sends false Study samples through its Session Agent while a game is in front
- **THEN** the Category Play Time of Games increases and the Category Play Time of Study does not

#### Scenario: Bonus Grant
- **WHEN** the Category Play Time of Games is 30 minutes and a revision with a Bonus Grant of 30 minutes applies
- **THEN** the Category Play Time of Games is still 30 minutes

### Requirement: A Category Rest resets the Category Play Time
A Category Rest of a category SHALL be a time of at least M minutes of its Category Break Rule in which that category adds no Category Usage, for any reason: the child uses another category, the session is locked or disconnected, the user is signed out, or the PC sleeps or is off. When the system finds a Category Rest, it SHALL set the Category Play Time of that category to 0. A shorter time SHALL keep the value.

#### Scenario: Homework for 20 minutes
- **WHEN** the Games rule has M = 15, the Category Play Time of Games is 40 minutes, and the child then uses only a Study program for 20 minutes
- **THEN** the Category Play Time of Games is 0

#### Scenario: Short switch
- **WHEN** the Games rule has M = 15, the Category Play Time of Games is 40 minutes, and the child uses a Study program for 5 minutes and then plays again
- **THEN** the Category Play Time of Games continues from 40 minutes

#### Scenario: Sign-out and sign-in
- **WHEN** the Games rule has M = 15, the Category Play Time of Games is 40 minutes, and the child signs out and signs in again 30 minutes later
- **THEN** the Category Play Time of Games is 0

### Requirement: No other reset of the Category Play Time
The change of the day SHALL NOT reset the Category Play Time. A session Break SHALL reset it only if the session Break is a Category Rest of that category.

#### Scenario: Session Break shorter than M
- **WHEN** the session Break Rule has M = 10, the Games rule has M = 15, and a session Break of 10 minutes interrupts a game
- **THEN** the Category Play Time of Games keeps its value after the session Break

#### Scenario: Play over midnight
- **WHEN** the child has no Schedule Window, the Games rule has N = 60, and the child plays from 23:50 to 00:10
- **THEN** the Category Play Time of Games is 20 minutes at 00:10

### Requirement: Category Rest at a service start
A time while the service did not run and a session of the user was unlocked SHALL count neither as play nor as a Category Rest. If the PC started after the last counted play of a category, the time from that play SHALL count toward a Category Rest, also if the session is already unlocked at the service start.

#### Scenario: Service restart while the child plays
- **WHEN** the Category Play Time of Games is 30 minutes and the service restarts after 20 minutes of down time while the session of the child stays unlocked, with M = 15
- **THEN** the Category Play Time of Games is still 30 minutes

#### Scenario: PC off for an hour
- **WHEN** the Category Play Time of Games is 30 minutes, the PC is off for an hour, and the child signs in before the service starts
- **THEN** the Category Play Time of Games is 0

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

### Requirement: A Category Break suspends the programs of its category
At the start of a Category Break, the system SHALL suspend each process of each exe of that category in the sessions of that user, if the exe was a Foreground Window of that user today, within 70 seconds; the 70 seconds include the 10 seconds of the Pending Suspension. The session SHALL stay unlocked, and the programs of the other categories SHALL keep running. The system SHALL NOT close or kill a program because of a Category Break.

#### Scenario: Games break while homework runs
- **WHEN** the Games rule is "60 minutes of play, 15 minutes of break", a Steam game and a Study program run, and the Category Play Time of Games reaches 60 minutes at 15:00
- **THEN** the child gets a message that Games has a break of 15 minutes, until 15:15
- **AND** the game process is suspended and still exists
- **AND** the Study program still runs and the session is not locked

#### Scenario: Background helper of the category
- **WHEN** a Games Category Break starts and a Games tray helper runs that was never a Foreground Window today
- **THEN** the helper keeps running

### Requirement: Keep the category suspended during a Category Break
During a Category Break, the system SHALL suspend within 70 seconds each process of an exe of that category that becomes a Foreground Window of that user, and each recorded process that runs again. During a Category Break, the category SHALL add no Category Usage and no Category Play Time.

#### Scenario: Category Usage during the break
- **WHEN** a Games Category Break of 15 minutes runs and the frozen game window stays the Foreground Window
- **THEN** the Category Usage of Games does not increase

### Requirement: Message for a program during a Category Break
Before the suspension of a process that a new start or a new Foreground Window brought during a Category Break, the system SHALL send a session message with the end time and the remaining minutes of the Category Break, at most one time in 60 seconds per category and user.

#### Scenario: Child starts a second game during the break
- **WHEN** a Games Category Break runs until 15:15 and the child starts another game at 15:05 and brings it to the front
- **THEN** the child gets a message that Games has a break until 15:15 (10 minutes)
- **AND** the system suspends the new game within 70 seconds

### Requirement: A Category Break suspends with the rules of a limit suspension
A suspension because of a Category Break SHALL follow each rule of `category-limits` for a suspension: the Pending Suspension and the minimize, the mute, only the processes of the child, the Session End Hold, the Session End Guard, the resume when the session ends, the resume before a Forced Logoff, the resume at the service stop, the Child Resume and the Resume Lock.

#### Scenario: Sign-out during a Category Break
- **WHEN** a Games Category Break suspended a game and the child signs out
- **THEN** the system resumes the game for the end of the session, as for a limit suspension, and Windows can ask the game to save

### Requirement: Fallback when a process cannot be suspended for a Category Break
If the system cannot suspend a process for a Category Break (for example anti-cheat software refuses the access), it SHALL apply the fallback lock of `category-limits` with an alert to the parent until the Category Break ends. A Lock Deferral SHALL delay that lock (capability session-lock). During a Category Break, the rule "A program that is never suspended still has a limit" SHALL treat the category as exhausted.

#### Scenario: Anti-cheat refuses the suspension
- **WHEN** a Games Category Break starts and the system gets "access denied" when it suspends a game process
- **THEN** the session is locked and the parent gets an alert that names the exe
- **AND** the game process still exists

#### Scenario: Unlock during the break while the game still cannot be suspended
- **WHEN** the session is locked because of this fallback and the child unlocks it before the Category Break ends
- **THEN** the system tries the suspension again and locks the session again if it fails

#### Scenario: Unlock after the break
- **WHEN** the session is locked because of this fallback and the child unlocks it after the Category Break ended, while Games has time left
- **THEN** the session stays unlocked

### Requirement: The reason of a suspension
The system SHALL record the reason "category break" for a suspension because of a Category Break. A process with more than one reason SHALL keep one record with the first reason of this order: a block, a limit, a Category Break. When that reason ends, the record SHALL take the next reason that still applies.

#### Scenario: Limit ends during a Category Break
- **WHEN** a Games Category Break suspended a game and the Games Category Limit ends during the break
- **THEN** the record of the game changes to the reason "limit"
- **AND** the game stays suspended after the end of the Category Break

### Requirement: End of a Category Break
At the end time of a Category Break, the system SHALL end the Category Break, SHALL set the Category Play Time of that category to 0, and SHALL write an event. Within 60 seconds it SHALL resume each process that it suspended because of that Category Break, if its exe has time left under its limit of the day and is not a Blocked Program. A Category Break SHALL NOT unlock a session.

#### Scenario: Game continues after the break
- **WHEN** a Games Category Break suspended a game at 15:00 and ends at 15:15 while Games has time left
- **THEN** the system resumes the game within 60 seconds after 15:15, with the same process ID
- **AND** the child gets a message that the break for Games is over

#### Scenario: Games limit exhausted at the end
- **WHEN** a Games Category Break ends and the Games Category Limit is exhausted
- **THEN** the game stays suspended because of the limit

### Requirement: Message at the end of a Category Break
If a Category Break suspended at least one process, the system SHALL send a session message at its end that the Category Break ended. Else it SHALL send no message. After a service start, a suspension from before the start SHALL count only if its process is still suspended with its record after the start; a suspension after the start SHALL count as before.

#### Scenario: No game ran
- **WHEN** a Games Category Break ends and it suspended no process
- **THEN** the child gets no message about the end

#### Scenario: Restart and the game closed
- **WHEN** a Games Category Break suspended a game, the service restarts during the break (its stop resumes the game), and the child closes the game before the service suspends it again
- **THEN** at the end of the Category Break the child gets no message about the end

#### Scenario: Restart and the game suspended again
- **WHEN** a Games Category Break suspended a game, the service restarts during the break, and the service suspends the game again after the start
- **THEN** at the end of the Category Break the child gets the message that the break ended

#### Scenario: Service ended without its stop
- **WHEN** a Games Category Break suspended a game and the service process ended without its stop step, so that the game stayed suspended with its record
- **THEN** at the end of the Category Break the system resumes the game and the child gets the message that the break ended

### Requirement: A Category Break ends at the Schedule Window end
A Category Break SHALL end at the earlier of two times: its start plus M minutes, or the end of today's Schedule Window in the Control Time Zone. A Category Break SHALL NOT continue into the next Schedule Window or the next day.

#### Scenario: Break near the end of the evening
- **WHEN** the Schedule Window ends at 20:00 and a Games Category Break of 15 minutes starts at 19:55
- **THEN** the Category Break ends at 20:00
- **AND** the session is locked because the Schedule Window ended

#### Scenario: Next morning
- **WHEN** a Games Category Break ended at the Schedule Window end yesterday and the child plays this morning
- **THEN** there is no Games Category Break and the Category Play Time of Games is 0

### Requirement: The session limits and the session Break come first
The system SHALL check the Allowance Time, the Schedule Window and the session Break before a Category Break. No Category Break SHALL start in a tick in which one of them locks the session, while a session Break runs, or less than 1 minute before or after the end of the Allowance Time or the Schedule Window, also if a Lock Deferral keeps the session unlocked. Then the child SHALL get only the message of the session limit or the session Break.

#### Scenario: Session Break and Category Break in the same tick
- **WHEN** Continuous Use reaches the N of the session Break Rule in the same tick in which the Category Play Time of Games reaches the N of the Games rule
- **THEN** the session Break starts and the child gets only the session Break message
- **AND** no Games Category Break starts in that tick

#### Scenario: Allowance Time ends
- **WHEN** the Category Play Time of Games reaches N in the same tick in which the Allowance Time ends
- **THEN** the child gets the message that the daily screen time is over
- **AND** no Category Break starts

### Requirement: A Category Break continues while the session is locked
A running Category Break SHALL continue by its own end time while the session is locked. At its end the system SHALL resume its processes also in a locked session.

#### Scenario: Category Break ends during a session Break
- **WHEN** a Games Category Break runs until 15:15 and a session Break locks the session from 15:10 to 15:20
- **THEN** the Games Category Break ends at 15:15 and the system resumes the game in the locked session
- **AND** the session stays locked until the session Break ends

### Requirement: A Category Limit comes first
If the Category Limit of a category ends in the same tick as its Category Break would start, or ended before, the system SHALL suspend because of the limit, SHALL send only the message of the limit, and SHALL NOT start the Category Break. An App Limit of one exe SHALL NOT stop a Category Break of its category. A Category Break SHALL NOT change the Category Usage, a Category Limit or an App Limit.

#### Scenario: Limit and break together
- **WHEN** the Category Play Time of Games reaches N in the same tick in which the Games Category Limit ends
- **THEN** the child gets the message of the Games limit and no Category Break message
- **AND** no Games Category Break starts

#### Scenario: Game with a longer App Limit
- **WHEN** Games has the weekday limit 120 and is exhausted, the Minecraft rule has the App Limit 180, the child plays Minecraft, and the Category Play Time of Games reaches N
- **THEN** a Games Category Break starts and suspends Minecraft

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

### Requirement: The parent ends a running Category Break
The parent SHALL be able to end a running Category Break from the web admin, from Telegram and, in Server Mode, with the Server Command `end_category_break`. Then the system SHALL end the Category Break at once, SHALL set its Category Play Time to 0, and SHALL resume its processes as at the end time.

#### Scenario: End a Games break from the web admin
- **WHEN** a Games Category Break of `Kid` runs and the parent sends `POST /api/admin/category-breaks/{userId}/Games/end` with a valid Admin Session
- **THEN** the Category Break ends and the system resumes the game within 60 seconds

#### Scenario: End from Telegram
- **WHEN** a Games Category Break of `Kid` runs and the parent sends `/break` in the configured Telegram chat and taps the button to end the Games break of `Kid`
- **THEN** the Category Break ends and the parent gets a confirmation

### Requirement: An old button does not end a later Category Break
A Telegram button or a Server Command that ends a Category Break SHALL end only the Category Break of its user and category with the start time that the button or the command carries. The system SHALL accept a Telegram button only from the configured chat (Local Mode) or the Parent Chat (Server Mode).

#### Scenario: Old button
- **WHEN** the parent taps the button of a Games Category Break that already ended, while a later Games Category Break runs
- **THEN** the later Category Break continues and the parent gets a message that the Category Break of the button already ended

#### Scenario: Button of another category
- **WHEN** a Games Category Break and a Video Category Break run and the parent taps the button of the Video Category Break
- **THEN** only the Video Category Break ends

### Requirement: Change of a Category Break Rule
When the parent turns a Category Break Rule off or removes it, the system SHALL stop the count of that category and SHALL end its running Category Break at once, with the resume of its processes. When the parent turns it on, the Category Play Time SHALL start at 0. A change of M SHALL NOT change the end of a running Category Break. After a change of N, the Category Play Time SHALL be at most N − 5 (the 5-minute warning comes first), and the system SHALL compute the Break Point again.

#### Scenario: Rule off during a break
- **WHEN** a Games Category Break runs and the parent turns the Games rule off
- **THEN** the Category Break ends, the game resumes within 60 seconds, and no new Games Category Break starts

#### Scenario: Shorter N
- **WHEN** the Category Play Time of Games is 40 minutes and the parent changes N from 60 to 30
- **THEN** the Category Play Time of Games is 25 minutes and the child gets the 5-minute warning
- **AND** the Category Break starts 5 minutes later

### Requirement: Category Break state survives a service restart
The system SHALL store the Category Break Rules, the Category Play Time, the time of the last counted play, the Break Point of the cycle and its basis, the Bonus Minutes already in a Break Point, the start and the end of a running Category Break, and the warnings sent, per user and category. After a service start, a running Category Break SHALL continue until its stored end time, and the system SHALL suspend the processes of its category again within 70 seconds.

#### Scenario: Restart during a Category Break
- **WHEN** a Games Category Break runs until 15:15 and the service restarts at 15:04
- **THEN** the game is suspended until 15:15, apart from at most 70 seconds after the service start (the stop of the service resumes the Suspended Apps)

#### Scenario: Restart before a Category Break
- **WHEN** the Category Play Time of Games is 30 minutes and the service restarts at once
- **THEN** the Category Play Time of Games is 30 minutes after the restart

#### Scenario: Restart after a bonus
- **WHEN** 30 Bonus Minutes moved the Break Point of Games from 34 to 64 minutes and the service restarts
- **THEN** the Break Point of Games is still 64 minutes after the restart, and the same 30 Bonus Minutes do not move it again

### Requirement: Admin API for Category Breaks
The system SHALL have the routes `GET /api/admin/category-breaks` (the Category Break Rules and the state of each Restricted User, for each App Category except System), `PUT /api/admin/category-breaks/{userId}/{category}` (`enabled`, `useMinutes`, `breakMinutes`) and `POST /api/admin/category-breaks/{userId}/{category}/end`. Each route SHALL require an Admin Session. In Server Mode the routes on the PC SHALL be off, as each local admin route is.

#### Scenario: Read the rules
- **WHEN** the parent sends `GET /api/admin/category-breaks` with a valid Admin Session
- **THEN** the response lists `Kid` with an item for each of Games, Video, Social, Study, Creative and Unknown, each with `enabled`, `useMinutes`, `breakMinutes`, `playMinutes` and `breakEndsAt` (null when no Category Break runs), and the user item has `deviceSupported` (true on the PC)

#### Scenario: Child ends its own break
- **WHEN** a process of the Restricted User sends `POST /api/admin/category-breaks/{userId}/Games/end` to `127.0.0.1:5050` without an Admin Session
- **THEN** the system answers with status 401 and the Category Break continues

#### Scenario: Local change in Server Mode
- **WHEN** a client sends `PUT /api/admin/category-breaks/{userId}/Games` to the local web admin in Server Mode
- **THEN** the service answers 403 and keeps the old rule

### Requirement: Answers of the Category Break routes
A value out of range, System or an unknown category SHALL give status 400 and no change. A user that is not a Restricted User SHALL give 404. An end without a running Category Break SHALL give 409 and no change.

#### Scenario: Value out of range
- **WHEN** the parent sends `PUT /api/admin/category-breaks/{userId}/Games` with `breakMinutes` 3
- **THEN** the system answers with status 400 and keeps the old rule

#### Scenario: No Category Break runs
- **WHEN** the parent sends `POST /api/admin/category-breaks/{userId}/Games/end` and no Games Category Break of that user runs
- **THEN** the system answers with status 409 and changes nothing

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

### Requirement: Category Break texts follow the Language Preset
The session messages of a Category Break (the warning, the start, the message during the break and the end) SHALL be fixed session texts of the Language Preset with the title `break_title`. `{name}` SHALL be the name of the category in the preset, and `{break_end}` the end of the Category Break in the Control Time Zone in the format `HH:mm`. Each text SHALL say that the programs are paused and stay open.

#### Scenario: German warning
- **WHEN** the preset is "de" and 5 minutes remain before a Games Category Break
- **THEN** the child gets the message "In 5 Minuten beginnt die Pause für Spiele. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen."

#### Scenario: German start
- **WHEN** the preset is "de" and a Games Category Break of 15 minutes starts at 15:00
- **THEN** the child gets the message "Pause für Spiele! Der Computer pausiert Spiele jetzt für 15 Minuten, bis 15:15 Uhr. Nichts wird geschlossen. Andere Programme kannst du weiter benutzen."

#### Scenario: German message during the break
- **WHEN** the preset is "de", a Games Category Break runs until 15:15, and the child starts a game at 15:05
- **THEN** the child gets the message "Die Pause für Spiele dauert noch bis 15:15 Uhr (10 Minuten). Das Programm bleibt offen und läuft danach weiter."

#### Scenario: German end
- **WHEN** the preset is "de" and a Games Category Break that suspended a game ends
- **THEN** the child gets the message "Die Pause für Spiele ist vorbei. Deine Programme laufen weiter."

### Requirement: The widget shows a running Category Break
The status answer of the Agent Channel SHALL list each running Category Break of the user with its category and its end time. The widget and the tray tooltip of the Session Agent SHALL show a line for each, for example "Spiele: Pause bis 15:15" with the preset "de". The service SHALL decide the list from its own state. The Lock Reason SHALL NOT change because of a Category Break.

#### Scenario: Widget during a Games break
- **WHEN** the preset is "de" and a Games Category Break of `Kid` runs until 15:15
- **THEN** the widget shows "Spiele: Pause bis 15:15" next to the remaining time of the day

#### Scenario: Break ends
- **WHEN** the Games Category Break ends
- **THEN** the widget no longer shows the line within the next status poll

### Requirement: Telegram notice at a Category Break start
When the setting `telegram_notify_break` is on, the system SHALL send a notice to the parent at each Category Break start. The notice SHALL name the user, the category and the end time in the Control Time Zone, and SHALL have a button that ends this Category Break. In Local Mode the bot of the PC sends it, and `/break` SHALL also list each running Category Break with an end button.

#### Scenario: Notice in Local Mode
- **WHEN** `telegram_notify_break` is on and a Games Category Break of `Kid` starts at 15:00
- **THEN** the parent gets a Telegram notice that Games of `Kid` has a break until 15:15, with a button to end it

#### Scenario: Default
- **WHEN** the parent did not change `telegram_notify_break` and a Category Break starts
- **THEN** the parent gets no Telegram notice

### Requirement: Category Break notice in Server Mode
In Server Mode the PC SHALL send the notice as the Parent Alert `category_break_started` (user, category, start and end) to the Policy Server, only if the server reports the feature `category_breaks`. The server bot SHALL send it to the Parent Chat with the name of the Device, and its button SHALL send the Server Command `end_category_break` with the start of that Category Break.

#### Scenario: Notice in Server Mode
- **WHEN** the PC is in Server Mode, `telegram_notify_break` is on, and a Games Category Break of `Kid` starts
- **THEN** the parent gets the notice from the bot of the server with the name of the PC
- **AND** a tap on its button ends the Games Category Break on the PC

### Requirement: Category Break messages go to unlocked sessions only
The system SHALL send each session message of a Category Break (the warning, the start, the message during the break and the end) only to an unlocked session of the user. It SHALL NOT send such a message to a locked session, and it SHALL NOT send a message later that it did not send because the session was locked.

#### Scenario: Session locked during the break
- **WHEN** a Games Category Break runs until 15:15, the session of the child is locked from 15:02 to 15:20, and the child starts a game in another unlocked session of the child at 15:05
- **THEN** the system sends the message during the break to the unlocked session only
- **AND** after the unlock at 15:20 the child gets no message of the Games Category Break that the system kept

#### Scenario: Break ends while the session is locked
- **WHEN** a Games Category Break suspended a game and ends at 15:15 while the only session of the child is locked
- **THEN** the system resumes the game in the locked session
- **AND** the child gets no end message, also not after the unlock

### Requirement: No message during the break while its fallback lock runs
While the fallback lock of a Category Break runs for a user and a category, because a process of that category could not be suspended, the system SHALL send no message during the break for that category and user until the Category Break ends. The fallback lock and its alert SHALL work as before.

#### Scenario: Unlock during the fallback lock
- **WHEN** a Games Category Break started at 15:00 until 15:05, the fallback lock locked the session at 15:00:10, the child unlocks at 15:01, and the game still cannot be suspended
- **THEN** the system locks the session again and sends no message during the break before the lock
- **AND** after the unlock at 15:06, after the end of the break, the child gets no message of that Category Break that the system sent while the session was locked or between 15:00:10 and 15:05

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
The system SHALL keep the Break Point of a cycle of Category Play Time until the cycle ends. It SHALL compute it again only when the Category Limit of today without its Bonus Minutes, the day or the rule changes. After a Category Break warning of the cycle, it SHALL keep the Break Point, except that new Bonus Minutes move it later. Else a new Break Point SHALL be at least the Category Play Time + 5 minutes and at most N plus the Bonus Minutes of the cycle.

#### Scenario: Bonus during a Games block
- **WHEN** the Games Category Limit is 100 minutes, the Games rule is 45/10, the Break Point of Games is 34 minutes, the Category Play Time is 10 minutes, and the parent approves 30 Bonus Minutes
- **THEN** the Break Point of Games is 64 minutes
- **AND** the next Games blocks are 33 and 33 minutes

#### Scenario: Bonus after the warning
- **WHEN** the Break Point of Games is 34 minutes, the 5-minute warning went out at 29 minutes, and the parent approves 30 Bonus Minutes at 31 minutes
- **THEN** the Games Category Break starts at 64 minutes of Category Play Time
- **AND** the child gets the 5-minute and the 1-minute Category Break warnings again before it

### Requirement: No Category Break shortly before the end of the Category Limit
The system SHALL NOT start a Category Break and SHALL NOT send a Category Break warning if the Category Limit of its category ends 5 minutes or less after the Break Point. The child then plays to the end of the limit without a Category Break.

#### Scenario: Last Games block
- **WHEN** the Break Plan of Games has 3 blocks and the third block runs
- **THEN** the child gets no Category Break warning and no Games Category Break, and the Games Category Limit ends at the end of the block

### Requirement: No Category Break on a day with Breaks Off Today
On a day with Breaks Off Today of the user (change `bedtime-extension`), the service SHALL apply each Category Break Rule of the user as off: no Category Play Time count, no warning and no Category Break. The stored rules keep the values of the parent. When the day off starts, each running Category Break ends as the end by the parent does, and its Suspended Apps resume. When it ends, the Category Play Time starts at 0.

#### Scenario: Day off
- **WHEN** the user has Breaks Off Today and plays a game for 60 minutes with the Category Break Rule 30/10 of Games
- **THEN** no Category Break comes, and the rule stays 30/10 on

#### Scenario: Running Category Break
- **WHEN** a Category Break of Games runs and the day off starts
- **THEN** the Category Break ends and the suspended games resume; no program closes

### Requirement: The category breaks routes show the day off
Each user item of `GET /api/admin/category-breaks` on the PC and on the Policy Server SHALL contain `offToday`, and the admin card SHALL show "Heute aus" for such a user.

#### Scenario: Card
- **WHEN** the parent opens the Category Break card on a day with Breaks Off Today
- **THEN** the card shows "Heute aus" for the user
