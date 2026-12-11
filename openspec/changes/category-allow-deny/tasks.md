# Tasks

## 1. Domain: categories, modes and exceptions (pure logic, xUnit on the Mac)

- [ ] 1.1 Append `AppCategory.Browser` after `Unknown`; add `CategoryNames` for "de" and "en" and the Admin app name. Verify: an xUnit test checks that the enum index of each of the seven old categories is unchanged and that `AppCategories.TryParse("Browser")` succeeds.
- [ ] 1.2 Add `CategoryMode` (Allowed, Blocked) with `IsAllowed(category, mode)` (refuses Blocked for System and Unknown) and `RuleException` (Inherit, Allow, Block) with the stored names. Verify: xUnit tests for each pair and for the parse of unknown text.
- [ ] 1.3 Replace `AppRule.IsBlocked` with `AppRule.Exception`; change `AppRule.Validate`: `block` keeps each refusal of today except the one for a Package Rule; System accepts only `inherit`. Verify: xUnit tests for each refusal of `blocked-programs` "Refuse a block that cannot apply", and a Package Rule with `block` and with `allow` passes.
- [ ] 1.4 Add `EffectiveBlock(rule, mode)` and set `CategoryResolution.IsBlocked` in `CategoryResolver` from it; make `BlockedStartDecider.IsBlockedProgram` read it. Verify: xUnit tests for the scenarios "Rule in a Blocked category", "Allowed rule in a Blocked category", "Allowed game below a folder of a Blocked category", "Windows program in a Blocked category" (protected path) and "Block on a Package Rule".
- [ ] 1.5 Add `CategoryDefaults.PlanCategoryModeMigration(rules)` (design D6) and change `BlockedBrowserRules()` to Browser with `inherit`. Verify: an xUnit property test over generated rule sets checks that each rule keeps its Effective Block and its limit after the plan; the five scenarios of the two migration requirements pass.
- [ ] 1.6 Add `LegacyShape.Project` with the flag `Exact` (design D7). Verify: xUnit tests for "Default browsers to an older PC", "Blocked Games to an older PC", "Browser rule allowed", "Blocked Store game" and "Game folder below the Windows folder in a Blocked category" (the v1.7.4 `PolicyContentValidator` accepts the result).
- [ ] 1.7 Add the optional fields `mode` and `exception` to `PolicyAppCategory` and `PolicyAppRule` with constructor defaults; extend `PolicyContentValidator` (unknown values, Blocked System or Unknown, invalid exceptions) and the null rules of design D9. Verify: xUnit tests parse a v1.7.4 revision without the fields and a pairing request without them, and refuse "Unknown Blocked in a revision" and "Unknown exception value".
- [ ] 1.8 Add `category_modes` to `PolicyFeatures` (not yet to `Known`; that comes with task 3.6) and the Browser→Unknown map of the usage upload (design D14). Verify: xUnit test "Usage upload to an older server".

## 2. Core: storage and migration on the PC

- [ ] 2.1 Add the columns `app_categories.mode`, `app_rules.app_category` and `app_rules.exception` to the column list of `DatabaseManager`. Verify: a Windows test opens a v1.7.4 database copy and finds the columns, with the old rows unchanged.
- [ ] 2.2 Run the migration of design D6 in one transaction with the key `category_modes_migrated`, in the start order schema → `SeedIfNeeded` → migration → `SeedBlockedBrowsersIfNeeded` → `SeedPackageRulesIfNeeded`. Verify: Windows tests for a new database (15 rules in Browser with `inherit`, Browser Blocked), a v1.7.4 database with untouched browsers, with an unblocked `firefox.exe`, with `chrome.exe` in Video, and a second start.
- [ ] 2.3 Make `AppRuleRepository` and `CategoryRepository.SetMode` write the truth columns and the Legacy Shape columns in one transaction, and read rows of an older version as design D8 states. Verify: a Windows test checks the four columns after each insert, change, delete and mode change, and a row that an "older version" changed (only `category` and `is_blocked` changed by SQL) reads with the older values.
- [ ] 2.4 Make `PolicyContentReader` and `PolicyRevisionStore` read and write the modes and exceptions, with the null rules of design D9. Verify: a Windows test applies a revision with modes, a revision without them (the stored modes stay) and a revision with `isBlocked` only.

## 3. Service on the PC

- [ ] 3.1 Put the Category Modes into the `CategoryConfigCache` snapshot so that a mode change moves the block epoch (design D11). Verify: a Windows test sets Games to Blocked while a test exe of Games runs and checks Suspend (not Close), then starts the exe again and checks Close.
- [ ] 3.2 Add `PUT /api/admin/categories/{category}/mode`, the fields `mode` and `modeEditable` on `GET /api/admin/categories`, and `exception` on the App Rule routes, with the `400` for a body with only `blocked` (design D12). Verify: Windows tests for each status code and that the routes refuse a request without an Admin Session.
- [ ] 3.3 Check that the App Limit warning, the blocked-program message and the Telegram notice read the Effective Block. Verify: a Windows test for "No App Limit warning for a blocked program" with a rule in a Blocked category.
- [ ] 3.4 Add Browser to the Category Break card data and the `/break` buttons (index 7). Verify: a Domain test of `CategoryBreakCallback` with Browser.
- [ ] 3.5 Map Browser usage to Unknown in the upload to a server without `category_modes`, and hold the upload until the first server answer after a start (design D14). Verify: a Windows test with a fake server contact.
- [ ] 3.6 Add `category_modes` to `PolicyFeatures.Known` and to the poll `features`. Verify: a Windows test checks the signed poll target names `category_modes`.
- [ ] 3.7 Run `scripts/vm-test.sh` on VM 102. Verify: the run prints `ALL ASSERTIONS PASSED`.

## 4. Policy Server

- [ ] 4.1 Add one schema step: `app_categories.mode`, `app_rules.exception`, the row Browser, and the migration of design D6 on the stored rules. Verify: an xUnit test upgrades a copy of a server database of `server-v0.2.3` and checks the 15 browser rules and a parent-changed rule.
- [ ] 4.2 Build each revision per device as design D9 states (full shape, exact Legacy Shape, or full shape with the guard key). Verify: xUnit tests for a device with and without `category_modes`, and for a downgraded device (guard key, device list warning).
- [ ] 4.3 Add the 409 check of design D10 to the routes of modes, rules and Category Break Rules. Verify: xUnit tests for "Browsers allowed with an older PC", "All PCs updated", "Exact change with an older PC", and a device-scoped rule that checks only its device.
- [ ] 4.4 Add the routes of design D12 below `/api/admin/devices/{deviceId}` and report `category_modes`. Verify: an xUnit test sends the same request bodies to the server routes as the PC tests of task 3.2.
- [ ] 4.5 Migrate a first policy without `exception` at a Pairing (design D15). Verify: an xUnit test for "Pairing of an older PC".
- [ ] 4.6 Accept Browser in usage summaries. Verify: an xUnit test uploads a summary with a Browser row.
- [ ] 4.7 Run `dotnet test tests/ParentalControl.Server.Tests` and the `server` job of CI. Verify: both green.

## 5. Web admin

- [ ] 5.1 Add `mode`, `modeEditable` and `exception` to the API types and the client. Verify: `npm run typecheck` is green.
- [ ] 5.2 Change `CategoriesPanel.tsx`: the column "Modus", the column "Ausnahme", the badge "gesperrt", and Browser in `CategorySelect` (design D13). Verify: Vitest tests render the panel with Browser Blocked, a rule with each exception, System and Unknown with a disabled mode, and the 409 notice text.
- [ ] 5.3 Add the German strings of design D13 to `web/admin/src/i18n/de.ts` and remove `packageNoBlock`. Verify: `npm run lint`, `npm run typecheck` and `npm test` are green, and `AdminSpaSourceTests` pass.

## 6. Documents

- [ ] 6.1 Check `GLOSSARY.md` against the build (the terms of this proposal: Category Mode, Rule Exception, Effective Block, Legacy Shape, and the changed App Category, App Rule, Package Rule, Blocked Program, Policy Feature). Verify: each term names the field or the column that the build uses.
- [ ] 6.2 Write the release notes draft `docs/releases/category-allow-deny.md` (German parent text and an English summary): Browser category, the exceptions, server first. Verify: the draft names the release order and the 409 rule.
- [ ] 6.3 Set ADR 0020 to Accepted after the build, with the PR numbers. Verify: the status line names the PRs.

## 7. Checks on the test VMs

Use the snapshot `test-base-net10`. Run only one VM at a time.

- [ ] 7.1 VM 102: install v1.7.4, block a test game file rule, unblock `firefox.exe`, then update to this build. Expected: Chrome closes at its start, Firefox runs and counts in Unknown, the test game closes at its start, the web admin shows Chrome in Browser with "Wie Kategorie" and Firefox in Unknown.
- [ ] 7.2 VM 102 (console as `Kid`): Notepad++ (or another test exe) runs with a rule in Games; set Games to "Gesperrt". Expected: within 70 seconds the program is suspended and still open, its window is minimized; a new start closes at once with the blocked-program message. Set Games to "Erlaubt": the program resumes within 60 seconds.
- [ ] 7.3 VM 102: set Browser to "Erlaubt" with a weekday limit of 2 minutes and use Firefox. Expected: Firefox runs, the 1-minute warning comes, then Firefox is suspended and not closed; the Browser usage grows and the Unknown usage does not.
- [ ] 7.4 VM 102: set `allow` on one rule in a Blocked category and `block` on one rule in an Allowed category. Expected: the first program runs, the second closes at its start.
- [ ] 7.5 VM 103 (Windows 11): set Creative to "Gesperrt" (default Package Rule of Paint) and start Paint from the Start menu. Expected: Paint closes at its start, the Store package works again after Creative is "Erlaubt" (Paint starts normally).
- [ ] 7.6 VM 103: a Store game of the test account in a Blocked Games category with a Package Rule. Expected: a running game is suspended and stays open; a new start closes; no Child Resume is counted from Windows lifecycle events (#134).
- [ ] 7.7 VM 102: rollback: with this build, Browser Blocked and Games Blocked with a test game rule, install v1.7.4 over it. Expected: Chrome and the test game close at their start in v1.7.4; then update to this build again, and the web admin shows the same modes and exceptions.
- [ ] 7.8 VM 102 in Server Mode with a local server of this version: pair a v1.7.4 PC first. Expected: the PC applies each revision (Legacy Shape), Chrome stays blocked, and "Browser erlauben" in the server web admin answers 409 with the PC name. Update the PC: it reports `category_modes`, and the same change then works.
- [ ] 7.9 VM 102 in Server Mode: downgrade the PC to v1.7.4 while Browser is Allowed. Expected: the PC refuses the revision with the guard key, keeps its last policy, and the device list shows the warning.

## 8. Check on the child's PC after a release

- [ ] 8.1 After the release with this change and the server update: the child's PC (Server Mode) updates. Expected: Chrome and Edge stay blocked, the web admin of the server shows them in "Browser" with "Wie Kategorie", the server sees the feature `category_modes`, and no category or limit of the child's programs changed (compare the App Usage categories of the day before and after the update).

## Workflow follow-up

- `/opsx:verify`, then `/opsx:archive` of this change before the archive of `app-definitions`.
