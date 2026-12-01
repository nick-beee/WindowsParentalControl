# server-mode delta

## ADDED Requirements

### Requirement: Category Break Rules in a Policy Revision
The service SHALL apply the Category Break Rules of each user of a Policy Revision (the field `categoryBreakRules`) in the same transaction as the rest of the policy. A list SHALL replace the stored rules of that user; an empty list SHALL remove them. A user without the field SHALL keep its stored rules. The service SHALL refuse the whole revision if a rule names System or an unknown category, names a category two times for one user, or has N or M out of range, and SHALL keep the applied policy.

#### Scenario: Games rule from the server
- **WHEN** revision 12 sets the Games Category Break Rule of `Kid` to "on, 60, 15" and applies
- **THEN** the PC starts a Games Category Break after 60 minutes of Category Play Time of Games

#### Scenario: Rule out of range
- **WHEN** a valid signed revision has a Category Break Rule with M = 2
- **THEN** the PC refuses the revision, keeps the applied policy and writes an event

#### Scenario: Revision of an older server
- **WHEN** the PC has a Games Category Break Rule and applies a revision without the field `categoryBreakRules`
- **THEN** the PC keeps the Games Category Break Rule

### Requirement: Refuse a revision that needs an unknown feature
The settings key `policy_requires` of a Policy Revision SHALL name the policy features that the PC must know to enforce the revision, as a list separated by commas. The service SHALL refuse the whole revision if it does not know one of these features, SHALL keep the applied policy, and SHALL write an event. It SHALL NOT store the key in its settings. A PC before this change refuses the key because it is not in its allowlist.

#### Scenario: Older PC and a Category Break Rule
- **WHEN** a PC of the version before this change gets a revision with a Category Break Rule that is on and the key `policy_requires` = "category_breaks"
- **THEN** the PC refuses the whole revision and keeps the applied policy, also its limits
- **AND** the PC does not apply the other parts of the revision without the Category Break Rule

### Requirement: Show a revision that needs a newer version
When the service refuses a revision because of `policy_requires`, the Admin app SHALL show that the revision needs a newer version of Parental Control on this PC.

#### Scenario: Unknown feature
- **WHEN** a valid signed revision has `policy_requires` = "category_breaks,later_feature" and the PC knows only `category_breaks`
- **THEN** the PC refuses the revision and keeps the applied policy
- **AND** the Admin app shows that the revision needs a newer version

### Requirement: The PC reports its policy features
In Server Mode the service SHALL send the list of its policy features in each poll, as the query parameter `features` of the signed request target (for example `/api/device/poll?after=7&features=category_breaks`). With this change the list SHALL be `category_breaks`.

#### Scenario: Poll after the update
- **WHEN** a PC with this version polls the server
- **THEN** the signed request target names `features=category_breaks`

### Requirement: The Server Command end_category_break
In Server Mode the service SHALL run the Server Command `end_category_break` with the checks of the other Server Commands: a valid signature, the Device ID of this PC, an expiry that is not past in server time, and an id that the PC did not run. It SHALL send the result done, no break or failed.

#### Scenario: End a Games break from the server
- **WHEN** a Games Category Break of `Kid` runs and the PC gets `end_category_break` for `Kid`, Games and the start of that break
- **THEN** the PC ends the Games Category Break and sends the result done

### Requirement: What end_category_break ends
The command `end_category_break` SHALL end only the running Category Break of its user and App Category, and, if the command carries a start, only the Category Break with that start. It SHALL NOT end a session Break. A PC before this change refuses the unknown kind, and the web admin shows the command as failed.

#### Scenario: Break already over
- **WHEN** the PC gets `end_category_break` with the start of a Games Category Break that already ended
- **THEN** the PC changes nothing and sends the result no break

#### Scenario: The session Break stays
- **WHEN** a session Break and a Games Category Break of `Kid` run and the PC gets `end_category_break` for Games
- **THEN** only the Games Category Break ends and the session stays locked

### Requirement: The PC keeps its Category Break Rules with an older server
If the server does not report the feature `category_breaks`, the service SHALL keep its stored Category Break Rules and enforce them, SHALL send no Parent Alert of a Category Break, and the Admin app SHALL show "The server does not know category breaks. Update the server. This PC keeps its category breaks."

#### Scenario: Pairing with an older server
- **WHEN** a PC with a Games Category Break Rule pairs with a server that does not report `category_breaks`
- **THEN** the PC keeps the Games Category Break Rule and enforces it
- **AND** the Admin app shows the text about the server

## MODIFIED Requirements

### Requirement: The sync writes only policy data
An apply SHALL change only the policy: users and their restricted flag, the daily limits and windows, the day schedules, the schedule exceptions, the break rules, the Category Break Rules, the App Categories, the App Rules for all PCs and for this PC, and the policy keys of the settings. It SHALL never change usage, Category Usage, events, captures, the runtime state of the enforcement (the Category Play Time and a running Category Break change only as the requirement "Change of a Category Break Rule" of `category-breaks` states), the TOTP data, the Admin Sessions, the Telegram token, the Control Time Zone or the data folder settings.

#### Scenario: Usage survives an apply
- **WHEN** the child used 50 minutes of Games today and a new revision applies
- **THEN** the Category Usage of Games today is still 50 minutes

#### Scenario: Secrets are not in the policy
- **WHEN** a revision contains a key for the TOTP secret or the Telegram token
- **THEN** the PC refuses the revision and keeps the applied policy

#### Scenario: Category Play Time survives an apply
- **WHEN** the Category Play Time of Games is 40 minutes and a new revision with the same Games Category Break Rule applies
- **THEN** the Category Play Time of Games is still 40 minutes

