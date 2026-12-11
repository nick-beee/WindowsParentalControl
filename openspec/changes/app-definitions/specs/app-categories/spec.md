## MODIFIED Requirements

### Requirement: App Rules map an exe to a category
An App Rule SHALL be one match of an App, as `app-definitions` states. It SHALL match an exe by one of three match types: the exact exe file name (for example `RobloxPlayerBeta.exe`), a folder prefix of the full exe path, or the Package Family Name of a Store package (a Package Rule, for example `Microsoft.WindowsNotepad_8wekyb3d8bbwe`). The match SHALL ignore letter case. The exe SHALL get the App Category of the App of the rule.

#### Scenario: Match by exe file name
- **WHEN** an App in Games has the rule for the file name `RobloxPlayerBeta.exe` and the child runs `C:\Users\Kid\AppData\Local\Roblox\Versions\v1\robloxplayerbeta.exe`
- **THEN** the exe is in Games

#### Scenario: Match by folder prefix
- **WHEN** an App in Games has the rule for the folder `C:\Program Files (x86)\Steam\steamapps\common\` and the child runs an exe below that folder
- **THEN** the exe is in Games

#### Scenario: Match by Package Family Name
- **WHEN** an App in System has the Package Rule `Microsoft.WindowsNotepad_8wekyb3d8bbwe` and the child runs `C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe`
- **THEN** the exe is in System

#### Scenario: New version of a package
- **WHEN** the same Package Rule exists and Windows updates Notepad to the folder `Microsoft.WindowsNotepad_11.2701.5.0_x64__8wekyb3d8bbwe`
- **THEN** the exe below the new folder is in System

### Requirement: App Limit on a rule
An App SHALL be able to carry an App Limit: a weekday and a weekend minute value (0 to 1440), or none. The App Limit SHALL apply to every exe that a rule of the App resolves. It SHALL NOT be allowed on an App in System.

#### Scenario: Rule with an App Limit
- **WHEN** the parent sets an App Limit of 180 weekday minutes on the App "Minecraft" with the rule `Minecraft.Windows.exe`
- **THEN** the App keeps the category Games and has the App Limit 180 on weekdays

#### Scenario: App Limit for two rules
- **WHEN** the App "Foo Racing" has the rules `FooLauncher.exe` and `C:\Games\Foo\` and the App Limit 60
- **THEN** both rules resolve to the App Limit 60

### Requirement: Default App Rules
On the first start after the upgrade, the system SHALL create default rules: the Windows folder and the Parental Control install folder to System; the Steam `steamapps\common`, Epic Games and Riot Games folders and the Roblox and Minecraft exe names to Games; the Microsoft Office exe names (Word, Excel, PowerPoint, OneNote) to Study. Each default rule SHALL be the one rule of its own App with a fixed App Label. A later start SHALL NOT add a default rule again that the parent deleted.

#### Scenario: Default rule for Steam games
- **WHEN** the service starts for the first time with this version and the child runs a game below `C:\Program Files (x86)\Steam\steamapps\common\`
- **THEN** the game is in Games

#### Scenario: Deleted default rule stays deleted
- **WHEN** the parent deletes the default App of the rule for `WINWORD.EXE` and the service restarts
- **THEN** the rule does not exist

### Requirement: Parent edits categories and rules in the web admin
The web admin SHALL let the parent, on the page "Programme", set the weekday and weekend limit of each category except System (minutes from 0 to 1440, or no limit), set the Category Mode of each category except System and Unknown, and list, add, change and delete Apps with their rules of each match type, their App Limits and their Rule Exceptions. Only a signed-in admin SHALL reach these functions. In Server Mode the web admin of the Policy Server SHALL do this, and the local web admin SHALL be off as server-mode "The local web admin is off in Server Mode" states.

#### Scenario: Invalid limit
- **WHEN** the parent enters a limit of 2000 minutes
- **THEN** the system refuses the value and keeps the old limit

#### Scenario: Not signed in
- **WHEN** a request to change a category limit has no valid admin session
- **THEN** the system refuses the request

#### Scenario: Change the category of a default Package Rule
- **WHEN** the parent opens the page "Programme" and changes the default App of the Package Rule `MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy` from System to Unknown
- **THEN** the page shows the App in the section Unknown with its rule as a Store app
- **AND** the next use of the Widgets board counts for Unknown

#### Scenario: Add a Package Rule
- **WHEN** the parent adds an App with the Package Rule `Microsoft.MinecraftUWP_8wekyb3d8bbwe` to Games
- **THEN** the page shows the new App in the section Games with its rule as a Store app

#### Scenario: Set a category to Blocked
- **WHEN** the parent selects "Gesperrt" for Games and saves
- **THEN** the section Games shows "Gesperrt"
- **AND** each App of Games with "Wie Kategorie" shows that it blocks

#### Scenario: Not signed in for a mode change
- **WHEN** a request to set the Category Mode of Games has no valid admin session
- **THEN** the system refuses the request and the mode does not change

### Requirement: Parent assigns a category from the App Usage table
When the parent assigns a category to a row of the App Usage table or of the box "Neue Programme", the web admin SHALL find the first rule that applies: the file-name rule for the exe name if one exists (it decides before the other rules), a Package Rule if the last exe path is below the WindowsApps folder, a folder rule for the game folder if the path is below a game library folder, else a file-name rule. If that rule exists, the system SHALL change the category of its App. Else it SHALL create a new App with that one rule. The row SHALL show the category of that App, or none.

#### Scenario: Add a rule from the App Usage table
- **WHEN** the parent selects an app in the App Usage table and assigns it to Video, and the row has no Store package and no game folder
- **THEN** the system creates an App with a file-name rule for that exe in Video
- **AND** the next usage of that exe counts for Video

#### Scenario: Add a rule for a game with a generic exe name
- **WHEN** the parent assigns the row `Game_x64.exe` "Beach Buggy Racing 2" with the path `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe` to Games, and no file-name rule for `Game_x64.exe` exists
- **THEN** the system creates an App with a folder rule for `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\` in Games
- **AND** another game whose exe is also named `Game_x64.exe` keeps its category

#### Scenario: Add a rule for a Store app from the App Usage table
- **WHEN** the parent assigns a row whose path is below the WindowsApps folder in the package `Microsoft.MinecraftUWP_8wekyb3d8bbwe` to Games, and no file-name rule for the exe name of the row exists
- **THEN** the system creates an App with a Package Rule for `Microsoft.MinecraftUWP_8wekyb3d8bbwe` in Games

#### Scenario: A file-name rule for the exe exists
- **WHEN** the row `Minecraft.Windows.exe` "Minecraft" has a path below the WindowsApps folder in the package `Microsoft.MinecraftUWP_8wekyb3d8bbwe`, the default App with the file-name rule `Minecraft.Windows.exe` is in Games, and the parent assigns the row to Video
- **THEN** the system changes the category of that App to Video and creates no Package Rule
- **AND** the row shows Video
- **AND** the next use of `Minecraft.Windows.exe` counts for Video

#### Scenario: The rule is one of two rules of an App
- **WHEN** the row `FooLauncher.exe` resolves to the App "Foo Racing" with two rules in Games, and the parent assigns the row to Video
- **THEN** the system changes the category of the App "Foo Racing" to Video, for both rules
