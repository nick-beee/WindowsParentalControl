# policy-server delta

## ADDED Requirements

### Requirement: Category Break Rules in the policy
The server SHALL store the Category Break Rules of each user of a device with the checks of the PC: no System, no category two times, N from 10 to 240, M from 5 to 120. Each Policy Revision SHALL contain the field `categoryBreakRules` for each user, also as an empty list. A change of a Category Break Rule SHALL make a new revision for that device only. The first policy of a Pairing SHALL take the Category Break Rules of the PC.

#### Scenario: Parent sets a Games break on the server
- **WHEN** the parent turns on the Games Category Break Rule of `Kid` on the device "Kinder-PC"
- **THEN** the server makes a new revision for "Kinder-PC" with the rule, and no other device gets a revision

#### Scenario: Pairing keeps the rules of the PC
- **WHEN** a PC with a Games Category Break Rule pairs with the server
- **THEN** revision 1 contains the Games Category Break Rule

### Requirement: The guard key of a revision
When a revision contains at least one Category Break Rule that is on, the server SHALL add the settings key `policy_requires` with the value `category_breaks` to that revision. It SHALL NOT store the key in its settings table, and the settings route of the web admin SHALL refuse the key with status 400. A revision without a Category Break Rule that is on SHALL NOT contain the key.

#### Scenario: Rule on
- **WHEN** the Games Category Break Rule of `Kid` is on
- **THEN** each revision of that device has `policy_requires` = "category_breaks"

#### Scenario: All rules off
- **WHEN** the parent turns off the last Category Break Rule of a device
- **THEN** the next revision of that device has no key `policy_requires`

### Requirement: The server knows the policy features of each device
The server SHALL store the policy features that a device names in the `features` query parameter of its last valid signed poll. A device that never named features SHALL have none. The device list SHALL show a device without the feature `category_breaks` that still has a Category Break Rule that is on.

#### Scenario: PC downgraded
- **WHEN** a device with a Games Category Break Rule that is on polls again without the feature
- **THEN** the device list shows that the PC does not know its Category Breaks
- **AND** the revisions of the device keep the guard key, so the PC refuses them

### Requirement: No Category Break for a device without the feature
The server SHALL refuse a Category Break Rule that is on for a device without the feature `category_breaks`, with status 409 and the German text "Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC." It SHALL accept a rule that is off and the removal of a rule.

#### Scenario: Older PC
- **WHEN** the device "Alter-PC" polls without the `features` parameter and the parent turns on a Games Category Break Rule for its user
- **THEN** the server answers 409 with the German text and stores nothing

#### Scenario: PC updated
- **WHEN** "Alter-PC" gets this version and polls with `features=category_breaks`
- **THEN** the parent can turn on the Games Category Break Rule for its user

### Requirement: The server reports the feature category_breaks
The server SHALL name the feature `category_breaks` in its features, in the same places as the feature `telegram`.

#### Scenario: Poll answer
- **WHEN** a PC polls a server with this version
- **THEN** the features of the answer include `category_breaks`

### Requirement: Category Break routes on the server
For each device, the server SHALL offer the Category Break routes of the PC below the path of the device, with the same request and response shapes. `playMinutes` SHALL be 0 and `breakEndsAt` null, because the server has no live state.

#### Scenario: Same card on both hosts
- **WHEN** the card "Pausen" saves a Games Category Break Rule on the server and on a PC in Local Mode
- **THEN** both hosts accept the same request body and give the same response shape

### Requirement: The server sends end_category_break
The end route SHALL send the Server Command `end_category_break` for the user and the category, with the expiry and the states of the other Server Commands. A command from a Telegram button SHALL also carry the start of its Category Break. The server SHALL send this command only to a device with the feature `category_breaks`.

#### Scenario: Parent ends a Games break on the server
- **WHEN** a Games Category Break of `Kid` runs on a connected PC and the parent clicks the end button in the web admin of the server
- **THEN** the server sends `end_category_break` and shows the result of the PC

