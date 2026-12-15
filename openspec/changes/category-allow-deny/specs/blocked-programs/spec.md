## MODIFIED Requirements

### Requirement: Block on an App Rule
An exe SHALL be a Blocked Program when the App Rule that the rule precedence selects for it has the Effective Block: its Rule Exception is `block`, or its Rule Exception is `inherit` and the Category Mode of its category is Blocked. An exe that no rule matches is in Unknown, and Unknown is never Blocked, so a Category Mode never blocks it. The rule SHALL keep its category and its App Limit. They SHALL have no effect while the Effective Block is on, and they SHALL apply again when it ends.

#### Scenario: Blocked file rule
- **WHEN** a file rule for `chrome.exe` has the Rule Exception `block` and the child runs `C:\Program Files\Google\Chrome\Application\chrome.exe`
- **THEN** the exe is a Blocked Program

#### Scenario: Rule in a Blocked category
- **WHEN** the file rule for `chrome.exe` is in Browser with `inherit`, Browser is Blocked, and the child runs Chrome
- **THEN** the exe is a Blocked Program

#### Scenario: Allowed rule in a Blocked category
- **WHEN** Browser is Blocked and the file rule for `firefox.exe` in Browser has `allow`
- **THEN** `firefox.exe` is not a Blocked Program and its time counts in Browser

#### Scenario: No App Limit warning for a blocked program
- **WHEN** the rule for `chrome.exe` has the Effective Block and an App Limit, a suspended Chrome process is in the session of the child, and the App Limit has 5 minutes left
- **THEN** the child gets no warning that Chrome ends

#### Scenario: Block removed
- **WHEN** the parent changes the Rule Exception of the rule for `chrome.exe`, which has the category Video and Video is Allowed, from `block` to `inherit`
- **THEN** `chrome.exe` is not a Blocked Program
- **AND** its time counts in Video

### Requirement: The block follows the rule precedence
The system SHALL decide the block of an exe from the one App Rule that the rule precedence of `app-categories` selects for that exe. A file rule without the Effective Block SHALL thus allow an exe below a blocked folder, and a rule with `allow` SHALL allow an exe below a folder of a Blocked category.

#### Scenario: Exception in a blocked folder
- **WHEN** a folder rule for `C:\Tools\` has `block`, a file rule maps `calc2.exe` to Study with `inherit`, Study is Allowed, and the child runs `C:\Tools\calc2.exe`
- **THEN** the exe is not a Blocked Program and counts in Study

#### Scenario: Longest folder decides
- **WHEN** a rule for `C:\Apps\` has `block` and a rule maps `C:\Apps\School\` to Study with `inherit` and Study is Allowed
- **THEN** `C:\Apps\School\x.exe` is not a Blocked Program
- **AND** `C:\Apps\Other\y.exe` is a Blocked Program

#### Scenario: Blocked file rule for a Store exe
- **WHEN** a file rule for `Notepad.exe` has `block`, the default Package Rule maps `Microsoft.WindowsNotepad_8wekyb3d8bbwe` to System, and the child starts the Store Notepad below `C:\Program Files\WindowsApps\`
- **THEN** the exe is a Blocked Program, and the system closes it as a Blocked Start

#### Scenario: Allowed game below a folder of a Blocked category
- **WHEN** Games is Blocked, the default folder rule maps `C:\Program Files (x86)\Steam\steamapps\common\` to Games with `inherit`, and a folder rule for `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\` in Games has `allow`
- **THEN** `Game_x64.exe` below the Beach Buggy Racing 2 folder is not a Blocked Program
- **AND** each other game below `steamapps\common` is a Blocked Program

### Requirement: Programs that are never blocked
The system SHALL never close or suspend because of a block, also if a rule matches with the Effective Block and also if the category of the rule is Blocked: an exe below the Windows folder or the Parental Control install folder, the Trusted WebView2 Runtime (`msedgewebview2.exe` below `Microsoft\EdgeWebView\Application\` in a Program Files folder), a process outside the sessions of Restricted Users, or a process whose exe path it cannot read. Each other `msedgewebview2.exe` SHALL be an ordinary exe for a block.

#### Scenario: WebView2 host
- **WHEN** a folder rule for `C:\Program Files (x86)\Microsoft\` has `block` and a Study app starts `msedgewebview2.exe` below that folder
- **THEN** `msedgewebview2.exe` keeps running

#### Scenario: Game renamed as WebView2 in a blocked folder
- **WHEN** a folder rule for `C:\Users\Kid\Downloads\` has `block` and the child starts a game that it copied as `C:\Users\Kid\Downloads\wv\msedgewebview2.exe`
- **THEN** the system closes the process within 5 seconds after its start

#### Scenario: Windows program
- **WHEN** a file rule for `cmd.exe` has `block` and the child runs `C:\Windows\System32\cmd.exe`
- **THEN** the command prompt keeps running

#### Scenario: Windows program in a Blocked category
- **WHEN** a file rule maps `cmd.exe` to Games with `inherit`, Games is Blocked, and the child runs `C:\Windows\System32\cmd.exe`
- **THEN** the command prompt keeps running

#### Scenario: Notepad stub on Windows 11
- **WHEN** a file rule for `notepad.exe` has `block` and the child runs `C:\Windows\System32\notepad.exe` on Windows 11
- **THEN** the system does not close or suspend the stub below `C:\Windows`
- **AND** the Store Notepad that the stub starts below `C:\Program Files\WindowsApps\` is a Blocked Program, as the requirement "The block follows the rule precedence" states

#### Scenario: Parent session
- **WHEN** an Administrator starts `chrome.exe` in another session while `chrome.exe` is blocked
- **THEN** the Chrome of the Administrator keeps running

### Requirement: Refuse a block that cannot apply
The system SHALL refuse the Rule Exception `block` on a rule for the System category, on a folder rule for the Windows folder or the install folder or a folder below them, and on a file rule for `msedgewebview2.exe` or for an exe file name of Parental Control. It SHALL refuse the Rule Exception `allow` on a rule for the System category. It SHALL refuse the Category Mode Blocked for System and for Unknown. In each case it SHALL keep the rule or the mode as it was. A Package Rule SHALL accept each Rule Exception.

#### Scenario: Block on System
- **WHEN** the parent sets the Rule Exception `block` on a rule with the category System
- **THEN** the system refuses the change and the rule keeps `inherit`

#### Scenario: Block on WebView2
- **WHEN** the parent adds a file rule for `msedgewebview2.exe` with `block`
- **THEN** the system refuses the rule

#### Scenario: Block on a Package Rule
- **WHEN** the parent adds a Package Rule for `Microsoft.MinecraftUWP_8wekyb3d8bbwe` with the category Games and `block`
- **THEN** the system stores the rule
- **AND** the child cannot start the Store Minecraft: the system closes it as a Blocked Start

#### Scenario: Unknown to Blocked
- **WHEN** the parent sets Unknown to Blocked
- **THEN** the system refuses the change and Unknown stays Allowed

### Requirement: Default blocked browsers
The system SHALL create file rules with the category Browser and the Rule Exception `inherit` for `chrome.exe`, `firefox.exe`, `msedge.exe`, `opera.exe`, `brave.exe`, `vivaldi.exe`, `browser.exe`, `iexplore.exe`, `chromium.exe`, `waterfox.exe`, `librewolf.exe`, `floorp.exe`, `palemoon.exe`, `thorium.exe` and `DuckDuckGo.exe`, and Browser SHALL be Blocked by default. It SHALL create the rules one time per install, on a new and on an existing database. On an existing database with these rules from a version before this change, the migration of `app-categories` SHALL move them.

#### Scenario: New install
- **WHEN** the service starts for the first time with a new database and the child starts Firefox
- **THEN** the rule for `firefox.exe` exists in Browser with `inherit`, Browser is Blocked, and Firefox is closed

#### Scenario: Deleted default stays deleted
- **WHEN** the parent deletes the default rule for `opera.exe` and the service restarts
- **THEN** the rule for `opera.exe` does not exist

#### Scenario: Tor Browser
- **WHEN** the child starts `Tor Browser\Browser\firefox.exe` from the Desktop
- **THEN** the exe is a Blocked Program

#### Scenario: Browsers allowed by the parent
- **WHEN** the parent sets Browser to Allowed and the child starts Firefox
- **THEN** Firefox runs and its time counts in Browser

### Requirement: Existing rule of a default browser
If the one-time creation of the default browser rules finds a rule with the same match type and pattern, the system SHALL keep that rule with its category and its App Limit, and SHALL set its Rule Exception to `block` if the rule is not in Browser. It SHALL NOT add a second rule.

#### Scenario: Parent mapped Chrome to Video
- **WHEN** an install of a version before `add-blocked-programs` has a rule that maps `chrome.exe` to Video and gets this version
- **THEN** the rule for `chrome.exe` has the category Video and the Rule Exception `block`

### Requirement: Parent manages blocks through the admin API
The admin API SHALL let a signed-in admin read and set the Rule Exception of each App Rule and the Category Mode of each App Category, read the Effective Block of each rule, read the blocked starts of a day, and read and set the Telegram notice setting. It SHALL mark each file rule of a default browser. After each change of a Rule Exception or of a Category Mode, the system SHALL close each new Blocked Start, and SHALL suspend each running process of a new Blocked Program as the requirement "Suspend a Blocked Program that already runs" states. A request without a valid Admin Session SHALL be refused.

#### Scenario: Block a new program
- **WHEN** the parent adds a file rule for `game2.exe` with `block` and the child then starts `game2.exe`
- **THEN** the system closes the process

#### Scenario: Default browser marked
- **WHEN** the parent opens the App Rules and the rules for `chrome.exe` and `Minecraft.exe` exist
- **THEN** the rule for `chrome.exe` is marked as a default browser
- **AND** the rule for `Minecraft.exe` is not marked

#### Scenario: Not signed in
- **WHEN** a request without a valid Admin Session sets Browser to Allowed
- **THEN** the system refuses the request and Browser stays Blocked

## ADDED Requirements

### Requirement: A change of a Category Mode acts as a change of a block
A change of a Category Mode SHALL take effect like a change of the block of each rule that it changes. After a change to Blocked, the system SHALL close a new start of an exe of that category as a Blocked Start, SHALL suspend each running process of it within 70 seconds, and SHALL NOT close a process that started before the change.

#### Scenario: Games blocked while a game runs
- **WHEN** Roblox runs, its rule is in Games with `inherit`, and the parent sets Games to Blocked
- **THEN** each Roblox process of the child is suspended within 70 seconds and still exists
- **AND** a new start of Roblox after the change is closed at its start

### Requirement: Resume after a change to Allowed
After a change of a Category Mode to Allowed, the system SHALL resume within 60 seconds each process that it suspended only because of that block, if its exe has time left under its limit.

#### Scenario: Games allowed again
- **WHEN** a Roblox process is suspended because Games is Blocked, the parent sets Games to Allowed, and Games has time left
- **THEN** the system resumes Roblox within 60 seconds

#### Scenario: Games allowed again without time
- **WHEN** a Roblox process is suspended because Games is Blocked, the parent sets Games to Allowed, and Games has no time left today
- **THEN** Roblox stays suspended because of the limit
