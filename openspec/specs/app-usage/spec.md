# app-usage Specification

## Purpose
The App Usage and the App Activity of a Restricted User: which app the Session Probe counted, for how long, and how the admin pages and the Telegram `/status` of the PC name that app.

## Requirements

### Requirement: An App Usage row is one exe name and one App Name
The service SHALL record the App Usage of each day and the App Activity of each hour for each Restricted User, for each pair of exe file name and App Name. Two exes with the same file name and different App Names SHALL get separate rows. Each row SHALL keep the last full exe path and the last window title that the service saw for it. The time of a row SHALL come from the same Session Probe samples as the Category Usage, never from data of the Session Agent.

#### Scenario: Two games with the same exe name
- **WHEN** the child plays a game at `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe` for 20 minutes and a game at `C:\Program Files\Epic Games\OtherGame\Game_x64.exe` for 10 minutes on one day
- **THEN** the App Usage of that day has a row `Game_x64.exe` "Beach Buggy Racing 2" with 20 minutes and a row `Game_x64.exe` "OtherGame" with 10 minutes

#### Scenario: Old rows after the update
- **WHEN** the service starts with the new version and the database has App Usage rows of the last 30 days without an App Name
- **THEN** the web admin still shows these rows with their exe names and minutes

### Requirement: The App Name comes from the exe path
The service SHALL find the App Name of a counted exe from its full path, in this order:
1. For an exe below the WindowsApps folder: the display name from its package manifest.
2. For an exe below a game library folder (a `steamapps\common` folder of Steam, `Epic Games`, `Riot Games`, or `XboxGames` at the root of a drive): the name of the first folder below the library folder.
3. The ProductName from the version information of the exe, then its FileDescription.
4. Else no App Name.

#### Scenario: Steam game with a generic exe name
- **WHEN** the Session Probe counts `C:\Program Files (x86)\Steam\steamapps\common\Beach Buggy Racing 2\Game_x64.exe`
- **THEN** the App Name is "Beach Buggy Racing 2"

#### Scenario: Store app
- **WHEN** the Session Probe counts an exe of the package `Microsoft.MinecraftUWP_8wekyb3d8bbwe` below WindowsApps
- **THEN** the App Name is the display name from the manifest of that package, for example "Minecraft"

#### Scenario: Exe with version information
- **WHEN** the Session Probe counts `C:\Games\Foo\Game_x64.exe` and its ProductName is "Foo Racing"
- **THEN** the App Name is "Foo Racing"

#### Scenario: Exe without a name
- **WHEN** the Session Probe counts an exe outside the WindowsApps folder and the game library folders, with no ProductName and no FileDescription
- **THEN** the row has no App Name and the admin pages show the exe file name

### Requirement: The App Name lookup is safe
The service SHALL skip a candidate App Name that is empty, only white space, or the same as the exe file name without `.exe`, and go on with the next source. It SHALL remove control characters, trim the value and cut it to 128 characters. It SHALL not read the exe file again for each sample of the same unchanged exe. A failed read of the package manifest or the version information SHALL only skip that source.

#### Scenario: Generic ProductName
- **WHEN** the ProductName of `C:\Games\Foo\Game_x64.exe` is "Game_x64" and its FileDescription is "Foo Racing"
- **THEN** the App Name is "Foo Racing"

#### Scenario: Exe that cannot be read
- **WHEN** the service cannot read the version information of a counted exe
- **THEN** the row has no App Name, the time counts as before, and no limit, lock or Storage Lockdown starts because of it

### Requirement: The App Name is cosmetic
The App Name SHALL change no App Category, App Rule, limit, Break, Category Break, Blocked Program decision or lock. The service SHALL never send the App Name to an LLM except as a data value inside a strict JSON schema.

#### Scenario: A false ProductName
- **WHEN** the child runs an exe from the Downloads folder whose ProductName is "Mathe Übungen"
- **THEN** the exe gets the App Category of its path and file name, as without an App Name
- **AND** the admin pages show "Mathe Übungen" together with the exe file name and the path, so the parent can see the real exe

### Requirement: The admin pages show the App Name with the exe name
The App Usage table, the top-apps bar and the usage summary of the web admin, on the PC and on the Policy Server, and the App Usage table of the Admin app SHALL show the App Name of a row first and the exe file name next to it. A row without an App Name SHALL show the exe file name only. The web admin SHALL show the last exe path of a row as a tooltip. They SHALL show the App Name, the exe name and the path only as text, never as HTML.

#### Scenario: Generic exe on the Policy Server
- **WHEN** a PC in Server Mode uploads 76 minutes of `Game_x64.exe` with the App Name "Beach Buggy Racing 2"
- **THEN** the App Usage table of that device on the Policy Server shows "Beach Buggy Racing 2" with `Game_x64.exe` and 76 minutes

#### Scenario: App Name with markup
- **WHEN** an App Name is `<img src=x onerror=alert(1)>`
- **THEN** the web admin shows the text as text and runs no script

### Requirement: The Telegram status names the active app
The Telegram `/status` of the PC SHALL name the active program of a Restricted User with its App Name and its exe file name, or with the exe file name only when it has no App Name. It SHALL escape both for the Telegram message format.

#### Scenario: Active game
- **WHEN** the child plays `Game_x64.exe` with the App Name "Beach Buggy Racing 2" and the parent sends `/status` to the bot of the PC
- **THEN** the answer names "Beach Buggy Racing 2" and `Game_x64.exe` as the active program

#### Scenario: Markdown in an App Name
- **WHEN** the App Name of the active program contains `*` and `_`
- **THEN** the message shows these characters as text and its format stays intact
