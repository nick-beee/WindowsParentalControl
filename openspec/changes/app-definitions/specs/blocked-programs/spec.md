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
