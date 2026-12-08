# Spec Delta

## ADDED Requirements

### Requirement: Breaks Off Today in a Policy Revision
A user of a Policy Revision SHALL have the optional field `breaksOffDate` ("yyyy-MM-dd"). The PC stores it at the apply and has Breaks Off Today on the day of the Control Time Zone that equals it. A revision without the field clears it. The PC reports the Policy Feature `breaks_off_today`. The field restricts nothing, so a revision with it gets no guard key.

#### Scenario: Apply
- **WHEN** the PC applies a revision with `breaksOffDate` of today for the child
- **THEN** the Break Rule and the Category Break Rules of the child do not apply today, and a running Break ends

#### Scenario: Older PC
- **WHEN** a PC without the feature gets a revision with the field
- **THEN** it applies the revision and keeps its Breaks

#### Scenario: Old date
- **WHEN** the field names the day before today
- **THEN** the Breaks apply

### Requirement: The child hears of a later end in Server Mode
After the apply of a Policy Revision that moves today's end of a Restricted User later, the PC SHALL show the message of a later end (change `bedtime-extension`). With an `approved_minutes` decision of the same round, the child gets one message with the minutes and the end.

#### Scenario: Approval with a later end
- **WHEN** the PC applies the revision and the `approved_minutes` decision of an approval with a later end
- **THEN** the child sees one message with +30 minutes and the new end
