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

### Requirement: Each App Category has a Category Mode
Each App Category SHALL have a Category Mode: Allowed or Blocked. The mode SHALL be global, for all Restricted Users. Browser SHALL be Blocked when the system creates it; each other category SHALL be Allowed when the system creates its mode. A later start SHALL NOT overwrite a mode that the parent changed. In a Blocked category each exe whose selected App Rule belongs to an App with the Rule Exception `inherit` SHALL be a Blocked Program, as `blocked-programs` states.

#### Scenario: Default modes after the update
- **WHEN** the service starts for the first time with the version of `category-allow-deny`
- **THEN** Browser is Blocked and Games, Video, Social, Study, Creative, System and Unknown are Allowed

#### Scenario: Mode survives a restart
- **WHEN** the parent sets Video to Blocked and the service restarts
- **THEN** Video is still Blocked

### Requirement: The limits of a Blocked category stay
The Category Limit, the App Limits and the Category Break Rules of a Blocked category SHALL stay stored. They SHALL apply to the exes of that category that are not blocked, that is, the exes whose selected rule belongs to an App with the Rule Exception `allow`. In an Allowed category the limits apply as before.

#### Scenario: Limit kept while Blocked
- **WHEN** Games has the weekday limit 120, the parent sets Games to Blocked and later to Allowed
- **THEN** Games still has the weekday limit 120

#### Scenario: Allowed exception in a Blocked category counts for its category
- **WHEN** Games is Blocked with the weekday limit 120, the App "Minecraft" has the Rule Exception `allow`, and the child plays Minecraft on a Tuesday
- **THEN** Minecraft runs and its time counts for Games
- **AND** Minecraft is suspended when the Games usage reaches 120 minutes

### Requirement: A Rule Exception on each App Rule
Each App SHALL have one Rule Exception: `inherit`, `allow` or `block`, and it SHALL apply to each App Rule of the App. A new App SHALL have `inherit` if the parent selects no other value. `allow` SHALL make the exes of the App not blocked, also in a Blocked category. `block` SHALL make them blocked, also in an Allowed category. `inherit` SHALL follow the Category Mode of the category of the App. The rule precedence SHALL select the one rule whose App decides.

#### Scenario: Allow one game in a Blocked category
- **WHEN** Games is Blocked, the App "Roblox" has `inherit`, the App "Minecraft" has `allow`, and the child starts both
- **THEN** Roblox is closed as a Blocked Start
- **AND** Minecraft runs

#### Scenario: Block one program in an Allowed category
- **WHEN** Video is Allowed and the App "VLC" in Video with the rule `vlc.exe` has `block`
- **THEN** `vlc.exe` is a Blocked Program

#### Scenario: Allow in an Allowed category
- **WHEN** Study is Allowed and the App "Word" with the rule `WINWORD.EXE` has `allow`
- **THEN** `WINWORD.EXE` is not blocked, and its time counts for Study as before
- **AND** it stays not blocked if the parent later sets Study to Blocked
