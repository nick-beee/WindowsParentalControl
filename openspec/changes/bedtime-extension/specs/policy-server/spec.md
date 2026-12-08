# Spec Delta

## ADDED Requirements

### Requirement: Today routes on the server
The Policy Server SHALL serve the today routes of the PC (change `bedtime-extension`) for each device, below `/api/admin/devices/{deviceId}`, with the same request and answer shapes. Today is the day of the Control Time Zone of the PC. Each command changes the policy and makes one Policy Revision. The answer item has `breaksFeature` (false if the PC does not report `breaks_off_today`).

#### Scenario: Bedtime on the server
- **WHEN** the parent posts `{"noEnd":true}` for a child of a device
- **THEN** the policy has the exception of today with the end 23:59 and a new revision exists

### Requirement: No Breaks Off Today for a device without the feature
The server SHALL refuse `{"off":true}` with 409 and a German text for a device that does not report the Policy Feature `breaks_off_today`, and SHALL keep the policy.

#### Scenario: Old PC
- **WHEN** the device reports only `category_breaks` and the parent posts `{"off":true}`
- **THEN** the answer is 409 and no revision is made

### Requirement: The field breaksOffDate in a revision
The server SHALL write the stored day off of a user into the field `breaksOffDate` of each revision, and SHALL leave the field out when the user has none. A new Pairing takes the field from the first policy of the PC.

#### Scenario: Revision
- **WHEN** the parent turns the Breaks off today for a child
- **THEN** the next revision has `breaksOffDate` of today for that user
