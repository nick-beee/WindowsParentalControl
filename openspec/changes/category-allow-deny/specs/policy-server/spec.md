## ADDED Requirements

### Requirement: Category Modes and Rule Exceptions on the server
The server SHALL store a Category Mode for each App Category, for all devices, and a Rule Exception for each App Rule. Its routes for the categories and the rules SHALL accept and return the mode and the exception with the same request and response shapes as the PC. A change of a mode SHALL make a new revision for each paired device.

#### Scenario: Same request on both hosts
- **WHEN** the web admin sets Games to Blocked on the server and on a PC in Local Mode
- **THEN** both hosts accept the same request body and give the same response shape

### Requirement: The server checks modes and exceptions as the PC
The server SHALL refuse with status 400 a Blocked mode for System or Unknown and each Rule Exception that `blocked-programs` "Refuse a block that cannot apply" refuses, and SHALL store nothing for it.

#### Scenario: Unknown Blocked on the server
- **WHEN** the parent sets Unknown to Blocked on the server
- **THEN** the server answers 400 and stores nothing

### Requirement: The Legacy Shape for a device without category_modes
For a device that does not report the Policy Feature `category_modes`, the server SHALL write each revision in the Legacy Shape: each App Rule of Browser in Unknown, `isBlocked` as "The block field of a revision" states, no field `mode`, no field `exception`, no category Browser in the App Categories, and no Category Break Rule of Browser. For a device with the feature, the server SHALL write the revision with the modes, the exceptions and Browser.

#### Scenario: Default browsers to an older PC
- **WHEN** Browser is Blocked with the 15 default browser rules in Browser with `inherit`, and a device without `category_modes` polls
- **THEN** its revision has the 15 rules in Unknown with `isBlocked` true, and no category Browser
- **AND** the device applies the revision

#### Scenario: Blocked Games to an older PC
- **WHEN** Games is Blocked, the rule for `RobloxPlayerBeta.exe` has `inherit`, the rule for `Minecraft.Windows.exe` has `allow`, and a device without `category_modes` polls
- **THEN** its revision has the Roblox rule with `isBlocked` true and the Minecraft rule with `isBlocked` false

### Requirement: The block field of a revision
In each shape, the field `isBlocked` of an App Rule SHALL be the Effective Block of the rule, except for a folder rule for the Windows folder or the install folder or a folder below them. For such a rule it SHALL be false. The programs below these folders are never blocked, so the enforcement does not change.

#### Scenario: Game folder below the Windows folder in a Blocked category
- **WHEN** Games is Blocked and a folder rule maps `C:\Windows\Games\` to Games with `inherit`, and a device without `category_modes` polls
- **THEN** its revision has that rule with `isBlocked` false, the Legacy Shape stays exact, and the device applies the revision

### Requirement: The shape follows the features of the last poll
If a poll reports features for which the newest revision of the device has the wrong shape, the server SHALL make a new revision in the correct shape. At a Pairing, the server SHALL take a first policy with the field `mode` as the report of `category_modes`.

#### Scenario: PC updated
- **WHEN** a device without `category_modes` has its newest revision in the Legacy Shape, and after its update polls with `category_modes`
- **THEN** the server makes a new revision with the modes, the exceptions and Browser, without a change of the parent

### Requirement: An exact Legacy Shape
The Legacy Shape of a policy SHALL be exact only if each App Rule of Browser has the Effective Block, no Package Rule has the Effective Block, no file rule for `msedgewebview2.exe` or for an exe name of Parental Control has the Effective Block, and no Category Break Rule of Browser is on. Then a PC before this change enforces the same blocks and limits as a PC of this version.

#### Scenario: Browser rule allowed
- **WHEN** Browser is Blocked and the rule `firefox.exe` in Browser has `allow`
- **THEN** the Legacy Shape of the policy is not exact

#### Scenario: Renamed game in a Blocked category
- **WHEN** Games is Blocked and the file rule `msedgewebview2.exe` is in Games with `inherit`
- **THEN** the Legacy Shape of the policy is not exact, because an older PC refuses a block on this file name

#### Scenario: Blocked Store game
- **WHEN** Games is Blocked and a Package Rule puts `Microsoft.MinecraftUWP_8wekyb3d8bbwe` into Games with `inherit`
- **THEN** the Legacy Shape of the policy is not exact

### Requirement: Refuse a change that an older device cannot enforce
The server SHALL refuse a change of a Category Mode, an App Rule (also its delete) or a Category Break Rule with status 409 if, after the change, the Legacy Shape for a paired, not removed device without `category_modes` is not exact. A change for one device SHALL check only that device. The server SHALL store nothing. The answer SHALL have the German text "Diese Einstellung kennen diese PCs noch nicht: {Namen}. Aktualisiere zuerst Parental Control auf diesen PCs."

#### Scenario: Browsers allowed with an older PC
- **WHEN** the device "Alter-PC" does not report `category_modes` and the parent sets Browser to Allowed
- **THEN** the server answers 409 with the German text that names "Alter-PC" and Browser stays Blocked

#### Scenario: All PCs updated
- **WHEN** each paired device reports `category_modes` and the parent sets Browser to Allowed
- **THEN** the server stores the change and makes a new revision for each device

#### Scenario: Exact change with an older PC
- **WHEN** the device "Alter-PC" does not report `category_modes` and the parent sets Games to Blocked, and Games has no Package Rule
- **THEN** the server stores the change and the revision of "Alter-PC" has each Games rule with `inherit` as `isBlocked` true

### Requirement: The guard key category_modes
If the Legacy Shape for a device without `category_modes` is not exact (after a downgrade of the PC, or a race between a poll and a change), the server SHALL write the revision of that device with the modes, the exceptions and Browser, and SHALL add `category_modes` to its settings key `policy_requires`. A PC of a version before this change then refuses the whole revision and keeps its last policy. The device list SHALL show that this device does not know the Category Modes.

#### Scenario: PC downgraded
- **WHEN** Browser is Allowed and a device that reported `category_modes` polls again without it
- **THEN** its next revision has `policy_requires` with `category_modes`
- **AND** the device list shows that this PC does not know the Category Modes

### Requirement: The server reports the feature category_modes
The server SHALL name the feature `category_modes` in its features, in the same places as the feature `category_breaks`.

#### Scenario: Poll answer
- **WHEN** a PC polls a server with this version
- **THEN** the features of the answer include `category_modes`

### Requirement: Migration of the rules on the server
On the first start with this version, the server SHALL migrate its stored App Rules as the PC does (`app-categories` "Migration of the block switch and the default browser rules"), in the same schema step that adds the modes and the exceptions, and SHALL create the category Browser with the mode Blocked and no limit.

#### Scenario: Server update
- **WHEN** the server has the 15 default browser rules in Unknown with the block on and no App Limit, and starts with this version
- **THEN** the 15 rules are in Browser with `inherit`, and Browser is Blocked

### Requirement: Migration of a first policy at a Pairing
A first policy of a Pairing without the field `exception` SHALL go through the migration of "Migration of the rules on the server" before the server stores its rules. If Browser is Allowed on the server at that Pairing, the blocked browser rules SHALL stay in Unknown with `block`, so that the Pairing ends no block.

#### Scenario: Pairing of an older PC
- **WHEN** a PC of a version before this change pairs with the default rule `chrome.exe` in Unknown with the block on
- **THEN** the server stores the rule `chrome.exe` for that PC in Browser with `inherit`
- **AND** the first revision for that PC, in the Legacy Shape, has the rule in Unknown with `isBlocked` true

#### Scenario: Pairing of an older PC while the browsers are allowed
- **WHEN** Browser is Allowed on the server and a PC of a version before this change pairs with the default rule `chrome.exe` in Unknown with the block on
- **THEN** the server stores the rule in Unknown with `block`, and Chrome stays a Blocked Program on that PC
