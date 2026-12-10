# Spec Delta

## ADDED Requirements

### Requirement: A grant of the web admin moves today's end
`POST /api/admin/devices/{id}/grant` SHALL apply the requirement "Each grant of today moves today's end when the time does not fit" of `today-overrides`: the server computes the Fitting End before it adds the Bonus Grant, and writes the schedule exception of today with the Fitting End in the same Policy Revision as the Bonus Grant if it is later than today's end. The answer SHALL have the field `todayEnd` ("HH:mm") when the end moved. The web admin SHALL show the new end.

#### Scenario: Grant that moves the end
- **WHEN** it is 19:30 on the PC, 30 minutes are left, today's end is 20:00, the Break Rule is off and the parent grants 30 minutes
- **THEN** one new revision has the Bonus Grant and the exception of today with the end 20:30, and the answer has `todayEnd` "20:30"

#### Scenario: Grant that fits
- **WHEN** today's end is 22:00 and the parent grants 30 minutes at 19:30 with 30 minutes left
- **THEN** the revision has the Bonus Grant and no exception, and the answer has no `todayEnd`
