# app-categories Specification

## Purpose
Sorts each program of a Restricted User into an App Category, so that limits can apply to a kind of program (games, video) and not only to the whole session.

## Requirements

### Requirement: Fixed set of App Categories
The system SHALL provide the App Categories Games, Video, Social, Study, Creative, System and Unknown. The parent SHALL NOT add, delete or rename a category in this version.

#### Scenario: Categories after the first start
- **WHEN** the service starts on a new or an existing database
- **THEN** the seven categories exist, each one time

### Requirement: Default category limits
On the first start after the upgrade, the system SHALL set Games, Video, Social and Unknown to 120 minutes on a weekday and 180 minutes on Saturday and Sunday. Study, Creative and System SHALL have no limit. A later start SHALL NOT overwrite limits that the parent changed.

#### Scenario: First start after the upgrade
- **WHEN** the service starts for the first time with this version
- **THEN** Games has a weekday limit of 120 minutes and a weekend limit of 180 minutes
- **AND** Study has no limit

#### Scenario: Parent change survives a restart
- **WHEN** the parent sets the Games weekday limit to 90 minutes and the service restarts
- **THEN** the Games weekday limit is still 90 minutes

### Requirement: App Rules map an exe to a category
An App Rule SHALL map an exe to one App Category by one of three match types: the exact exe file name (for example `RobloxPlayerBeta.exe`), a folder prefix of the full exe path, or the Package Family Name of a Store package (a Package Rule, for example `Microsoft.WindowsNotepad_8wekyb3d8bbwe`). The match SHALL ignore letter case.

#### Scenario: Match by exe file name
- **WHEN** a rule maps the file name `RobloxPlayerBeta.exe` to Games and the child runs `C:\Users\Kid\AppData\Local\Roblox\Versions\v1\robloxplayerbeta.exe`
- **THEN** the exe is in Games

#### Scenario: Match by folder prefix
- **WHEN** a rule maps the folder `C:\Program Files (x86)\Steam\steamapps\common\` to Games and the child runs an exe below that folder
- **THEN** the exe is in Games

#### Scenario: Match by Package Family Name
- **WHEN** a Package Rule maps `Microsoft.WindowsNotepad_8wekyb3d8bbwe` to System and the child runs `C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe`
- **THEN** the exe is in System

#### Scenario: New version of a package
- **WHEN** the same Package Rule exists and Windows updates Notepad to the folder `Microsoft.WindowsNotepad_11.2701.5.0_x64__8wekyb3d8bbwe`
- **THEN** the exe below the new folder is in System

### Requirement: App Limit on a rule
An App Rule SHALL be able to carry an App Limit: a weekday and a weekend minute value (0 to 1440), or none. The App Limit SHALL apply to every exe that the rule resolves. It SHALL NOT be allowed on a rule for System.

#### Scenario: Rule with an App Limit
- **WHEN** the parent sets an App Limit of 180 weekday minutes on the rule for `Minecraft.Windows.exe`
- **THEN** the rule keeps the category Games and has the App Limit 180 on weekdays

### Requirement: Rule precedence
If more than one rule matches an exe, the system SHALL use a file-name rule first, then a Package Rule, then the longest matching folder before a shorter one. An exe that no rule matches SHALL be in Unknown.

#### Scenario: File name wins over folder
- **WHEN** a folder rule maps `C:\Games\` to Games, a file-name rule maps `editor.exe` to Creative, and the child runs `C:\Games\Tool\editor.exe`
- **THEN** the exe is in Creative

#### Scenario: Longest folder wins
- **WHEN** a rule maps `C:\Apps\` to Study, another maps `C:\Apps\Fun\` to Games, and the child runs `C:\Apps\Fun\x.exe`
- **THEN** the exe is in Games

#### Scenario: No rule
- **WHEN** no rule matches the exe `C:\Users\Kid\Downloads\new.exe`
- **THEN** the exe is in Unknown

#### Scenario: File name wins over a Package Rule
- **WHEN** a Package Rule maps `Microsoft.MinecraftUWP_8wekyb3d8bbwe` to Study, a file-name rule maps `Minecraft.Windows.exe` to Games, and the child runs `Minecraft.Windows.exe` below the folder of that package in `C:\Program Files\WindowsApps\`
- **THEN** the exe is in Games

#### Scenario: Package Rule wins over a folder
- **WHEN** a folder rule maps `C:\Program Files\WindowsApps\` to Games, a Package Rule maps `Microsoft.WindowsNotepad_8wekyb3d8bbwe` to System, and the child runs Notepad below the folder of that package
- **THEN** the exe is in System

### Requirement: Folder match on whole folder names
A folder rule SHALL match only on a whole folder boundary, after the system makes the path canonical (full path, `\` separators, no `..` parts).

#### Scenario: Similar folder name
- **WHEN** a rule maps `C:\Games\` to Games and the child runs `C:\GamesBackup\x.exe`
- **THEN** the rule does not match

#### Scenario: Path with parent references
- **WHEN** a rule maps `C:\Windows\` to System and an exe reports the path `C:\Windows\..\Users\Kid\x.exe`
- **THEN** the rule does not match, and the exe is in Unknown

### Requirement: Default App Rules
On the first start after the upgrade, the system SHALL create default rules: the Windows folder and the Parental Control install folder to System; the Steam `steamapps\common`, Epic Games and Riot Games folders and the Roblox and Minecraft exe names to Games; the Microsoft Office exe names (Word, Excel, PowerPoint, OneNote) to Study. A later start SHALL NOT add a default rule again that the parent deleted.

#### Scenario: Default rule for Steam games
- **WHEN** the service starts for the first time with this version and the child runs a game below `C:\Program Files (x86)\Steam\steamapps\common\`
- **THEN** the game is in Games

#### Scenario: Deleted default rule stays deleted
- **WHEN** the parent deletes the default Office rule for `WINWORD.EXE` and the service restarts
- **THEN** the rule does not exist

### Requirement: System category is never limited
The system SHALL never count usage for System and SHALL never suspend a process in System. The parent SHALL NOT set a limit on System.

#### Scenario: Limit on System is refused
- **WHEN** the parent tries to set a limit on System in the web admin
- **THEN** the system refuses the change and System keeps no limit

### Requirement: Parent edits categories and rules in the web admin
The web admin SHALL let the parent set the weekday and weekend limit of each category except System (minutes from 0 to 1440, or no limit), and list, add, change and delete App Rules of each match type with their App Limits. Only a signed-in admin SHALL reach these functions. In Server Mode the web admin of the Policy Server SHALL do this, and the local web admin SHALL be off as server-mode "The local web admin is off in Server Mode" states.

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

### Requirement: Exe data is untrusted
The system SHALL treat the exe path, the exe name and the window title that it gets from the Session Probe or the Session Agent as untrusted text: it SHALL use them only to match rules and to show them escaped in the admin pages.

#### Scenario: Script in a window title
- **WHEN** the Session Probe reports a window title or path that contains `<script>`
- **THEN** the admin page shows the text as text and runs no script

### Requirement: Package Family Name only from the WindowsApps folder
The system SHALL get the Package Family Name of an exe only if its canonical path is at least one folder below a package folder in the real `%ProgramFiles%\WindowsApps\` folder. The package folder name SHALL have the form `<Name>_<Version>_<Arch>_<ResourceId>_<PublisherId>`, where ResourceId can be empty. The Package Family Name SHALL be `<Name>_<PublisherId>`. A Package Rule SHALL NOT match any other path, and SHALL NOT match a bare file name.

#### Scenario: Copy of a Store exe in a folder of the child
- **WHEN** a Package Rule maps `Microsoft.WindowsNotepad_8wekyb3d8bbwe` to System and the child runs `C:\Users\Kid\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe`
- **THEN** the Package Rule does not match, and the exe is in Unknown

#### Scenario: Similar folder name
- **WHEN** the same Package Rule exists and an exe reports the path `C:\Program Files\WindowsApps.evil\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad.exe`
- **THEN** the Package Rule does not match

#### Scenario: Path with parent references
- **WHEN** the same Package Rule exists and an exe reports the path `C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\..\..\..\Users\Kid\x.exe`
- **THEN** the Package Rule does not match

#### Scenario: Folder name that is not a package folder
- **WHEN** an exe is below `C:\Program Files\WindowsApps\Deleted\` or below a folder name with fewer than five parts
- **THEN** no Package Rule matches the exe

#### Scenario: Same package name with another PublisherId
- **WHEN** an exe is below the package folder `Microsoft.WindowsNotepad_1.0.0.0_x64__abcdefghjkmnp` in `C:\Program Files\WindowsApps\`
- **THEN** the Package Rule for `Microsoft.WindowsNotepad_8wekyb3d8bbwe` does not match the exe

### Requirement: Default Package Rules
The system SHALL create default Package Rules one time per install, on a new and on an existing database: Notepad, Windows Terminal, the Widgets board, Calculator, Snipping Tool and Clock to System, and Paint to Creative. It SHALL NOT change an existing Package Rule with the same Package Family Name. A later start SHALL NOT add a default Package Rule again that the parent deleted. Microsoft Store, Xbox, video apps and games SHALL get no default rule.

#### Scenario: Upgrade of an existing install on Windows 11
- **WHEN** the service starts for the first time with this version on a database of the previous version and the child uses Notepad, Windows Terminal or the Widgets board
- **THEN** no Category Usage increases

#### Scenario: Second start
- **WHEN** the service starts again after the seed of the default Package Rules
- **THEN** each default Package Rule exists one time

#### Scenario: Deleted default Package Rule stays deleted
- **WHEN** the parent deletes the default Package Rule for Calculator and the service restarts
- **THEN** the rule does not exist, and Calculator counts in Unknown

#### Scenario: Store game stays in Unknown
- **WHEN** the child plays a Store game below `C:\Program Files\WindowsApps\` and no rule matches it
- **THEN** the time counts in Unknown

### Requirement: Validate a Package Rule
The system SHALL accept a Package Rule only with a Package Family Name of the form `<Name>_<PublisherId>`: Name has 3 to 50 characters of `A-Z`, `a-z`, `0-9`, `.` and `-`, and PublisherId has 13 characters of `a-z` and `0-9`. It SHALL store the PublisherId in lower case. It SHALL refuse each other value and keep the rules as they were.

#### Scenario: Value with a path
- **WHEN** the parent adds a Package Rule for `C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_8wekyb3d8bbwe`
- **THEN** the system refuses the rule

#### Scenario: Full package folder name
- **WHEN** the parent adds a Package Rule for `Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe`
- **THEN** the system refuses the rule

#### Scenario: Same family name in another letter case
- **WHEN** a Package Rule for `Microsoft.WindowsNotepad_8wekyb3d8bbwe` exists and the parent adds `microsoft.windowsnotepad_8WEKYB3D8BBWE`
- **THEN** the system refuses the rule as a duplicate
