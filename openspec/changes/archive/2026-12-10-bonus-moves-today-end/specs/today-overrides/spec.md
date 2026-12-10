# Spec Delta

## ADDED Requirements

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

## MODIFIED Requirements

### Requirement: The Fitting End of an approval
For a grant of N minutes of today, the service SHALL compute the Fitting End: the later of now and today's start, plus the remaining Allowance Time with the N minutes, plus the Breaks of the Break Plan of that time and one more Break (no Break if the rule is off or off today), rounded up to 5 minutes, at most 23:59. The extra Break covers the Continuous Use of the running cycle. Without a daily allowance below 1440 minutes there is no Fitting End. "Now" and the remaining Allowance Time SHALL be the values at the moment of the grant.

#### Scenario: Real case
- **WHEN** it is 19:25, today's end is 20:00, 20 minutes of Allowance Time are left, the parent approves 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:15

#### Scenario: Breaks in the time
- **WHEN** it is 18:00, 0 minutes are left, the parent approves 60 minutes and the Break Rule is 45/10 on
- **THEN** the Break Plan of 60 minutes has one Break, the running cycle adds one more, and the Fitting End is 19:20

#### Scenario: A Break near the grant
- **WHEN** it is 10:14, today's end is 10:20, 16 minutes are left after the grant, the Break Rule is 45/10 on and the child used the PC for 39 minutes without a Break
- **THEN** the Fitting End is 10:40, so the Break of 10 minutes comes and the child still uses all 16 minutes

#### Scenario: Time fits
- **WHEN** the Fitting End is not later than today's end
- **THEN** the grant does not move today's end

### Requirement: Approval with a later end
When the Fitting End of an approval option of a Grace Request for minutes of today is later than today's end and today's end is before 23:59, the button of that option SHALL show the end, for example "✅ +30 Min. (bis 20:30)". The answer SHALL have no extra choice. Each approval option SHALL give the Bonus Minutes and move today's end by the requirement "Each grant of today moves today's end when the time does not fit". The end on a button is a preview: the tap SHALL compute the Fitting End again.

#### Scenario: One tap
- **WHEN** the parent taps "✅ +30 Min. (bis 20:30)"
- **THEN** the child gets +30 Bonus Minutes, today's end is 20:30 and the request is approved

#### Scenario: Plain approval
- **WHEN** the time of an option fits before today's end
- **THEN** its button is "✅ +15 Min. erlauben", and a tap gives the Bonus Minutes and does not move today's end

#### Scenario: Smaller option
- **WHEN** the card shows "✅ +30 Min. (bis 20:30)" and "✅ +15 Min. (bis 20:15)" and the parent taps "+15"
- **THEN** the child gets +15 Bonus Minutes and today's end is 20:15

#### Scenario: End shown on the button
- **WHEN** no Allowance Time is left at 19:45, today's end is 20:00, the Break Rule is off, the card shows "✅ +30 Min. (bis 20:15)" and the parent taps it at 20:05
- **THEN** today's end is the Fitting End of the tap, 20:35, so the child can use the 30 minutes

#### Scenario: End already later
- **WHEN** today's end is already 21:00 when the parent taps "✅ +30 Min. (bis 20:30)"
- **THEN** the child gets +30 Bonus Minutes and today's end stays 21:00

#### Scenario: Request of another day
- **WHEN** the Grace Request is for a day before today
- **THEN** no button shows an end and the approval moves no end

#### Scenario: Card from before the update
- **WHEN** the parent taps the old extra row "⏰ +30 Min. und bis 20:15 Uhr" of a card from before the update
- **THEN** the service approves 30 minutes with the rule of a plain approval

### Requirement: The card names the earlier end
A Grace Request card with at least one button that shows an end SHALL contain one German line that today's time ends at today's end and that an approval moves the end.

#### Scenario: Card line
- **WHEN** the card shows "✅ +30 Min. (bis 20:30)" and today's end is 20:00
- **THEN** the card says "⏰ Heute ist um 20:00 Uhr Schluss. Eine Zustimmung verschiebt das Ende, damit die Zeit reicht."

### Requirement: The child hears of a later end
When today's Schedule Window end of a Restricted User moves later than the end that the service saw before on the same day, the service SHALL show a message in each active session of the user with the new end, in the Language Preset. The first end that the service sees on a day, also after a restart, gives no message. An earlier end gives no message. A grant that shows a bonus message and moves the end SHALL show one message with both values. A grant that shows no bonus message SHALL leave the message of the new end to the service.

#### Scenario: Bedtime Extension
- **WHEN** the parent moves today's end from 20:00 to 20:30 and the child uses the PC
- **THEN** the child sees "Heute darfst du länger: bis 20:30 Uhr."

#### Scenario: One message for an approval with a later end
- **WHEN** the parent approves 30 minutes and the approval moves today's end to 20:30
- **THEN** the child sees one message with +30 minutes and the end 20:30, and no second message for the end

#### Scenario: Approval that does not move the end
- **WHEN** the parent approves 30 minutes and the time fits before today's end
- **THEN** the child sees the plain bonus message

#### Scenario: Grant from the Parent Menu
- **WHEN** the parent gives +30 in the Parent Menu and the grant moves today's end to 20:30
- **THEN** the child sees "Heute darfst du länger: bis 20:30 Uhr." and no bonus message

#### Scenario: Approved schedule exception
- **WHEN** the parent approves a schedule exception of today with a later end
- **THEN** the child sees only the existing exception message, which names the end

### Requirement: Approval with an end in the web admin of the PC
The request list of the PC web admin SHALL show one approve button for a pending Grace Request for minutes. If the request has a Fitting End, the button SHALL show it ("Annehmen (bis 20:15)"). `POST /api/admin/resolve-request` SHALL move today's end for each approval of a request of today by the requirement "Each grant of today moves today's end when the time does not fit", and SHALL ignore a field `extendEnd`.

#### Scenario: Web admin approval
- **WHEN** the parent clicks "Annehmen (bis 20:15)" in the request list
- **THEN** the request is approved, the child gets +30 Bonus Minutes and today's end is 20:15

#### Scenario: Grant route names the end
- **WHEN** the parent gives +30 with `POST /api/admin/grant` and the grant moves today's end to 20:30
- **THEN** the answer has `todayEnd` "20:30" and the web admin shows the new end
