# Spec Delta

## ADDED Requirements

### Requirement: Approval with a later end on the server card
A Grace Request card for minutes of today SHALL get the extra choice "⏰ +N Min. und bis HH:MM Uhr" when the Fitting End (change `bedtime-extension`) is later than today's end of the policy. A tap makes the Bonus Grant, the schedule exception of today with the end of the button, one Policy Revision and the Request Decision `approved_minutes`, in one transaction.

#### Scenario: Values of the server
- **WHEN** the server makes the card
- **THEN** it computes the Fitting End from the policy of the device, the Control Time Zone of the PC and the last usage day that the PC sent

#### Scenario: Server card
- **WHEN** the PC sends a request for 30 minutes at 19:25, today's end is 20:00 and 20 minutes are left
- **THEN** the card shows "⏰ +30 Min. und bis 20:15 Uhr" and the line about the earlier end

#### Scenario: Tap
- **WHEN** the parent taps the extra choice
- **THEN** one Policy Revision has the Bonus Grant and the exception with the end 20:15, and the PC gets an `approved_minutes` decision

#### Scenario: Refused policy
- **WHEN** the change gives a policy that the PC refuses
- **THEN** nothing changes and the request stays open

### Requirement: The command /heute of the server bot
The bot of the Policy Server SHALL answer `/heute` from the Parent Chat with one message for each Restricted User of the chosen device (the device selection of `/status` applies): today's end, the breaks state, and the buttons "🌙 +30 Min.", "🌙 +60 Min.", "🌙 Kein Ende heute", and "☕ Pausen heute aus" or "☕ Pausen wieder an". A tap changes the policy, makes a Policy Revision and edits the message with the result.

#### Scenario: Bedtime button
- **WHEN** the parent taps "🌙 +60 Min." for a child with today's end 20:00
- **THEN** the policy has the exception of today with the end 21:00 and the message says "Heute bis 21:00 Uhr"

#### Scenario: PC without the feature
- **WHEN** the PC does not report `breaks_off_today`
- **THEN** the message has no breaks button and says that the PC needs an update

#### Scenario: Offline PC
- **WHEN** the PC was not seen in the last 2 minutes
- **THEN** the message says that the PC gets the change at its next contact
