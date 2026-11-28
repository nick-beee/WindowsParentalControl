# Proposal

## Why

GitHub issue #75: on Windows 11, the inbox apps Notepad, Windows Terminal and the Widgets board are Store packages below `C:\Program Files\WindowsApps\`. No App Rule matches them, so they count in Unknown and use the Unknown limit. On Windows 10, Notepad and the console are below `C:\Windows` and count as System. The child's PC runs Windows 11, so this change must come before the beta release.

A folder rule for all of `WindowsApps` is not possible, because Store games (Minecraft, Roblox) install there too. A rule on a bare file name such as `Notepad.exe` is not possible either, because the child can copy any exe with that name to a folder that it can write.

## What Changes

- A third match type of an App Rule: the Package Rule. It matches a Store package by its Package Family Name (`<Name>_<PublisherId>`, for example `Microsoft.WindowsNotepad_8wekyb3d8bbwe`). The name does not change with the version of the package.
- The resolver gets the Package Family Name from the exe path only if the path is below the real `%ProgramFiles%\WindowsApps\` folder. It reads it from the name of the package folder (`<Name>_<Version>_<Arch>_<ResourceId>__<PublisherId>`). Pure code in `ParentalControl.Domain`, with xUnit tests.
- The rule precedence becomes: a file rule, then a Package Rule, then the longest folder rule. A blocked file rule thus still blocks a Store exe.
- A Package Rule never has a block. It can have an App Limit, except in System.
- New default Package Rules, one time per install, on a new and on an existing database. A default rule that the parent deletes stays deleted.
  - System: Notepad, Windows Terminal, the Widgets board (`MicrosoftWindows.Client.WebExperience`), Calculator, Snipping Tool, Clock.
  - Creative: Paint.
- The database table `app_rules` accepts the new match type `package`. SQLite cannot change a `CHECK` constraint, so the service rebuilds the table one time and keeps each row and each id.
- The admin API accepts `matchType: "package"` and validates the Package Family Name. The web admin shows Package Rules with a German label ("Store-App"), lets the parent add, change and delete them, and shows no block switch for them.
- New terms in `GLOSSARY.md`: Package Rule and Package Family Name. The entry App Rule changes.

Decided by the orchestrator under the user's delegation (2026-11-28).

Approved by the orchestrator under the user's delegation (2026-11-28): the precedence file, then package, then folder; Paint in Creative; the Widgets board and a console game inside Windows Terminal as accepted risks; the forged Microsoft identity as an accepted risk (design D3).

## Out of scope

- A `WindowsApps` folder on another volume (for example `D:\WindowsApps`), and a package root that an administrator moved in the registry. An exe there matches no Package Rule and counts by the other rules.
- Microsoft Store, Xbox, Photos, Media Player, Clipchamp, Camera and each game. They get no default rule and stay in Unknown until the parent adds a rule.
- A block on a Package Rule. A parent blocks a Store exe with a file rule.
- The App Usage table of the web admin. It shows the category of a file rule only, as before (it has the process name, not the path).
- An App Rule by hash or by signature (stage 4).
- The version bump of the beta release (another change).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `app-categories`: "App Rules map an exe to a category" adds the Package Rule. "Rule precedence" puts the Package Rule between the file rule and the folder rule. "Parent edits categories and rules in the web admin" covers the Package Rule. New requirements: "Package Family Name only from the WindowsApps folder" (the path test), "Default Package Rules" (the list and its one-time seed) and "Validate a Package Rule".
- `blocked-programs`: "Refuse a block that cannot apply" refuses a block on a Package Rule. "The block follows the rule precedence" adds a scenario: a blocked file rule still blocks a Store exe. In "Programs that are never blocked", the scenario "Windows program" uses `cmd.exe`, and a new scenario covers the Notepad stub of Windows 11.
- `category-limits`: in "Count Category Usage from the Foreground Window", the scenario "Store app" (Calculator) expects System with the default rule. A new scenario "Store app without a rule" keeps Unknown.

## Impact

- Code: `src/ParentalControl.Domain/Categories/` (`AppRule.cs`, `CategoryResolver.cs`, `CategoryDefaults.cs`, a new `StorePackage.cs`), `src/ParentalControl.Core/Data/` (`AppRuleRepository.cs`, `CategoryRepository.cs`, `CategoryConfigCache.cs`, `DatabaseManager.cs`), `src/ParentalControl.Service/Web/WebServerHost.cs`.
- Web admin: `web/admin/src/api/types.ts`, `web/admin/src/views/CategoriesPanel.tsx`, `web/admin/src/i18n/de.ts`, tests and fixtures.
- Database: a rebuild of `app_rules` (new `CHECK` value `package`), a new setting key `package_defaults_seeded`. No new column.
- Tests: `tests/ParentalControl.Domain.Tests` (xUnit, on the Mac), `tests/ParentalControl.Tests` (the migration and the seed, on Windows), Vitest in `web/admin`.
- Docs: `GLOSSARY.md`.
- No new WinAPI call. No installer change.
