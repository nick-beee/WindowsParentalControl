# Spec Delta

## MODIFIED Requirements

### Requirement: Parent edits categories and rules in the web admin
The web admin SHALL let the parent set the weekday and weekend limit of each category except System (minutes from 0 to 1440, or no limit), and list, add, change and delete App Rules of each match type with their App Limits. Only a signed-in admin SHALL reach these functions. In Server Mode the web admin of the Policy Server SHALL do this, and the local routes and pages that change it SHALL refuse the change as server-mode "Local editors are read-only in Server Mode" states.

#### Scenario: Add a rule from the App Usage table
- **WHEN** the parent selects an app in the App Usage table and assigns it to Video
- **THEN** the system creates a file-name rule for that exe to Video
- **AND** the next usage of that exe counts for Video

#### Scenario: Invalid limit
- **WHEN** the parent enters a limit of 2000 minutes
- **THEN** the system refuses the value and keeps the old limit

#### Scenario: Not signed in
- **WHEN** a request to change a category limit has no valid admin session
- **THEN** the system refuses the request

#### Scenario: Change the category of a default Package Rule
- **WHEN** the parent opens the App Rules and changes the default Package Rule for `MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy` from System to Unknown
- **THEN** the rule list shows the rule as a Store app with the category Unknown
- **AND** the next use of the Widgets board counts for Unknown

#### Scenario: Add a Package Rule
- **WHEN** the parent adds a Package Rule for `Microsoft.MinecraftUWP_8wekyb3d8bbwe` to Games
- **THEN** the rule list shows the new rule as a Store app with the category Games
