# Spec Delta

## MODIFIED Requirements

### Requirement: Approval with a later end on the server card
Each approval of minutes on a Grace Request card of the server SHALL apply the requirement "Each grant of today moves today's end when the time does not fit" of `today-overrides`: for a request of today, the tap makes the Bonus Grant, the schedule exception of today with the Fitting End of the tap if it is later than today's end, one Policy Revision and the Request Decision `approved_minutes`, in one transaction. The card SHALL have no extra row. Each approval button whose time does not fit before today's end SHALL show the end at the time of the card, and the card SHALL then have the line about today's end.

#### Scenario: Values of the server
- **WHEN** the server makes the card or handles a tap
- **THEN** it computes the Fitting End from the policy of the device, the Control Time Zone of the PC and the last usage day that the PC sent, before it adds the Bonus Grant

#### Scenario: Server card
- **WHEN** the PC sends a request for 30 minutes at 19:30, today's end is 20:00, 30 minutes are left and the Break Rule is off
- **THEN** the card shows "✅ +30 Min. (bis 20:30)", "✅ +15 Min. (bis 20:15)" and "❌ Ablehnen", each in its own row, and the line about today's end

#### Scenario: Tap
- **WHEN** the parent taps "✅ +30 Min. (bis 20:30)"
- **THEN** one Policy Revision has the Bonus Grant and the exception with the end 20:30, the PC gets an `approved_minutes` decision, and the card says "✅ Erlaubt: +30 Min. und heute bis 20:30 Uhr"

#### Scenario: Time fits
- **WHEN** the time of an option fits before today's end
- **THEN** its button is "✅ +30 Min. erlauben" and a tap makes no exception

#### Scenario: Old card
- **WHEN** the parent taps the extra row of a card from before the update
- **THEN** the server approves the requested minutes with the rule of a plain tap

#### Scenario: Refused policy
- **WHEN** the change gives a policy that the PC refuses
- **THEN** nothing changes and the request stays open
