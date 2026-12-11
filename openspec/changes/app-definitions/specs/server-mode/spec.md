## ADDED Requirements

### Requirement: Apps in a Policy Revision
The service SHALL apply the optional list `apps` of a Policy Revision in the same transaction as the rest of the policy: each App with its key, App Label, category, App Limit, Rule Exception and rules. If the list is there, it SHALL replace the stored Apps and rules, and the service SHALL ignore the list `appRules` of that revision. An App with the same key as a stored App SHALL keep the local id of that App.

#### Scenario: App with two rules from the server
- **WHEN** revision 20 has the App "Foo Racing" in Games with the App Limit 60 and the rules `FooLauncher.exe` and `C:\Games\Foo\`, and applies
- **THEN** the PC has one App "Foo Racing" with two rules, and both exes stop at 60 minutes of Games usage

### Requirement: A revision without Apps
If a revision has no list `apps` (a server before this change), the service SHALL apply the list `appRules` and SHALL make an App for each rule, as the migration of `app-definitions` states. A stored App with exactly the same rules SHALL keep its App Label.

#### Scenario: Older server
- **WHEN** the PC applies a revision without `apps` with the rule `RobloxPlayerBeta.exe` in Games, and the PC has the App "Roblox" with only that rule
- **THEN** the App "Roblox" stays, with the category of the revision

### Requirement: Refuse a revision with invalid Apps
The service SHALL refuse the whole revision, keep the applied policy and write an event if an App has no rule, an invalid App Label, a key two times, or a rule that `app-categories` refuses, or if two Apps have the same rule.

#### Scenario: Same rule in two Apps
- **WHEN** a valid signed revision has the file rule `RobloxPlayerBeta.exe` in two Apps
- **THEN** the PC refuses the revision and keeps the applied policy

### Requirement: Pairing sends the Apps
At a Pairing the service SHALL send its Apps with their rules in the list `apps`, and the list `appRules` with one rule for each match. A server before this change uses `appRules` only.

#### Scenario: Pairing with a server of this version
- **WHEN** a PC with the App "Foo Racing" of two rules pairs with a server of this version
- **THEN** revision 1 for that PC has the App "Foo Racing" with two rules
