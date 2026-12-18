# today-overrides Specification

## Purpose
Lets the parent relax the limits of one Restricted User for today only: move today's Schedule Window end later (Bedtime Extension), turn the Breaks off for today (Breaks Off Today), and approve more time together with a later end.

## Requirements

### Requirement: Bedtime Extension moves only today's end
The service SHALL let the parent move today's Schedule Window end of one Restricted User by +30 minutes, by +60 minutes, or to 23:59 ("Kein Ende heute"). The new end is at most 23:59. Today is the day of the Control Time Zone. The command SHALL change no daily minutes, no start and no other day.

#### Scenario: +30 minutes
- **WHEN** today's end is 20:00 and the parent sends +30
- **THEN** today's end is 20:30 and the daily minutes and the start of today stay the same

#### Scenario: Cap at 23:59
- **WHEN** today's end is 23:45 and the parent sends +30
- **THEN** today's end is 23:59

#### Scenario: Kein Ende heute
- **WHEN** the parent sends "Kein Ende heute"
- **THEN** today's end is 23:59

#### Scenario: End already 23:59
- **WHEN** today's end is 23:59 and the parent sends +30, +60 or "Kein Ende heute"
- **THEN** the service refuses the command with a German text and changes nothing

#### Scenario: No schedule
- **WHEN** the user has no limit and no schedule today
- **THEN** the service refuses the command with a German text and changes nothing

### Requirement: A Bedtime Extension is a schedule exception for today
The service SHALL store a Bedtime Extension as the schedule exception of today. If today has an exception, only its end changes. Else the new exception gets the daily minutes and the start of today's day schedule, or of the base limit without one, and the new end.

#### Scenario: Existing exception
- **WHEN** today has the exception 150 minutes, 10:00 to 20:00 and the parent sends +60
- **THEN** the exception of today is 150 minutes, 10:00 to 21:00

#### Scenario: Day schedule
- **WHEN** today has no exception, the day schedule of the weekday is 90 minutes, 14:00 to 19:30 and the parent sends +30
- **THEN** a new exception of today is 90 minutes, 14:00 to 20:00, and the day schedule does not change

#### Scenario: Next day
- **WHEN** the Control Time Zone reaches the next day
- **THEN** the exception of the day before does not apply and the schedule of the new day applies

### Requirement: Breaks Off Today
The service SHALL let the parent turn the Break Rule and the Category Break Rules of one Restricted User off for today only, and on again for today. The stored rules SHALL NOT change. On the next day of the Control Time Zone the rules apply again with no parent action. The service SHALL store the day, so that a service restart keeps it.

#### Scenario: Off for today
- **WHEN** the parent sends "Pausen heute aus" for a user with the Break Rule 45/10 on
- **THEN** no break warning and no Break comes today, and the stored rule is still 45/10 on

#### Scenario: Restart
- **WHEN** the service restarts on the same day after "Pausen heute aus"
- **THEN** no Break comes today

#### Scenario: Day change
- **WHEN** the Control Time Zone reaches the next day
- **THEN** the Break Rule and the Category Break Rules apply again, and Continuous Use and the Category Play Time start at 0

#### Scenario: On again
- **WHEN** the parent sends "Pausen heute wieder an" on the same day
- **THEN** the rules apply again, and Continuous Use and the Category Play Time start at 0

### Requirement: Breaks Off Today ends a running Break
When Breaks Off Today starts, the service SHALL end a running Break and each running Category Break of the user at once, with the rules of the end by the parent. A Break that ends leaves the session locked until the child unlocks it. A Category Break that ends resumes its Suspended Apps. No program closes.

#### Scenario: Running Break
- **WHEN** a Break of the user runs until 18:40 and the parent sends "Pausen heute aus" at 18:35
- **THEN** the Break ends at once and the child can unlock the session

#### Scenario: Running Category Break
- **WHEN** a Category Break of Games runs and the parent sends "Pausen heute aus"
- **THEN** the Category Break ends and the suspended games resume

### Requirement: The Fitting End of an approval
For a grant of N minutes of today, the service SHALL compute the Fitting End as the earlier of two ends, rounded up to 5 minutes, at most 23:59:
- the end of the time: the later of now and today's start, plus the remaining Allowance Time with the N minutes, plus the Breaks of the Break Plan of that time and one more Break;
- the end of the grant: the later of now and today's end, plus N, plus the Breaks of the Break Plan of N and one more Break.
There is no Break if the rule is off or off today. So a grant moves today's end only by the granted time and the Breaks in it, not by all the remaining Allowance Time.

#### Scenario: Real case
- **WHEN** it is 19:25, today's end is 20:00, 20 minutes of Allowance Time are left, the parent approves 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:15

#### Scenario: Breaks in the time
- **WHEN** it is 18:00, today's end is 19:00, 0 minutes are left, the parent approves 60 minutes and the Break Rule is 45/10 on
- **THEN** the Break Plan of 60 minutes has one Break, the running cycle adds one more, and the Fitting End is 19:20

#### Scenario: Time fits
- **WHEN** the Fitting End is not later than today's end
- **THEN** the grant does not move today's end

#### Scenario: Unused Allowance Time
- **WHEN** it is 19:30, today's end is 20:00, 120 minutes of Allowance Time are left, the parent gives 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:30, not 22:00

#### Scenario: Breaks in the granted time
- **WHEN** it is 19:30, today's end is 20:00, 90 minutes are left, the parent gives 30 minutes and the Break Rule is 45/10 on
- **THEN** the Break Plan of 30 minutes has no Break, the running cycle adds one, and the Fitting End is 20:40

#### Scenario: After the end with time left
- **WHEN** it is 20:10, today's end was 20:00, 120 minutes are left, the parent gives 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:40

### Requirement: The inputs of the Fitting End
The inputs of the Fitting End SHALL be the values at the moment of the grant: "now", the remaining Allowance Time before the grant, and the N minutes of the grant. The extra Break of the Fitting End covers the Continuous Use of the running cycle. Without a daily allowance below 1440 minutes there is no end of the time, and the Fitting End SHALL be the end of the grant. A grant of 0 minutes has no Fitting End.

#### Scenario: A Break near the grant
- **WHEN** it is 10:14, today's end is 10:20, 1 minute is left, the parent approves 15 minutes, the Break Rule is 45/10 on and the child used the PC for 39 minutes without a Break
- **THEN** the Fitting End is 10:40, so the Break of 10 minutes comes and the child still uses all 16 minutes

#### Scenario: No daily allowance
- **WHEN** it is 19:30, today's end is 20:00, the day has no daily allowance below 1440 minutes, the parent gives 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:30 and the grant moves today's end to 20:30

### Requirement: Approval with a later end
When the Fitting End of an approval option of a Grace Request for minutes of today is later than today's end and today's end is before 23:59, the button of that option SHALL show the end, for example "✅ +30 Min. (bis 20:30)". The answer SHALL have no extra choice. Each approval option SHALL give the Bonus Minutes and move today's end by the requirement "Each grant of today moves today's end when the time does not fit".

#### Scenario: One tap
- **WHEN** the parent taps "✅ +30 Min. (bis 20:30)"
- **THEN** the child gets +30 Bonus Minutes, today's end is 20:30 and the request is approved

#### Scenario: Plain approval
- **WHEN** the time of an option fits before today's end
- **THEN** its button is "✅ +15 Min. erlauben", and a tap gives the Bonus Minutes and does not move today's end

#### Scenario: Smaller option
- **WHEN** the card shows "✅ +30 Min. (bis 20:30)" and "✅ +15 Min. (bis 20:15)" and the parent taps "+15"
- **THEN** the child gets +15 Bonus Minutes and today's end is 20:15

#### Scenario: Request of another day
- **WHEN** the Grace Request is for a day before today
- **THEN** no button shows an end and the approval moves no end

#### Scenario: Card from before the update
- **WHEN** the parent taps the old extra row "⏰ +30 Min. und bis 20:15 Uhr" of a card from before the update
- **THEN** the service approves 30 minutes with the rule of a plain approval

### Requirement: The end on a button is a preview
The end on a button is a preview: the tap SHALL compute the Fitting End again.

#### Scenario: End shown on the button
- **WHEN** no Allowance Time is left at 19:45, today's end is 20:00, the Break Rule is off, the card shows "✅ +30 Min. (bis 20:15)" and the parent taps it at 20:05
- **THEN** today's end is the Fitting End of the tap, 20:35, so the child can use the 30 minutes

#### Scenario: End already later
- **WHEN** today's end is already 21:00 when the parent taps "✅ +30 Min. (bis 20:30)"
- **THEN** the child gets +30 Bonus Minutes and today's end stays 21:00

### Requirement: The card names the earlier end
A Grace Request card with at least one button that shows an end SHALL contain one German line that today's time ends at today's end and that an approval moves the end.

#### Scenario: Card line
- **WHEN** the card shows "✅ +30 Min. (bis 20:30)" and today's end is 20:00
- **THEN** the card says "⏰ Heute ist um 20:00 Uhr Schluss. Eine Zustimmung verschiebt das Ende, damit die Zeit reicht."

### Requirement: The child hears of a later end
When today's Schedule Window end of a Restricted User moves later than the end that the service saw before on the same day, the service SHALL show a message in each active session of the user with the new end, in the Language Preset. The first end that the service sees on a day, also after a restart, gives no message. An earlier end gives no message.

#### Scenario: Bedtime Extension
- **WHEN** the parent moves today's end from 20:00 to 20:30 and the child uses the PC
- **THEN** the child sees "Heute darfst du länger: bis 20:30 Uhr."

#### Scenario: Approval that does not move the end
- **WHEN** the parent approves 30 minutes and the time fits before today's end
- **THEN** the child sees the plain bonus message

#### Scenario: Approved schedule exception
- **WHEN** the parent approves a schedule exception of today with a later end
- **THEN** the child sees only the existing exception message, which names the end

### Requirement: One message for a grant that moves the end
A grant that shows a bonus message and moves the end SHALL show one message with both values. A grant that shows no bonus message SHALL leave the message of the new end to the service.

#### Scenario: One message for an approval with a later end
- **WHEN** the parent approves 30 minutes and the approval moves today's end to 20:30
- **THEN** the child sees one message with +30 minutes and the end 20:30, and no second message for the end

#### Scenario: Grant from the Parent Menu
- **WHEN** the parent gives +30 in the Parent Menu and the grant moves today's end to 20:30
- **THEN** the child sees "Heute darfst du länger: bis 20:30 Uhr." and no bonus message

### Requirement: The child hears of Breaks Off Today
When Breaks Off Today starts or ends by the parent, the service SHALL show a message in each active session of the user, in the Language Preset. The day change gives no message. If the start ended a running Break, the session stays locked, so the service SHALL show the message in the first minute after the child unlocks the session, if the day off still applies. The child SHALL NOT get the end message of a Break or a Category Break that Breaks Off Today ends.

#### Scenario: Off
- **WHEN** the parent sends "Pausen heute aus"
- **THEN** the child sees "Deine Eltern haben die Pausen für heute ausgeschaltet. Morgen gelten sie wieder."

#### Scenario: On again
- **WHEN** the parent sends "Pausen heute wieder an"
- **THEN** the child sees "Die Pausen gelten heute wieder."

#### Scenario: Off during a Break
- **WHEN** a Break locked the session of the child and the parent sends "Pausen heute aus"
- **THEN** the Break ends, and the child sees the message of the day off in the first minute after the unlock

#### Scenario: Off during a Category Break
- **WHEN** a Category Break of Games runs and the parent sends "Pausen heute aus"
- **THEN** the games resume, and the child sees the message of the day off and not "Die Pause für Spiele ist vorbei"

### Requirement: Admin API for today on the PC
The service SHALL serve `GET /api/admin/today` (each Restricted User with today's date, start, end, normal end, extended flag and breaks-off flag), `POST /api/admin/today/{userId}/bedtime` with `{"addMinutes":30|60}` or `{"noEnd":true}`, and `POST /api/admin/today/{userId}/breaks` with `{"off":true|false}`. A command answers the new item. Each route needs an Admin Session and answers 403 in Server Mode.

#### Scenario: Bedtime command
- **WHEN** the parent posts `{"addMinutes":30}` for a user with today's end 20:00
- **THEN** the answer is 200 with `scheduleEnd` "20:30" and `extended` true

#### Scenario: Bad body
- **WHEN** the body has `addMinutes` 45
- **THEN** the answer is 400 with a German text and nothing changes

#### Scenario: Unknown user
- **WHEN** the user id is not a Restricted User
- **THEN** the answer is 404

### Requirement: Approval with an end in the web admin of the PC
The request list of the PC web admin SHALL show one approve button for a pending Grace Request for minutes. If the request has a Fitting End, the button SHALL show it ("Annehmen (bis 20:15)"). `POST /api/admin/resolve-request` SHALL move today's end for each approval of a request of today by the requirement "Each grant of today moves today's end when the time does not fit", and SHALL ignore a field `extendEnd`.

#### Scenario: Web admin approval
- **WHEN** the parent clicks "Annehmen (bis 20:15)" in the request list
- **THEN** the request is approved, the child gets +30 Bonus Minutes and today's end is 20:15

#### Scenario: Grant route names the end
- **WHEN** the parent gives +30 with `POST /api/admin/grant` and the grant moves today's end to 20:30
- **THEN** the answer has `todayEnd` "20:30" and the web admin shows the new end

### Requirement: The commands act at once in the web admin
The web admin of the PC and of the Policy Server SHALL show a block "Heute" on the child tile of the overview and for each child on the page "Zeiten": today's end (with a mark if it is extended), the buttons "+30 Min.", "+60 Min.", "Kein Ende heute", and "Pausen heute aus" or "Pausen wieder an". A button sends its command at once and shows the result. It is not a field of the save bar.

#### Scenario: Button
- **WHEN** the parent clicks "+30 Min." on the child tile
- **THEN** the web admin sends the command, shows the new end and shows no unsaved change

#### Scenario: Feature missing on the server
- **WHEN** the PC of the child does not report the feature `breaks_off_today`
- **THEN** the server web admin shows no "Pausen heute aus" button and a German hint that the PC needs an update

### Requirement: The command /heute of the PC bot
In Local Mode the Telegram bot of the PC SHALL answer `/heute` with one message for each Restricted User: today's end, the breaks state, and the buttons "🌙 +30 Min.", "🌙 +60 Min.", "🌙 Kein Ende heute", and "☕ Pausen heute aus" or "☕ Pausen wieder an". A button runs the same command as the web admin and edits the message with the result.

#### Scenario: Telegram button
- **WHEN** the parent taps "🌙 +30 Min." for a child with today's end 20:00
- **THEN** today's end is 20:30 and the message says "Heute bis 20:30 Uhr"

### Requirement: Each grant of today moves today's end when the time does not fit
For each grant of Bonus Minutes for today, the service SHALL compute the Fitting End at the moment of the grant, before it adds the minutes. If the Fitting End is later than today's end, the service SHALL move today's end to it, as a Bedtime Extension, together with the grant. It SHALL never move the end earlier, and a grant for another day SHALL move no end.

#### Scenario: Each grant path
- **WHEN** the parent approves a Grace Request for minutes with any option, or gives minutes in the Parent Menu of the PC bot, in a Session Prompt answer of the PC bot, in the web admin of the PC or in the Admin app
- **THEN** the grant follows this requirement

#### Scenario: Plain approval that does not fit
- **WHEN** it is 19:30, today's end is 20:00, 30 minutes of Allowance Time are left, the Break Rule is off and the parent approves 30 minutes
- **THEN** the child gets 30 Bonus Minutes and today's end is 20:30

#### Scenario: Time fits
- **WHEN** it is 19:00, today's end is 22:00, 30 minutes are left and the parent gives 30 minutes
- **THEN** the child gets 30 Bonus Minutes and today's end stays 22:00

#### Scenario: No end today
- **WHEN** today's end is 23:59 and the parent gives 60 minutes
- **THEN** the child gets 60 Bonus Minutes and no exception changes

#### Scenario: Direct grant
- **WHEN** it is 19:45, today's end is 20:00, 0 minutes are left, the Break Rule is off and the parent gives +30 in the web admin of the PC
- **THEN** the child gets 30 Bonus Minutes and today's end is 20:15

#### Scenario: Grant counts once
- **WHEN** it is 19:30, 30 minutes are left, today's end is 20:00 and the parent gives +30
- **THEN** today's end is 20:30, not 21:00

#### Scenario: End already later
- **WHEN** the Fitting End of a grant is 20:30 and today's end is already 21:00
- **THEN** today's end stays 21:00

#### Scenario: Request of another day
- **WHEN** the parent approves a Grace Request of a day before today
- **THEN** the Bonus Minutes go to that day and no end moves
