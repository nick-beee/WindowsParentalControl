## MODIFIED Requirements

### Requirement: The first policy comes from the PC
At a Pairing the PC SHALL send its current policy. The server SHALL keep the Apps of that PC, with their rules, as Apps for that PC only; a first policy without `apps` SHALL give one App for each App Rule. If the server has no App Categories yet, it SHALL take the App Categories and the settings of the PC; otherwise it SHALL keep its own. The per-user policy SHALL be per PC and per Windows user.

#### Scenario: First PC
- **WHEN** the first PC pairs with limits, breaks and Apps
- **THEN** the first Policy Revision for that PC contains the same policy, and the enforcement on the PC does not change

#### Scenario: PC before this change
- **WHEN** a PC before this change pairs with 40 App Rules
- **THEN** the server has 40 Apps for that PC, each with one rule

## ADDED Requirements

### Requirement: Apps on the server
The server SHALL store Apps with their App Label, category, App Limit, Rule Exception, rules and device scope: for all devices or for one device. All rules of an App SHALL have the device scope of the App. A match SHALL belong to one App within a device scope. A change of an App SHALL make a new revision for each device that the App applies to.

#### Scenario: App for one PC
- **WHEN** the parent adds the App "Foo Racing" for the device "Kinder-PC" only
- **THEN** only "Kinder-PC" gets a new revision, and its revision has the App

### Requirement: A device App replaces the same match of a global App
In the revision of a device, a rule of an App for that device SHALL replace the rule with the same match of an App for all devices. A global App with no rule left for that device SHALL NOT be in its revision. A revision SHALL never have one match in two Apps.

#### Scenario: PC rule after a Pairing
- **WHEN** the global App "Roblox" has the rule `RobloxPlayerBeta.exe` in Games, and the App "Roblox" of the device "Kinder-PC" has the same rule in Video
- **THEN** the revision of "Kinder-PC" has the rule only in its own App, in Video, and no global App "Roblox"

### Requirement: The revision carries the Apps and their rules
Each revision SHALL contain the list `apps` with the Apps of the device, each with a key that stays the same for the App, and the list `appRules` with one rule for each rule of these Apps, with the category, the App Limit and the Rule Exception of its App. For a device without `category_modes`, `appRules` SHALL be in the Legacy Shape of `category-allow-deny`. The Apps SHALL add no guard key.

#### Scenario: Revision for an older PC
- **WHEN** the App "Foo Racing" in Games has the App Limit 60 and two rules, and a PC before this change polls
- **THEN** its revision has two rules in Games with the App Limit 60, and the PC applies it

### Requirement: Migration of the rules to Apps on the server
On the first start with this version, the server SHALL make one App for each stored App Rule, with the device scope of the rule, in one schema step. The App Label SHALL be the fixed label of a default rule, else a name from the pattern.

#### Scenario: Server update
- **WHEN** the server has 30 App Rules for all devices and 5 for one device, and starts with this version
- **THEN** it has 30 Apps for all devices and 5 Apps for that device, each with one rule

### Requirement: Seen programs on the server
For the dialog "App hinzufügen", the server SHALL list the seen programs of the selected device from the App Usage that the device uploaded in the last 30 days. A row without an exe path SHALL propose a file rule.

#### Scenario: Seen programs of a device
- **WHEN** the device "Kinder-PC" uploaded `Game_x64.exe` "Beach Buggy Racing 2" with its exe path yesterday
- **THEN** the dialog on the server lists it and proposes the folder rule of its game folder
