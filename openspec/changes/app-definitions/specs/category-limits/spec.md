## ADDED Requirements

### Requirement: App Limit messages name the App Label
Where a warning or a suspension message to the child names the app of an App Limit, the system SHALL name it by the App Label of the App. It SHALL send each such message at most one time per App and day, also if the App has more than one rule. The App Label SHALL be shown as plain text.

#### Scenario: Warning for an App with two rules
- **WHEN** the App "Foo Racing" has the App Limit 60 and the rules `FooLauncher.exe` and `C:\Games\Foo\`, both run, and the Games usage reaches 55 minutes on a Tuesday
- **THEN** the child gets one message that "Foo Racing" ends in 5 minutes

#### Scenario: Suspension message
- **WHEN** the same App reaches its App Limit while Foo.exe runs
- **THEN** the child gets one message that names "Foo Racing" and says it is paused
