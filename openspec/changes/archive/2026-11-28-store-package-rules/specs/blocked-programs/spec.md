# Spec Delta

## MODIFIED Requirements

### Requirement: The block follows the rule precedence
The system SHALL decide the block of an exe from the one App Rule that the rule precedence of `app-categories` selects for that exe. A file rule without the block SHALL thus allow an exe below a blocked folder.

#### Scenario: Exception in a blocked folder
- **WHEN** a folder rule blocks `C:\Tools\`, a file rule maps `calc2.exe` to Study without the block, and the child runs `C:\Tools\calc2.exe`
- **THEN** the exe is not a Blocked Program and counts in Study

#### Scenario: Longest folder decides
- **WHEN** a rule blocks `C:\Apps\` and a rule maps `C:\Apps\School\` to Study without the block
- **THEN** `C:\Apps\School\x.exe` is not a Blocked Program
- **AND** `C:\Apps\Other\y.exe` is a Blocked Program

#### Scenario: Blocked file rule for a Store exe
- **WHEN** a file rule for `Notepad.exe` has the block on, the default Package Rule maps `Microsoft.WindowsNotepad_8wekyb3d8bbwe` to System, and the child starts the Store Notepad below `C:\Program Files\WindowsApps\`
- **THEN** the exe is a Blocked Program, and the system closes it as a Blocked Start

### Requirement: Programs that are never blocked
The system SHALL never close or suspend because of a block, also if a rule matches: an exe below the Windows folder or the Parental Control install folder, the Trusted WebView2 Runtime (`msedgewebview2.exe` below `Microsoft\EdgeWebView\Application\` in a Program Files folder), a process outside the sessions of Restricted Users, or a process whose exe path it cannot read. Each other `msedgewebview2.exe` SHALL be an ordinary exe for a block.

#### Scenario: WebView2 host
- **WHEN** a folder rule blocks `C:\Program Files (x86)\Microsoft\` and a Study app starts `msedgewebview2.exe` below that folder
- **THEN** `msedgewebview2.exe` keeps running

#### Scenario: Game renamed as WebView2 in a blocked folder
- **WHEN** a folder rule blocks `C:\Users\Kid\Downloads\` and the child starts a game that it copied as `C:\Users\Kid\Downloads\wv\msedgewebview2.exe`
- **THEN** the system closes the process within 5 seconds after its start

#### Scenario: Windows program
- **WHEN** a file rule for `cmd.exe` has the block on and the child runs `C:\Windows\System32\cmd.exe`
- **THEN** the command prompt keeps running

#### Scenario: Notepad stub on Windows 11
- **WHEN** a file rule for `notepad.exe` has the block on and the child runs `C:\Windows\System32\notepad.exe` on Windows 11
- **THEN** the system does not close or suspend the stub below `C:\Windows`
- **AND** the Store Notepad that the stub starts below `C:\Program Files\WindowsApps\` is a Blocked Program, as the requirement "The block follows the rule precedence" states

#### Scenario: Parent session
- **WHEN** an Administrator starts `chrome.exe` in another session while `chrome.exe` is blocked
- **THEN** the Chrome of the Administrator keeps running

### Requirement: Refuse a block that cannot apply
The system SHALL refuse a block on a rule for the System category, on a folder rule for the Windows folder or the install folder or a folder below them, on a file rule for `msedgewebview2.exe` or for an exe file name of Parental Control, and on each Package Rule. It SHALL keep the rule as it was.

#### Scenario: Block on System
- **WHEN** the parent turns on the block of a rule with the category System
- **THEN** the system refuses the change and the rule has no block

#### Scenario: Block on WebView2
- **WHEN** the parent adds a blocked file rule for `msedgewebview2.exe`
- **THEN** the system refuses the rule

#### Scenario: Block on a Package Rule
- **WHEN** the parent adds a Package Rule for `Microsoft.MinecraftUWP_8wekyb3d8bbwe` with the category Games and the block on
- **THEN** the system refuses the rule
