# Spec Delta

## MODIFIED Requirements

### Requirement: Parent edits categories and rules in the web admin
The web admin SHALL let the parent set the weekday and weekend limit of each category except System (minutes from 0 to 1440, or no limit), and list, add, change and delete App Rules of each match type with their App Limits. Only a signed-in admin SHALL reach these functions. In Server Mode the web admin of the Policy Server SHALL do this, and the local web admin SHALL be off as server-mode "The local web admin is off in Server Mode" states.

When the parent assigns a category to a row of the App Usage table, the web admin SHALL change the file-name rule for the exe name of that row if one exists, because a file-name rule decides the category before each Package Rule and each folder rule. Else it SHALL create or change the rule that matches the app of that row most narrowly: a Package Rule for the Package Family Name if the last exe path of the row is below the WindowsApps folder, a folder rule for the game folder if the path is below a game library folder (app-usage "The App Name comes from the exe path"), and else a file-name rule for the exe name. A row without an exe path SHALL get a file-name rule. The row SHALL show the category of the rule that the assign changes, or no category if that rule does not exist.

#### Scenario: Add a rule from the App Usage table
- **WHEN** the parent selects an app in the App Usage table and assigns it to Video, and the row has no Store package and no game folder
- **THEN** the system creates a file-name rule for that exe to Video
- **AND** the next usage of that exe counts for Video

#### Scenario: Add a rule for a game with a generic exe name
- **WHEN** the parent assigns the row `Game_x64.exe` "Beach Buggy Racing 2" with the path `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe` to Games, and no file-name rule for `Game_x64.exe` exists
- **THEN** the system creates a folder rule for `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\` to Games
- **AND** another game whose exe is also named `Game_x64.exe` keeps its category

#### Scenario: Add a rule for a Store app from the App Usage table
- **WHEN** the parent assigns a row whose path is below the WindowsApps folder in the package `Microsoft.MinecraftUWP_8wekyb3d8bbwe` to Games, and no file-name rule for the exe name of the row exists
- **THEN** the system creates a Package Rule for `Microsoft.MinecraftUWP_8wekyb3d8bbwe` to Games

#### Scenario: A file-name rule for the exe exists
- **WHEN** the row `Minecraft.Windows.exe` "Minecraft" has a path below the WindowsApps folder in the package `Microsoft.MinecraftUWP_8wekyb3d8bbwe`, the default file-name rule maps `Minecraft.Windows.exe` to Games, and the parent assigns the row to Video
- **THEN** the system changes the file-name rule `Minecraft.Windows.exe` to Video and creates no Package Rule
- **AND** the row shows Video
- **AND** the next use of `Minecraft.Windows.exe` counts for Video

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

### Requirement: Exe data is untrusted
The system SHALL treat the exe path, the exe name, the window title and the App Name that it gets from the Session Probe, the Session Agent or the exe file as untrusted text: it SHALL use the exe path and the exe name only to match rules and to show them escaped in the admin pages, and it SHALL use the window title and the App Name only to show them escaped. The App Name SHALL never match a rule.

#### Scenario: Script in a window title
- **WHEN** the Session Probe reports a window title or path that contains `<script>`
- **THEN** the admin page shows the text as text and runs no script

#### Scenario: App Name that looks like a rule
- **WHEN** the ProductName of an exe in the Downloads folder is "Microsoft Word" and a file-name rule maps `WINWORD.EXE` to Study
- **THEN** the exe does not count for Study
