## Purpose
Groups the App Rules of one program into an App with an App Label that the parent sets, one App Category, one App Limit and one Rule Exception, and lets the parent manage the Apps on the Programs page of the web admin.

## ADDED Requirements

### Requirement: An App groups App Rules
An App SHALL have an App Label, one or more App Rules, one App Category, an optional App Limit and one Rule Exception. Apps SHALL be global, for all Restricted Users. The parent SHALL be able to add, change and delete Apps, and to add and remove the rules of an App.

#### Scenario: Launcher and game in one App
- **WHEN** the parent adds the App "Foo Racing" in Games with the file rule `FooLauncher.exe` and the folder rule `C:\Games\Foo\`
- **THEN** the App "Foo Racing" has two rules, the category Games and one App Limit field

### Requirement: The App of the selected rule decides
The rule precedence of `app-categories` SHALL select one App Rule for an exe. The category, the App Limit and the Rule Exception of the exe SHALL be those of the App of that rule. Each exe of an App SHALL thus have the same category, App Limit and Rule Exception.

#### Scenario: One App Limit for launcher and game
- **WHEN** the App "Foo Racing" in Games has the App Limit 60, the rules `FooLauncher.exe` and `C:\Games\Foo\`, and the Games usage reaches 60 minutes on a Tuesday
- **THEN** `FooLauncher.exe` and `C:\Games\Foo\Foo.exe` are both suspended

#### Scenario: Block for the whole App
- **WHEN** the parent sets "Immer sperren" on the App "Foo Racing"
- **THEN** `FooLauncher.exe` and each exe below `C:\Games\Foo\` are Blocked Programs

### Requirement: A match belongs to one App
Two App Rules with the same match type and the same pattern (without letter case) SHALL NOT exist in one scope, also not in two Apps (on the Policy Server, the scope is all devices or one device). The system SHALL refuse such a rule with status 409 and the German text "Diese Regel gehört schon zur App „{Name}“." and SHALL store nothing. Two different rules of two Apps that match the same exe SHALL stay possible; the rule precedence decides.

#### Scenario: Same exe name in a second App
- **WHEN** the App "Roblox" has the file rule `RobloxPlayerBeta.exe` and the parent adds the same file rule to the App "Online-Spiele"
- **THEN** the system answers 409 with the text that names "Roblox" and stores nothing

#### Scenario: File rule beats the folder of another App
- **WHEN** the App "Steam-Spiele" has the folder rule `C:\Program Files (x86)\Steam\steamapps\common\` in Games and the App "Lern-Spiel" has the file rule `Lernspiel.exe` in Study
- **THEN** `C:\Program Files (x86)\Steam\steamapps\common\Lern\Lernspiel.exe` is in the App "Lern-Spiel" and in Study

### Requirement: An App has at least one rule
The system SHALL refuse a change that leaves an App without a rule, with status 400 and the German text "Eine App braucht mindestens eine Regel. Lösche die App, wenn du sie nicht mehr brauchst." The delete of an App SHALL delete its rules.

#### Scenario: Remove the last rule
- **WHEN** the App "Roblox" has one rule and the parent removes it
- **THEN** the system refuses the change and the App keeps the rule

#### Scenario: Delete an App
- **WHEN** the parent deletes the App "Foo Racing" with two rules
- **THEN** both rules are gone, and `FooLauncher.exe` is in Unknown

### Requirement: The App Label is text of the parent
The App Label SHALL be text that the parent sets or confirms. The system SHALL remove control characters, trim it, and refuse an empty label or a label of more than 64 characters. The web admin SHALL show the App Label only as text, never as HTML.

#### Scenario: Label with markup
- **WHEN** the parent sets the App Label `<b>Minecraft</b>`
- **THEN** the web admin shows the text `<b>Minecraft</b>` and no bold text

#### Scenario: Empty label
- **WHEN** the parent saves an App with a label of only spaces
- **THEN** the system refuses the App

### Requirement: An App Label is unique in its scope
Two Apps in one scope SHALL NOT have the same App Label, without letter case (on the Policy Server, the scope is all devices or one device). The system SHALL refuse such a save with status 409 and the German text "Eine App mit dem Namen „{Name}“ gibt es schon." and SHALL store nothing.

#### Scenario: Label of another App
- **WHEN** the App "Minecraft" exists and the parent adds an App with the label "minecraft" in the same scope
- **THEN** the system answers 409 with the text that names "Minecraft" and stores nothing

### Requirement: A migration or a Pairing numbers a double label
A migration or a Pairing SHALL NOT fail for a double App Label. If an App in the same scope already has the label, the system SHALL add the next free number, for example "Minecraft (2)".

#### Scenario: Two rules with the same name
- **WHEN** the file rules `Minecraft.exe` and `MinecraftLauncher.exe` migrate, and both give the label "Minecraft"
- **THEN** the App Labels are "Minecraft" and "Minecraft (2)"

### Requirement: The App Label is not the App Name
The App Label SHALL be separate from the App Name of `app-usage`, which comes from the exe and is untrusted. The App Name SHALL never change an App Label without a parent action. Neither the App Label nor the App Name SHALL match an exe or change a category, a limit or a block. The service SHALL send an App Label to an LLM only as a data value inside a strict JSON schema.

#### Scenario: Exe with a false ProductName
- **WHEN** the App "Notizen" has the file rule `notes.exe`, and the child runs a `notes.exe` whose ProductName is "Mathe"
- **THEN** the Programs page shows the App Label "Notizen", and the App Label stays "Notizen"

### Requirement: Migration of App Rules to Apps
On the first start with this version the system SHALL, one time and in one transaction, make an App for each existing App Rule, with that one rule, the category, the App Limit and the Rule Exception of the rule, and the id of the rule as the id of the App. After the migration each exe SHALL have the same category, App Limit and Effective Block as before.

#### Scenario: Update of an install with rules
- **WHEN** an install has 40 App Rules and gets this version
- **THEN** it has 40 Apps, each with one rule, and no exe changes its category, limit or block

#### Scenario: Second start
- **WHEN** the service starts again after the migration and the parent put two rules into one App in between
- **THEN** the App keeps its two rules

### Requirement: The label of a migrated App
The migration SHALL take the App Label, in this order: the fixed label of a default rule; the App Name of an App Usage row of the last 30 days whose exe path the rule matches, if that path is below the WindowsApps folder, a Program Files folder or the Windows folder; a name from the pattern (the exe file name without `.exe`, the last folder name, or the Name part of the Package Family Name). It SHALL clean the label as "The App Label is text of the parent" states.

#### Scenario: Steam game folder rule
- **WHEN** the folder rule `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\` migrates
- **THEN** the App Label is "Beach Buggy Racing 2"

#### Scenario: Exe in a folder of the child
- **WHEN** the file rule `Game_x64.exe` migrates, and its only App Usage row has the path `C:\Users\Kid\Downloads\x\Game_x64.exe` and the App Name "Mathe Übungen"
- **THEN** the App Label is "Game_x64"

#### Scenario: Store app
- **WHEN** the Package Rule `Microsoft.MinecraftUWP_8wekyb3d8bbwe` migrates, and an App Usage row below its package folder has the App Name "Minecraft"
- **THEN** the App Label is "Minecraft"

### Requirement: Stored rules keep a copy of their App
The PC SHALL store on each App Rule a copy of the category, the App Limit and the Rule Exception of its App, and the Legacy Shape of `category-allow-deny`, in the same transaction as each change of the App. A version before this change that the parent installs over this version SHALL thus enforce the same category, limit and block for each exe.

#### Scenario: Rollback with an App of two rules
- **WHEN** the App "Foo Racing" in Games has the App Limit 60 and two rules, and the parent installs the version before this change
- **THEN** the older version has two rules in Games with the App Limit 60

### Requirement: Admin routes of Apps
The admin API SHALL let a signed-in admin list the Apps with their rules, their Effective Block and their use today, add an App with its rules, change an App and its rules, delete an App, and list the seen programs. On the Policy Server the same routes SHALL exist below the path of the device, with the same request and response shapes. A request without a valid Admin Session SHALL be refused.

#### Scenario: Not signed in
- **WHEN** a request without a valid Admin Session deletes the App "Roblox"
- **THEN** the system refuses the request and the App stays

### Requirement: The Programs page
The web admin SHALL have the page "Programme" on both hosts, with its own route and nav link. It SHALL show a section for each App Category, with the Category Mode, the Category Limit and the use of the category today, and the Apps of that category with their App Label, rules, Rule Exception, App Limit, Effective Block and use today. A search field SHALL filter the Apps by App Label and pattern.

#### Scenario: Search
- **WHEN** the parent types "mine" into the search field
- **THEN** the page shows only the Apps whose App Label or rule pattern contains "mine", for example "Minecraft"

#### Scenario: Old link
- **WHEN** the parent opens `/admin#/apps`
- **THEN** the page "Programme" opens

### Requirement: The use of an App today
The use of an App today SHALL be the sum of today's App Usage minutes of each exe whose last exe path the rule precedence resolves to a rule of that App, for all Restricted Users. On the Policy Server it SHALL use the uploaded App Usage of the selected device; a row without an exe path SHALL count only for a file rule of its exe name.

#### Scenario: Launcher and game
- **WHEN** the child used `FooLauncher.exe` for 5 minutes and `C:\Games\Foo\Foo.exe` for 40 minutes today
- **THEN** the App "Foo Racing" shows 45 minutes today

### Requirement: The box "Neue Programme"
The Programs page SHALL show on top a box "Neue Programme" with at most 10 programs that a Restricted User used in the last 7 days and that no App Rule matches, the most recent first, each with its App Name, its exe name and its minutes. For each program, one click SHALL assign a category or block it, and SHALL create an App with the rule of `app-categories` "Parent assigns a category from the App Usage table". The box SHALL be hidden when it is empty.

#### Scenario: Assign a category to a new game
- **WHEN** the child played `C:\Program Files (x86)\Steam\steamapps\common\Neues Spiel\Game.exe` yesterday with no rule, and the parent selects Games in the box
- **THEN** the system creates an App with the folder rule of that game folder in Games
- **AND** the program is no longer in the box

#### Scenario: Block a new program
- **WHEN** the box shows `cheat.exe` in `C:\Users\Kid\Downloads\` and the parent clicks "Sperren"
- **THEN** the system creates an App in Unknown with the file rule `cheat.exe` and "Immer sperren"

### Requirement: The dialog "App hinzufügen"
The dialog "App hinzufügen" SHALL offer the programs that the PC counted in the last 30 days (the seen programs), with their App Name, exe name and last exe path, and a search field. When the parent selects one, the dialog SHALL propose the rule of "Parent assigns a category from the App Usage table" and a label. The parent SHALL be able to change the proposal, add more rules, and type a rule by hand.

#### Scenario: Add a game from the seen programs
- **WHEN** the parent opens "App hinzufügen" and selects `Game_x64.exe` "Beach Buggy Racing 2" with a path below `steamapps\common\Beach Buggy Racing 2\`
- **THEN** the dialog proposes the folder rule of that game folder and the label "Beach Buggy Racing 2"

#### Scenario: Typed rule
- **WHEN** the parent types the file rule `FooLauncher.exe` into the dialog of the App "Foo Racing" and saves
- **THEN** the App has the new rule

### Requirement: The dialog shows which App gets the exe
For each seen program and each proposed rule, the dialog SHALL show the App that the exe resolves to now, if one exists, and the App that it will resolve to after the save.

#### Scenario: Exe of another App
- **WHEN** the parent selects a seen program below `steamapps\common\` and the App "Steam-Spiele" has the folder rule `steamapps\common\`
- **THEN** the dialog shows that the exe is now in "Steam-Spiele" and will be in the new App after the save

### Requirement: Seen programs are untrusted text
The system SHALL treat the exe name, the App Name and the path of a seen program as untrusted text: the web admin SHALL show them only as text, and only a parent action SHALL turn one of them into a rule or an App Label.

#### Scenario: App Name with markup in the dialog
- **WHEN** a seen program has the App Name `<img src=x onerror=alert(1)>`
- **THEN** the dialog shows the text as text and runs no script
