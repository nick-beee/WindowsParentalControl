## MODIFIED Requirements

### Requirement: Fixed set of App Categories
The system SHALL provide the App Categories Games, Video, Social, Study, Creative, System, Unknown and Browser. The parent SHALL NOT add, delete or rename a category in this version.

#### Scenario: Categories after the first start
- **WHEN** the service starts on a new or an existing database
- **THEN** the eight categories exist, each one time

#### Scenario: Browser after the update
- **WHEN** the service starts for the first time with this version on a database of the previous version
- **THEN** the category Browser exists with no Category Limit and the Category Mode Blocked
- **AND** the limits of the other seven categories do not change

### Requirement: Default category limits
On the first start after the upgrade, the system SHALL set Games, Video, Social and Unknown to 120 minutes on a weekday and 180 minutes on Saturday and Sunday. Study, Creative, System and Browser SHALL have no limit. A later start SHALL NOT overwrite limits that the parent changed.

#### Scenario: First start after the upgrade
- **WHEN** the service starts for the first time with this version
- **THEN** Games has a weekday limit of 120 minutes and a weekend limit of 180 minutes
- **AND** Study has no limit

#### Scenario: Parent change survives a restart
- **WHEN** the parent sets the Games weekday limit to 90 minutes and the service restarts
- **THEN** the Games weekday limit is still 90 minutes

#### Scenario: Browser has no default limit
- **WHEN** the service creates the category Browser
- **THEN** Browser has no weekday limit and no weekend limit

### Requirement: Parent edits categories and rules in the web admin
The web admin SHALL let the parent set the weekday and weekend limit of each category except System (minutes from 0 to 1440, or no limit), set the Category Mode of each category except System and Unknown, and list, add, change and delete App Rules of each match type with their App Limits and their Rule Exceptions. Only a signed-in admin SHALL reach these functions. In Server Mode the web admin of the Policy Server SHALL do this, and the local web admin SHALL be off as server-mode "The local web admin is off in Server Mode" states.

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

#### Scenario: Set a category to Blocked
- **WHEN** the parent selects "Gesperrt" for Games and saves
- **THEN** the categories list shows Games as "Gesperrt"
- **AND** each rule of Games with "Wie Kategorie" shows that it blocks

#### Scenario: Not signed in for a mode change
- **WHEN** a request to set the Category Mode of Games has no valid admin session
- **THEN** the system refuses the request and the mode does not change

## ADDED Requirements

### Requirement: Each App Category has a Category Mode
Each App Category SHALL have a Category Mode: Allowed or Blocked. The mode SHALL be global, for all Restricted Users. Browser SHALL be Blocked when the system creates it; each other category SHALL be Allowed when the system creates its mode. A later start SHALL NOT overwrite a mode that the parent changed. In a Blocked category each exe whose selected App Rule has the Rule Exception `inherit` SHALL be a Blocked Program, as `blocked-programs` states.

#### Scenario: Default modes after the update
- **WHEN** the service starts for the first time with this version
- **THEN** Browser is Blocked and Games, Video, Social, Study, Creative, System and Unknown are Allowed

#### Scenario: Mode survives a restart
- **WHEN** the parent sets Video to Blocked and the service restarts
- **THEN** Video is still Blocked

### Requirement: The limits of a Blocked category stay
The Category Limit, the App Limits and the Category Break Rules of a Blocked category SHALL stay stored. They SHALL apply to the exes of that category that are not blocked, that is, the exes whose selected rule has the Rule Exception `allow`. In an Allowed category the limits apply as before.

#### Scenario: Limit kept while Blocked
- **WHEN** Games has the weekday limit 120, the parent sets Games to Blocked and later to Allowed
- **THEN** Games still has the weekday limit 120

#### Scenario: Allowed exception in a Blocked category counts for its category
- **WHEN** Games is Blocked with the weekday limit 120, the rule for `Minecraft.Windows.exe` has the Rule Exception `allow`, and the child plays Minecraft on a Tuesday
- **THEN** Minecraft runs and its time counts for Games
- **AND** Minecraft is suspended when the Games usage reaches 120 minutes

### Requirement: System and Unknown cannot be Blocked
The system SHALL refuse the Category Mode Blocked for System and for Unknown and SHALL keep the mode Allowed. A rule for System SHALL have only the Rule Exception `inherit`.

#### Scenario: Block System
- **WHEN** the parent sets System to Blocked
- **THEN** the system refuses the change and System stays Allowed

#### Scenario: Block Unknown
- **WHEN** the parent sets Unknown to Blocked
- **THEN** the system refuses the change and Unknown stays Allowed
- **AND** an exe without a rule, for example a new installer in the Downloads folder, is not a Blocked Program

#### Scenario: Exception on a System rule
- **WHEN** the parent sets the Rule Exception `allow` on the default rule for the Windows folder
- **THEN** the system refuses the change and the rule keeps `inherit`

### Requirement: The Browser category
Browser SHALL be the App Category of the web browsers. The default browser rules of `blocked-programs` SHALL put the browsers into it. The parent SHALL be able to set Browser to Allowed, to give it a Category Limit, and to give its rules App Limits, as for each other category except System. Browser time SHALL count only for Browser, not for Unknown.

#### Scenario: Browsers allowed with a limit
- **WHEN** the parent sets Browser to Allowed with the weekday limit 30, and the child uses Firefox for 30 minutes on a Tuesday
- **THEN** Firefox runs for 30 minutes and its time counts for Browser
- **AND** Firefox is suspended at 30 minutes of Browser usage, not closed

#### Scenario: Browser time does not use the Unknown limit
- **WHEN** Browser is Allowed without a limit, Unknown has the weekday limit 120, and the child uses Chrome for 60 minutes
- **THEN** the Unknown usage of the day does not grow by these 60 minutes

### Requirement: A Rule Exception on each App Rule
Each App Rule SHALL have one Rule Exception: `inherit`, `allow` or `block`. A new rule SHALL have `inherit` if the parent selects no other value. `allow` SHALL make the exes of the rule not blocked, also in a Blocked category. `block` SHALL make them blocked, also in an Allowed category. `inherit` SHALL follow the Category Mode of the category of the rule. The rule precedence of "Rule precedence" SHALL select the one rule whose Rule Exception decides.

#### Scenario: Allow one game in a Blocked category
- **WHEN** Games is Blocked, the rule for `RobloxPlayerBeta.exe` has `inherit`, the rule for `Minecraft.Windows.exe` has `allow`, and the child starts both
- **THEN** Roblox is closed as a Blocked Start
- **AND** Minecraft runs

#### Scenario: Block one program in an Allowed category
- **WHEN** Video is Allowed and the rule for `vlc.exe` in Video has `block`
- **THEN** `vlc.exe` is a Blocked Program

#### Scenario: Allow in an Allowed category
- **WHEN** Study is Allowed and the rule for `WINWORD.EXE` has `allow`
- **THEN** `WINWORD.EXE` is not blocked, and its time counts for Study as before
- **AND** it stays not blocked if the parent later sets Study to Blocked

### Requirement: Migration of the block switch
On the first start with this version the system SHALL, one time and in one transaction, give each existing App Rule a Rule Exception: `block` if its block was on, else `inherit`. It SHALL give no rule the exception `allow`. After the migration, each exe SHALL be a Blocked Program if and only if it was one before, and it SHALL have the same limit.

#### Scenario: Blocked game
- **WHEN** an install has a file rule `game2.exe` in Games with the block on, and gets this version
- **THEN** the rule stays in Games with `block`, and Games stays Allowed

#### Scenario: Second start
- **WHEN** the service starts again after the migration and the parent changed the rule `chrome.exe` to Video with `allow` in between
- **THEN** the rule stays in Video with `allow`

### Requirement: Migration of the default browser rules
In the same transaction as the migration of the block switch, the system SHALL move each default browser rule that still has its seed state to Browser with `inherit`. The seed state is a file rule for one of the 15 default browser names, in Unknown, with the block on and no App Limit. Each other rule SHALL keep its category. A default browser rule that the parent deleted SHALL stay deleted.

#### Scenario: Untouched default browser
- **WHEN** an install has the default rule `chrome.exe` in Unknown with the block on and no App Limit, and gets this version
- **THEN** the rule `chrome.exe` is in Browser with `inherit`, and Chrome is still a Blocked Program

#### Scenario: Browser that the parent unblocked
- **WHEN** an install has the default rule `firefox.exe` in Unknown with the block off, and gets this version
- **THEN** the rule `firefox.exe` stays in Unknown with `inherit`, and Firefox is not a Blocked Program
- **AND** Firefox time counts for Unknown as before

#### Scenario: Browser that the parent moved to Video
- **WHEN** an install has the rule `chrome.exe` in Video with the block on, and gets this version
- **THEN** the rule stays in Video with `block`

#### Scenario: Deleted default browser
- **WHEN** the parent deleted the default rule for `opera.exe` before the update
- **THEN** no rule for `opera.exe` exists after the update

### Requirement: The stored rules stay readable for an older version
The PC SHALL keep in its App Rules the category and the block in the form that a version before this change reads (the Legacy Shape): Browser as Unknown, and the block as the field `isBlocked` of `policy-server` "The block field of a revision". It SHALL update this form in the same transaction as each change of a rule or of a Category Mode. A version before this change that the parent installs over this version SHALL thus block each exe that this version blocked when it stopped.

#### Scenario: Rollback with the default browsers
- **WHEN** this version has the default browser rules in Browser with `inherit` and Browser Blocked, and the parent installs the version before this change
- **THEN** the older version closes a start of Chrome as a Blocked Start

#### Scenario: Rollback with a Blocked category
- **WHEN** Games is Blocked and the rule for `RobloxPlayerBeta.exe` has `inherit`, and the parent installs the version before this change
- **THEN** the older version closes a start of Roblox as a Blocked Start
