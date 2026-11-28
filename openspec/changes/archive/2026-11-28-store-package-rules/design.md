# Design

## Context

See `proposal.md` (Why) and issue #75. The current state:

- `RuleMatchType` has two values, `File` and `Folder`. No code has a `switch` over it. Each site is an `if`/`else` or a ternary, and the `else` branch is `Folder` or `File`. A new value thus goes to the wrong branch without an error. These are the sites:
  - `AppRule.NormalizePattern`, `AppRule.Validate` (and its error text) and `AppRule.DisplayName`
  - the `CategoryResolver` constructor (`File` or else folder) and `CategoryResolver.Resolve`
  - `AppRuleRepository.ToDb` (`File` or else `"folder"`) and `AppRuleRepository.FromDb`
  - `CategoryRepository.SeedIfNeeded` (`AppRuleRepository.ToDb`)
  - `WebServerHost`: the GET `/api/admin/app-rules` mapping (`File` or else `"folder"`), `ReadRuleAsync` (the parse and the error text), and the App Usage list (`fileRuleCategory`, file rules only, no change)
  - `CategoryDefaults.IsBlockedBrowser` (file rules only, no change)
  - `web/admin`: `RuleMatchType` in `src/api/types.ts`, the label in `RuleRow` and the select in `NewRuleForm` (`src/views/CategoriesPanel.tsx`), and the test fixtures
- `CategoryResolver` takes only the rules. A file rule wins over a folder rule, and the longest folder wins.
- The table `app_rules` has `match_type TEXT NOT NULL CHECK (match_type IN ('file', 'folder'))` and `UNIQUE (match_type, pattern COLLATE NOCASE)`. SQLite cannot change a `CHECK` constraint of an existing table.
- The default App Rules come from `CategoryDefaults.Rules`. `CategoryRepository.SeedIfNeeded` writes them one time (setting key `categories_seeded`). `SeedBlockedBrowsersIfNeeded` adds the blocked browsers one time per install, also on an existing database (setting key `blocked_defaults_seeded`).
- `CategoryConfigCache.Fallback()` uses `CategoryDefaults.Rules` when the database cannot be read (archived `session-probe-and-agent-channel`, design D14), so System stays System.
- The suspension (`SuspensionPlanner`), the block (`BlockedStartDecider`), the limits (`CategoryLimitCalculator`) and the counting of the Session Probe (`CountedProcesses`) use only the `CategoryResolution` of the resolver: the category and the rule. None of them reads `MatchType`.

## Goals / Non-Goals

**Goals:**
- Notepad, Windows Terminal and the Widgets board on Windows 11 count as System, as Notepad and the console do on Windows 10.
- The trust of a Package Rule comes from the path that Windows reports and from the exact Package Family Name, never from data of the child.
- No new WinAPI call. Each new decision is pure code in `ParentalControl.Domain`, with xUnit tests on the Mac.

**Non-Goals:**
- No read of the package identity from the process (`GetPackageFamilyName`, `GetPackageFullName`). See D1.
- No change of the planner, the block decision or the counting. They get the new category through the resolver.
- No ADR. See D7.

## Decisions

### D1. A Package Rule matches the Package Family Name from the exe path

*Decided by the orchestrator under the user's delegation (2026-11-28).*

A new value `RuleMatchType.Package` (stored as `'package'`). The pattern is a Package Family Name, `<Name>_<PublisherId>`. The match does not depend on the version, the architecture or the resource ID of the package.

A new static class `StorePackage` in `src/ParentalControl.Domain/Categories/StorePackage.cs` has two functions:

- `TryGetFamilyName(string? exePath, string? windowsAppsFolder, out string familyName)`. It returns true only if all of these are true:
  - The path is below the WindowsApps folder (`WindowsPath.IsBelow`, with a trailing `\`). The function first makes both inputs canonical with `WindowsPath.Canonicalize`, so `..` parts, `/`, quotes and the `\\?\` prefix are removed.
  - The first segment below the folder is the package folder, and at least one more segment (the exe or a sub-folder) follows. An exe directly in `WindowsApps\` does not match.
  - The package folder name splits at `_` into exactly 5 parts: Name, Version, Arch, ResourceId and PublisherId. An empty ResourceId gives the double underscore (`_x64__8wekyb3d8bbwe`). A resource package has a ResourceId (`_neutral_split.scale-100_8wekyb3d8bbwe`), and a bundle folder has `~`.
  - Name: 3 to 50 characters of `A-Z a-z 0-9 . -`. Version: 4 numbers from 0 to 65535, separated by `.`. Arch: one of `x86`, `x64`, `arm`, `arm64`, `neutral` (letter case ignored). ResourceId: empty, or 1 to 30 characters of `A-Z a-z 0-9 . - ~`. PublisherId: 13 characters of `a-z 0-9` (letter case ignored).
  - The family name is `<Name>_<PublisherId>` with the PublisherId in lower case.
- `NormalizeFamilyName(string? value)`. It trims the value and returns `<Name>_<publisherid>` (PublisherId in lower case), or null if the value is not `<Name>_<PublisherId>` with the rules above. `AppRule.NormalizePattern` calls it for `Package`.

The folders `Deleted`, `DeletedAllUserPackages`, `MovedPackages` and `MutableBackup` of `WindowsApps` have no 5 parts, so they do not parse. An 8.3 short name (`C:\PROGRA~1\WINDOW~1\...`) and a UNC path (`\\localhost\C$\...`) are not below the canonical folder, so they do not match. The result is then Unknown (fail closed: Unknown has a limit).

Rejected:
- **A folder rule for all of `WindowsApps`.** Store games install there too (issue #75).
- **A file rule for `Notepad.exe` or `WindowsTerminal.exe`.** The child can copy a game with that name to any folder that it can write.
- **The package identity of the process (`GetPackageFamilyName` with a process handle).** It is a new WinAPI call on each sample, and the service would need a process handle for each entry. The path is already in each sample. The path gives the same answer for the inbox apps, because Windows starts a packaged exe only from its install folder.

### D2. The WindowsApps folder

The resolver gets the WindowsApps folder from `CategoryRepository.LocalWindowsAppsFolder()`: `Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)` (it calls `SHGetKnownFolderPath` with `FOLDERID_ProgramFiles`) plus `\WindowsApps`. This is the same call that `LocalDefaultRuleFolders` and `TrustedWebView2` use. The child cannot change this value for the service, which runs as SYSTEM.

`CategoryResolver` gets a new constructor parameter `string? windowsAppsFolder`. `CategoryConfigCache.Current` and `CategoryConfigCache.Fallback()` pass the local folder. Without a folder (null or not an absolute path), no Package Rule matches (fail closed). The xUnit tests pass `C:\Program Files\WindowsApps`.

No project sets a `PlatformTarget`, so the service runs as a 64-bit process on a 64-bit Windows, and `ProgramFiles` is `C:\Program Files`. In a 32-bit process the value would be `C:\Program Files (x86)`, and no Package Rule would match (fail closed). Task 4.2 records the folder on VM 103.

A `WindowsApps` folder on another volume and a moved package root (registry value `PackageRoot`) are out of scope (proposal).

### D3. The trust basis

The issue says that a child cannot write below `WindowsApps`; only TrustedInstaller can. That is true for a direct write. But the child can make the AppX deployment service write there, because a Store app or a Store game that the child installs lands in the same folder. So the folder alone is not the guarantee. The guarantee has two parts:

1. **The path.** Only the AppX deployment service creates a package folder below `%ProgramFiles%\WindowsApps\`. The child cannot copy an exe into an existing package folder, and it cannot make a folder with a name of its choice there.
2. **The exact Package Family Name.** The PublisherId is a hash of the publisher name in the signing certificate of the package. Windows installs a package only if its certificate is trusted. A Store game has the PublisherId of its publisher, so it cannot get `8wekyb3d8bbwe` (Microsoft Corporation) or `cw5n1h2txyewy` (Microsoft Windows).

So a Package Rule matches the full `<Name>_<PublisherId>`, never a name prefix and never a name without the PublisherId. A package that a developer registers from a folder (`Add-AppxPackage -Register`) runs from that folder, not from `WindowsApps`, so it does not match. To turn on the developer mode needs an administrator.

**A forged Microsoft identity.** The PublisherId is a hash of the publisher subject name only, not of the certificate. A self-signed certificate with the subject of Microsoft thus gives the same PublisherId `8wekyb3d8bbwe`. The forgery therefore needs one of these:

- A certificate that the machine trusts for a package. An import into the LocalMachine certificate store needs administrator rights.
- The Developer Mode, or a loose registration with `Add-AppxPackage -Register`. To turn on the Developer Mode needs administrator rights (`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock`, value `AllowDevelopmentWithoutDevLicense`). A loose registration runs from its own folder, not from `WindowsApps`, so it does not match anyway.

The child is a standard user. This is an accepted risk (approved by the orchestrator, 2026-11-28). Task 4.6 checks on VM 103 that `Kid` cannot turn on the Developer Mode.

### D4. Rule precedence: file, then package, then folder

The precedence is: a file rule, then a Package Rule, then the longest folder rule. `CategoryResolver` keeps a third collection, a dictionary of Package Rules by family name (`OrdinalIgnoreCase`, lowest id first, as for the file rules). `Resolve` tests the file rules first, then (if the path is canonical and below the WindowsApps folder) the Package Rules, then the folder rules.

Reasons:
- **A block lives only on a file rule or a folder rule.** A Package Rule never has a block (D6). If a Package Rule came before the file rule, the default System rule for Notepad would lift a blocked file rule for `Notepad.exe`. With this order, the parent's blocked file rule still blocks the Store Notepad (scenario "Blocked file rule for a Store exe").
- **The default file rule `Minecraft.Windows.exe` → Games** still matches the Store Minecraft, also if a Package Rule exists for its package.
- **A Package Rule is more specific than each folder rule.** It names one package. A folder rule above it, for example `C:\Program Files\WindowsApps\`, covers each package. So the Package Rule wins over each folder rule, without regard to the length of the folder.
- It extends the current rule "a file rule wins over a folder rule" without a change of an existing result: no rule of an existing database is a Package Rule before this change.

Rejected: package before file ("most specific wins"). It would lift a blocked file rule, as above.

**A difference between Windows 10 and Windows 11.** On Windows 10, a blocked file rule for `notepad.exe` does nothing to Notepad, because `C:\Windows\System32\notepad.exe` is a protected program. On Windows 11, that exe is only a stub below `C:\Windows`: it stays protected, but it starts the Store Notepad below `WindowsApps`, which is not protected. So the same blocked file rule closes Notepad on Windows 11 as a Blocked Start. The delta spec `blocked-programs` changes the scenario "Windows program" to `cmd.exe` (a real program below `C:\Windows` on both versions) and adds the scenario "Notepad stub on Windows 11".

`ResolveFileName` (an old Session Agent without a path) stays with the file rules only.

### D5. Default Package Rules and their seed

*Decided by the orchestrator under the user's delegation (2026-11-28).*

`CategoryDefaults.PackageRules()` gives these rules (Id 0, no App Limit, no block):

| Package Family Name | App | Exe | Category | Reason |
|---|---|---|---|---|
| `Microsoft.WindowsNotepad_8wekyb3d8bbwe` | Notepad | `Notepad.exe` | System | parity with Windows 10 (`C:\Windows\notepad.exe`) |
| `Microsoft.WindowsTerminal_8wekyb3d8bbwe` | Windows Terminal | `WindowsTerminal.exe` | System | the default console host of Windows 11; on Windows 10, `conhost.exe` below `C:\Windows` was System (a console game started with a double click differs, see Risks) |
| `MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy` | Widgets board | `WidgetBoard.exe` | System | a part of the shell (Win+W) |
| `Microsoft.WindowsCalculator_8wekyb3d8bbwe` | Calculator | `CalculatorApp.exe` | System | a tool, no content |
| `Microsoft.ScreenSketch_8wekyb3d8bbwe` | Snipping Tool | `SnippingTool.exe` | System | a tool of the shell (Win+Shift+S) |
| `Microsoft.WindowsAlarms_8wekyb3d8bbwe` | Clock | `Time.exe` | System | a tool, no content |
| `Microsoft.Paint_8wekyb3d8bbwe` | Paint | `mspaint.exe` | Creative | Creative has no default limit |

Verified against the paths of VM 103 (`docs/test-runs/2026-11-28-windows11-vm103.md` and issue #75): Notepad, Windows Terminal and the Widgets board. Not verified: Calculator, Snipping Tool, Clock and Paint. Task 4.2 lists the family names on VM 103 with `Get-AppxPackage` before the merge. A wrong name only gives no match (the app stays in Unknown), never a wrong match.

No default rule: Microsoft Store (it installs games), Xbox, Photos, Media Player, Clipchamp and Camera (video), and each game.

**The seed.** A new setting key `package_defaults_seeded` and a new step `CategoryRepository.SeedPackageRulesIfNeeded(connection)`, in the same form as `SeedBlockedBrowsersIfNeeded`:

- It runs at each start, after `SeedIfNeeded` and `SeedBlockedBrowsersIfNeeded`, on a new and on an existing database.
- In one transaction: if the key exists, it does nothing. Else it reads the Package Rules, calls the pure planner `CategoryDefaults.PlanPackageSeed(existing)`, inserts each planned rule with `is_default = 1` (`INSERT OR IGNORE`), and sets the key.
- `PlanPackageSeed` returns each default rule without an existing Package Rule of the same family name (letter case ignored). It never changes an existing rule.
- Thus a default rule that the parent deletes stays deleted, and a second start adds nothing.

Rejected: "insert each missing default at each start". It brings back a default that the parent deleted, against the requirement "Deleted default rule stays deleted".

`CategoryDefaults.Rules` does not change. `CategoryConfigCache.Fallback()` uses `Rules` plus `PackageRules`, so the Store inbox apps stay System when the database cannot be read.

### D6. A Package Rule has no block, but it can have an App Limit

`AppRule.Validate` refuses `isBlocked` on a Package Rule with the text "A rule for a Store app cannot have a block." The parent blocks a Store exe with a file rule, which wins over the Package Rule (D4).

A Package Rule can have an App Limit, except in System (the current rule for each match type). This costs nothing: the limit code uses the rule id, not the match type. `AppRule.DisplayName` of a Package Rule is the Name part without the PublisherId (`Microsoft.MinecraftUWP`), for the child message of an App Limit.

A Package Rule never refuses a block because of `ProtectedPrograms`. No exe below `WindowsApps` is a protected program, and that does not change.

### D7. The table rebuild of `app_rules`

`DatabaseManager` gets a migration step before the seed steps:

1. Read the SQL text of the table from `sqlite_master` (`type = 'table' AND name = 'app_rules'`). If the text contains `'package'`, do nothing (idempotent).
2. Else, in one transaction:
   - `CREATE TABLE app_rules_new (...)` with the same columns, `CHECK (match_type IN ('file', 'folder', 'package'))` and `UNIQUE (match_type, pattern COLLATE NOCASE)`.
   - `INSERT INTO app_rules_new (id, match_type, pattern, category, weekday_minutes, weekend_minutes, is_default, created_at, is_blocked) SELECT ... FROM app_rules`. Each row keeps its `id`, because `LimitStatus.Key` (`rule:{id}`) identifies the warnings of a day.
   - Keep the `AUTOINCREMENT` counter: copy the `seq` of `app_rules` in `sqlite_sequence` to `app_rules_new`, so that a new rule never gets the id of a deleted rule.
   - `DROP TABLE app_rules`, then `ALTER TABLE app_rules_new RENAME TO app_rules`.
3. The `CREATE TABLE IF NOT EXISTS app_rules` text for a new database gets the new `CHECK` too.

No new column. The only new database items are the `CHECK` value `'package'` and the setting key `package_defaults_seeded`.

**No ADR.** The change adds one value to an enum and one seed. A downgrade to the previous version keeps working: the old `AppRuleRepository.FromDb` returns null for `'package'` and skips the row, and the old code never inserts a Package Rule. The rebuilt table accepts each row of the old code.

### D8. Admin API and web admin

- `ReadRuleAsync` accepts `"package"` (letter case ignored). The error text becomes `matchType must be "file", "folder" or "package".` The pattern is untrusted input. `AppRule.Validate` (D1, `NormalizeFamilyName`) refuses each value that is not `<Name>_<PublisherId>`, with the text "The Store app must be a package family name, for example Microsoft.WindowsNotepad_8wekyb3d8bbwe." A value with a path, a full package folder name or a wrong PublisherId is refused.
- The GET mapping writes `"file"`, `"folder"` or `"package"` with an explicit `switch`. An unknown value throws, so that a future value cannot become `"folder"` without an error.
- `AppRuleRepository.ToDb` and `FromDb` get an explicit `switch` too. The duplicate text becomes "A rule for this file name, folder or Store app already exists."
- Web admin (`web/admin`, German texts in `src/i18n/de.ts`):
  - `RuleMatchType` is `'file' | 'folder' | 'package'`.
  - The rule list shows the type label `Store-App` (new key `matchPackage`). The block switch is not shown for a Package Rule; the cell shows `–`.
  - The new rule form has a third option `Store-App`. With it, the placeholder is `Microsoft.WindowsNotepad_8wekyb3d8bbwe` (new key `packagePlaceholder`) and the block box is disabled and unchecked.
  - The category select, the App Limit fields, the save button and the delete button work as for the other types.
  - The pattern shows as text (`<code>`), as before. No raw HTML.

The App Usage table still offers a file rule only (out of scope).

### D9. The hard rule

A Package Rule changes only a category. A limit still suspends a process or locks the session and never closes a program. System is never counted and never suspended (`SuspensionPlanner`, `CategoryLimitCalculator`). A Package Rule has no block, so it can never cause a close.

## Risks / Trade-offs

- [A sideloaded package with a forged Microsoft identity] → It needs a certificate that the machine trusts or the Developer Mode, and both need administrator rights (D3). Accepted risk. The parent sees the app in the App Usage table. Rules by signature are stage 4.
- [The Widgets board shows a news feed with videos] → The time in the board counts nothing. A link opens Edge, which is a Blocked Program. The parent can change the rule to Unknown in the web admin.
- [A console program runs inside Windows Terminal] → A console game in a Terminal window counts nothing. Inside `cmd.exe` the result is the same on Windows 10. But on Windows 10, `conhost.exe` sets the owner of the console window to the client process (`ConsoleSetWindowOwner`), so a console game that the child starts with a double click counts as itself there. On Windows 11 the same game opens in Windows Terminal and counts as System. So the accepted risk is a little larger than parity with Windows 10. This is not verified on a VM. The parent can change the Terminal rule to Unknown.
- [A wrong family name in the default list] → The app stays in Unknown (no match), and nothing else changes. Task 4.2 checks the names on VM 103.
- [The rebuild fails in the middle] → The transaction rolls back, and the service sees a database failure as before (Storage Lockdown). The next start tries again.
- [Calculator changes on Windows 10 too] → Calculator is a Store app on Windows 10 too, so it moves from Unknown to System there. This is the intended result.

## Migration Plan

- The update runs the rebuild (D7), then `SeedIfNeeded`, `SeedBlockedBrowsersIfNeeded` and `SeedPackageRulesIfNeeded`. Each existing rule keeps its id, its category, its App Limit and its block.
- Rollback: install the previous version. It ignores the Package Rules (D7). The rebuilt table stays.

## Open Questions

None. The orchestrator decided Paint (Creative) and the accepted risks on 2026-11-28.
