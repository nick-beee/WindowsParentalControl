# Tasks

Start only after the change `category-allow-deny` is built and archived. Then run `openspec validate app-definitions --strict` again: the deltas of "Each App Category has a Category Mode", "The limits of a Blocked category stay" and "A Rule Exception on each App Rule" must apply to the archived text.

## 1. Domain: Apps (pure logic, xUnit on the Mac)

- [ ] 1.1 Add `Apps/App`, `AppRule.AppId`, and `AppLabel.Clean` (design D1, D5). Add `AppLabel.SameLabel` and `AppLabel.MakeUnique`. Verify: xUnit tests for control characters, trim, empty and 65 characters, for "Öko" and "öko", and for a number on a label of 64 characters.
- [ ] 1.2 Make `CategoryResolver` return the rule and its App, and take the category, the App Limit and the Effective Block from the App; change `LimitStatus.Key` to `app:{id}`. Verify: xUnit tests for "One App Limit for launcher and game", "Block for the whole App" and "File rule beats the folder of another App"; the existing resolver tests pass with one App per rule.
- [ ] 1.3 Add `AppMigrationPlan` with `LabelFor` and the fixed labels in `CategoryDefaults` (design D6). Verify: xUnit tests for the three label scenarios of the spec, and a property test that each exe keeps its category, App Limit and Effective Block.
- [ ] 1.4 Add the seen-program proposal (rule from `AppRuleTarget.For`, label by the source order of D6, the App now and after a save). Verify: xUnit tests for a Steam game, a Store app, an exe in the Downloads folder and an exe of another App.
- [ ] 1.5 Add `PolicyApp`, `PolicyAppMatch` and the optional `apps` with a constructor default; extend `PolicyContentValidator` (design D9). Verify: xUnit tests parse a revision of `category-allow-deny` without `apps`, and refuse "Same rule in two Apps", an App without a rule and a duplicate key.
- [ ] 1.6 Add the App Label to the App Limit warning and suspension texts (spec `category-limits`). Verify: an xUnit test of the text with a label that has `*` and `_` for Telegram and with `<b>` for the web.

## 2. Core: storage and migration on the PC

- [ ] 2.1 Add the table `apps` and the column `app_rules.app_id` (design D7). Verify: a Windows test opens a database of `category-allow-deny` and finds them, with the old rows unchanged.
- [ ] 2.2 Run the migration of design D6 with the key `apps_migrated`, after the migration of `category-allow-deny`. Verify: Windows tests for a new database (each default rule has its own App with its fixed label), an existing database with 40 rules, App Usage rows below Program Files and below the Downloads folder, and a second start.
- [ ] 2.3 Add `AppRepository` (add, change, delete, rules replace) that writes the App and the copy columns of its rules in one transaction, with the 409 of design D3 and D5 and the 400 for no rule. Verify: Windows tests check the copy columns after each call.
- [ ] 2.4 Read rule rows of an older version as design D7 states (own App). Verify: a Windows test changes a rule row by SQL as an older version would, then reads it as its own App with the row values.
- [ ] 2.5 Make `PolicyContentReader` and `PolicyRevisionStore` read and write `apps` (keep the local id for a known `policy_key`) and derive Apps for a revision without `apps`. Verify: Windows tests for "App with two rules from the server" and "Older server".

## 3. Service on the PC

- [ ] 3.1 Add the routes of design D10 and remove `/api/admin/app-rules*`. Verify: Windows tests for each status code, the seen list with a resolved and an unresolved program, and the refusal without an Admin Session.
- [ ] 3.2 Send `apps` and the flat `appRules` at a Pairing. Verify: a Windows test of the pairing request body.
- [ ] 3.3 Run `scripts/vm-test.sh` on VM 102. Verify: the run prints `ALL ASSERTIONS PASSED`.

## 4. Policy Server

- [ ] 4.1 Add the schema step of design D8 (table `apps`, rebuild of `app_rules` with `app_id`, the migration). Verify: an xUnit test upgrades a server database of `category-allow-deny` with global and device-scoped rules and checks one App per rule with the same scope.
- [ ] 4.2 Build each revision with `apps` and the flat `appRules` (full shape or Legacy Shape), with the replace of a global match by a device App (design D3). Verify: xUnit tests for a device with `category_modes`, for "Revision for an older PC" and for "PC rule after a Pairing".
- [ ] 4.3 Add the routes of design D10 below `/api/admin/devices/{deviceId}`, with the 409 of D3 and D5 within a device scope and the check of `category-allow-deny` D10. Verify: xUnit tests send the same bodies as the PC tests of task 3.1.
- [ ] 4.4 Keep the Apps of a Pairing for that device, and make one App per rule for a first policy without `apps`. Verify: xUnit tests for "First PC" and "PC before this change".
- [ ] 4.5 Add the seen programs of a device from its uploaded App Usage (spec "Seen programs on the server"). Verify: an xUnit test with a row with and a row without `exePath`.
- [ ] 4.6 Run `dotnet test tests/ParentalControl.Server.Tests` and the `server` job of CI. Verify: both green.

## 5. Web admin

- [ ] 5.1 Add the API types and the client calls of design D10; remove the App Rule calls. Verify: `npm run typecheck` is green.
- [ ] 5.2 Add the route `programme` with the alias `apps` in `router.ts`, and the nav item on both hosts. Verify: a Vitest test resolves `#/apps` to `programme`, and `AdminApp.test.tsx` and `ServerApp.test.tsx` find the nav item "Programme".
- [ ] 5.3 Add `ProgramsPage.tsx` and `ProgramsSection.tsx` (design D11), and remove `CategoriesPanel.tsx`. Verify: Vitest tests render the sections, the mode select, an App with two rules, the badges, the search filter, and the App Label `<b>x</b>` as text.
- [ ] 5.4 Add `AddAppDialog.tsx` (design D12). Verify: Vitest tests for the seen list, the proposal, "Name übernehmen", a typed rule, "jetzt in" and "nach dem Speichern in", and the 409 text; a Vitest test checks the TypeScript precedence function against the cases of task 1.2.
- [ ] 5.5 Add `NewProgramsBox.tsx` (design D13). Verify: Vitest tests for an empty box (hidden), a category click, "Sperren" and "Bleibt unbekannt".
- [ ] 5.6 Change `ActivityPanel` to the App routes (design D14). Verify: a Vitest test assigns a category to a row of an App with two rules.
- [ ] 5.7 Add the strings of design D15 to `de.ts`. Verify: `npm run lint`, `npm run typecheck` and `npm test` are green, and `AdminSpaSourceTests` pass.

## 6. Documents

- [ ] 6.1 Check `GLOSSARY.md` against the build (App, App Label, App Rule, App Limit, App Name). Verify: each term names the table or the field that the build uses.
- [ ] 6.2 Write the release notes draft `docs/releases/app-definitions.md`. Verify: it names the page "Programme", the migration and the release order.
- [ ] 6.3 Set ADR 0019 to Accepted after the build, with the PR numbers. Verify: the status line names the PRs.

## 7. Checks on the test VMs

Use the snapshot `test-base-net10`. Run only one VM at a time.

- [ ] 7.1 VM 102: install the release of `category-allow-deny`, add a file rule with an App Limit, a blocked folder rule and a Package Rule, then update to this build. Expected: the page "Programme" shows each rule as an App with a label, no category, limit or block changed, and `#/apps` opens the page.
- [ ] 7.2 VM 102 (console as `Kid`): make one App "Testspiel" in Games with the App Limit 3 and two rules (two test exes in two folders), and run both. Expected: one 1-minute warning that names "Testspiel", then both exes are suspended at 3 minutes of Games usage and stay open.
- [ ] 7.3 VM 102: run a new test exe without a rule as `Kid`, then open the page. Expected: the box "Neue Programme" lists it; "Sperren" makes an App with "Immer sperren", and the next start of the exe closes at once.
- [ ] 7.4 VM 102: open "App hinzufügen" and select a seen program. Expected: the dialog proposes the rule and the label, "jetzt in: —" for an exe without a rule, and after the save the use today of the App shows the minutes of the day.
- [ ] 7.5 VM 103 (Windows 11): add a Store app (Paint or a Store game) from the seen programs. Expected: the dialog proposes a Store-App rule with the Package Family Name and the label from the manifest.
- [ ] 7.6 VM 102: rollback: with this build and an App of two rules with the App Limit 3 in Games, install the release of `category-allow-deny` over it. Expected: two rules in Games with the App Limit 3, the same enforcement; then update to this build again: one App per rule that the older version changed, the others unchanged.
- [ ] 7.7 VM 102 in Server Mode with a local server of this version: pair a PC of `category-allow-deny`, then make an App of two rules on the server. Expected: the older PC applies the revision and enforces the shared App Limit; after the update of the PC, its web admin (Local Mode after an unpair) shows the App with its label.

## 8. Check on the child's PC after a release

- [ ] 8.1 After the release with this change and the server update: the child's PC (Server Mode) updates. Expected: the page "Programme" of the server shows the Apps of the PC with labels (for example the Steam game folder of the child's racing game with the folder name), no category, limit or block of the child's programs changed, and the box "Neue Programme" lists only programs without a rule.

## Workflow follow-up

- `/opsx:verify`, then `/opsx:archive` after `category-allow-deny` is archived.
