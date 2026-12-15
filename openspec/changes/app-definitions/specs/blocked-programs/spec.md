## MODIFIED Requirements

### Requirement: Block on an App Rule
An exe SHALL be a Blocked Program when the App Rule that the rule precedence selects for it has the Effective Block: the Rule Exception of its App is `block`, or that Rule Exception is `inherit` and the Category Mode of the category of its App is Blocked. An exe that no rule matches is in Unknown, and Unknown is never Blocked, so a Category Mode never blocks it. The App SHALL keep its category and its App Limit. They SHALL have no effect while the Effective Block is on, and they SHALL apply again when it ends.

#### Scenario: Blocked file rule
- **WHEN** the App of the file rule for `chrome.exe` has the Rule Exception `block` and the child runs `C:\Program Files\Google\Chrome\Application\chrome.exe`
- **THEN** the exe is a Blocked Program

#### Scenario: Rule in a Blocked category
- **WHEN** the App of the file rule for `chrome.exe` is in Browser with `inherit`, Browser is Blocked, and the child runs Chrome
- **THEN** the exe is a Blocked Program

#### Scenario: Allowed rule in a Blocked category
- **WHEN** Browser is Blocked and the App of the file rule for `firefox.exe` is in Browser with `allow`
- **THEN** `firefox.exe` is not a Blocked Program and its time counts in Browser

#### Scenario: No App Limit warning for a blocked program
- **WHEN** the App of the rule for `chrome.exe` has the Effective Block and an App Limit, a suspended Chrome process is in the session of the child, and the App Limit has 5 minutes left
- **THEN** the child gets no warning that Chrome ends

#### Scenario: Block removed
- **WHEN** the parent changes the Rule Exception of the App of the rule for `chrome.exe`, which has the category Video and Video is Allowed, from `block` to `inherit`
- **THEN** `chrome.exe` is not a Blocked Program
- **AND** its time counts in Video

### Requirement: Parent manages blocks through the admin API
The admin API SHALL let a signed-in admin read and set the Rule Exception of each App and the Category Mode of each App Category, read the Effective Block of each App, read the blocked starts of a day, and read and set the Telegram notice setting. It SHALL mark each App with a file rule of a default browser. After each change of a Rule Exception, of the rules of an App or of a Category Mode, the system SHALL close each new Blocked Start, and SHALL suspend each running process of a new Blocked Program as the requirement "Suspend a Blocked Program that already runs" states. A request without a valid Admin Session SHALL be refused.

#### Scenario: Block a new program
- **WHEN** the parent adds an App with the file rule `game2.exe` and "Immer sperren", and the child then starts `game2.exe`
- **THEN** the system closes the process

#### Scenario: Default browser marked
- **WHEN** the parent opens the page "Programme" and the Apps of the rules `chrome.exe` and `Minecraft.exe` exist
- **THEN** the App of `chrome.exe` is marked as a default browser
- **AND** the App of `Minecraft.exe` is not marked

#### Scenario: Not signed in
- **WHEN** a request without a valid Admin Session sets Browser to Allowed
- **THEN** the system refuses the request and Browser stays Blocked

#### Scenario: Rule added to a blocked App
- **WHEN** the App "Foo Racing" has "Immer sperren", Foo.exe runs below `C:\Games\Foo2\`, and the parent adds the folder rule `C:\Games\Foo2\` to the App
- **THEN** the running Foo.exe is suspended within 70 seconds and is not closed

### Requirement: The block follows the rule precedence
The system SHALL decide the block of an exe from the App of the one App Rule that the rule precedence of `app-categories` selects for that exe. A file rule of an App without the Effective Block SHALL thus allow an exe below a blocked folder, and a rule of an App with `allow` SHALL allow an exe below a folder of a Blocked category.

#### Scenario: Exception in a blocked folder
- **WHEN** the App of a folder rule for `C:\Tools\` has `block`, the App of a file rule `calc2.exe` is in Study with `inherit`, Study is Allowed, and the child runs `C:\Tools\calc2.exe`
- **THEN** the exe is not a Blocked Program and counts in Study

#### Scenario: Longest folder decides
- **WHEN** the App of a rule for `C:\Apps\` has `block` and the App of a rule for `C:\Apps\School\` is in Study with `inherit` and Study is Allowed
- **THEN** `C:\Apps\School\x.exe` is not a Blocked Program
- **AND** `C:\Apps\Other\y.exe` is a Blocked Program

#### Scenario: Blocked file rule for a Store exe
- **WHEN** the App of a file rule for `Notepad.exe` has `block`, the default Package Rule maps `Microsoft.WindowsNotepad_8wekyb3d8bbwe` to System, and the child starts the Store Notepad below `C:\Program Files\WindowsApps\`
- **THEN** the exe is a Blocked Program, and the system closes it as a Blocked Start

#### Scenario: Allowed game below a folder of a Blocked category
- **WHEN** Games is Blocked, the default App "Steam-Spiele" with the folder rule `C:\Program Files (x86)\Steam\steamapps\common\` has `inherit`, and the App "Beach Buggy Racing 2" with the folder rule `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\` in Games has `allow`
- **THEN** `Game_x64.exe` below the Beach Buggy Racing 2 folder is not a Blocked Program
- **AND** each other game below `steamapps\common` is a Blocked Program
