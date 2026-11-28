# Tasks

## 1. Domain: the Package Family Name, the rule and the resolver (Mac)

- [x] 1.1 Add `src/ParentalControl.Domain/Categories/StorePackage.cs` with `TryGetFamilyName` and `NormalizeFamilyName` (design D1). Add `tests/ParentalControl.Domain.Tests/StorePackageTests.cs`. Verify that `dotnet test tests/ParentalControl.Domain.Tests` passes with these cases:
  - The three VM 103 paths of issue #75 give `Microsoft.WindowsNotepad_8wekyb3d8bbwe`, `Microsoft.WindowsTerminal_8wekyb3d8bbwe` and `MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy`.
  - The letter case of the path and of the PublisherId, the `\\?\` prefix, `/` separators and quotes (through `WindowsPath.Canonicalize`).
  - A resource package (`_neutral_split.scale-100_`), a bundle folder (`_neutral_~_`), each architecture of the set, and an unknown architecture (no match).
  - No match: `C:\Users\Kid\WindowsApps\...`, `C:\Program Files\WindowsApps.evil\...`, `C:\Program Files (x86)\WindowsApps\...`, `D:\WindowsApps\...`, a `..` that leaves the folder, an 8.3 short name (`C:\PROGRA~1\WINDOW~1\...`), a UNC path, a path that is not absolute, an exe directly in `WindowsApps\`, the folders `Deleted`, `DeletedAllUserPackages`, `MovedPackages` and `MutableBackup`, a folder with 4 or 6 parts, a Name of 2 or 51 characters, a Name with `_` or a space, a Version with 3 or 5 parts or a part above 65535, a PublisherId of 12 or 14 characters or with `!`, and a null or empty WindowsApps folder.
  - `NormalizeFamilyName`: a valid name (PublisherId to lower case, trimmed), and null for a path, a full package folder name, a bare file name such as `Notepad.exe`, an empty value and each invalid part above.
- [x] 1.2 Add `RuleMatchType.Package`. In `AppRule`: `NormalizePattern` calls `NormalizeFamilyName` for `Package`; `Validate` gives the Store app error text for an invalid pattern and refuses a block on a Package Rule (design D6); `DisplayName` gives the Name part. Use an explicit `switch` with a throw for an unknown value at each site. Verify with new xUnit tests in `CategoryResolverTests` and `Blocking/BlockRuleTests`: a valid Package Rule passes, a blocked Package Rule is refused, an App Limit on a Games Package Rule passes, an App Limit on a System Package Rule is refused, and `DisplayName` of `Microsoft.MinecraftUWP_8wekyb3d8bbwe` is `Microsoft.MinecraftUWP`.
- [x] 1.3 `CategoryResolver`: the new required constructor parameter `windowsAppsFolder` (not optional: a default of null would turn the feature off without a sign), a dictionary of Package Rules, and the precedence file, then package, then folder (design D4). In the same task: add `CategoryRepository.LocalWindowsAppsFolder()` (design D2), pass it in `CategoryConfigCache.Current` and `Fallback()`, and update each existing `new CategoryResolver(` call in `tests/ParentalControl.Domain.Tests` and `tests/ParentalControl.Tests`. Verify with xUnit tests in `CategoryResolverTests`: each scenario of "Rule precedence" and "Package Family Name only from the WindowsApps folder" in the delta spec `app-categories`; a Package Rule never goes into the folder rules (a Package Rule with a pattern that looks like a folder gives no folder match); two Package Rules with the same family name in another letter case give the rule with the lowest id; without a WindowsApps folder, no Package Rule matches; `ResolveFileName` ignores Package Rules.
- [x] 1.4 `CategoryDefaults.PackageRules()` with the 7 rules of design D5, and the pure planner `PlanPackageSeed(existing)`. Verify with xUnit tests in `CategoryDefaultsTests`: each default passes `AppRule.Validate` and is in its stored form; the family names are unique; no Microsoft Store, Xbox, Photos, Media Player, Clipchamp or Camera family name is in the list; the planner returns all 7 rules for an empty database, skips a family name that exists in another letter case or with another category, and never returns a rule to change.
- [x] 1.5 Prove that the planner, the block decision and the counting need no code change (design Context). Add xUnit tests:
  - `SuspensionPlannerTests`: an exe below the Notepad package folder with a System Package Rule is never suspended while Unknown is exhausted.
  - `Blocking/BlockedStartDeciderTests`: a blocked file rule `Notepad.exe` with the default System Package Rule gives `Close` for the Store Notepad at its start (scenario "Blocked file rule for a Store exe"); the System Package Rule alone gives `Ignore`.
  - `Sessions/CountedProcessesTests`: a sample with `WindowsTerminal.exe` below its package folder in front and a System Package Rule counts no category; a sample with a game below `C:\Games\` counts Games.
- [x] 1.6 On the Mac: `dotnet build -p:EnableWindowsTargeting=true`, the same with `-p:VmTest=true`, and `dotnet test tests/ParentalControl.Domain.Tests` pass.

## 2. Database, seed and wiring (Core)

- [ ] 2.1 `AppRuleRepository.ToDb` and `FromDb`: an explicit `switch` with `'package'`; an unknown value throws in `ToDb` and gives null in `FromDb`. The duplicate text names the Store app (design D8).
- [ ] 2.2 `DatabaseManager`: the rebuild of `app_rules` with the new `CHECK` (design D7), before the seed steps; the `CREATE TABLE IF NOT EXISTS` text gets the new `CHECK`. Keep each `id`, `is_default`, `created_at`, `is_blocked` and the `sqlite_sequence` value.
- [ ] 2.3 `CategoryRepository`: the setting key `package_defaults_seeded` and `SeedPackageRulesIfNeeded` (design D5), called after `SeedBlockedBrowsersIfNeeded`. The service writes the WindowsApps folder in one log line at the start (Information), for task 4.2.
- [ ] 2.4 `CategoryConfigCache.Fallback()` uses `Rules` plus `PackageRules`. Verify with a console check in task 2.5 that the fallback snapshot resolves the Store Notepad path to System.
- [ ] 2.5 Console tests in `tests/ParentalControl.Tests` (Windows only). Verify with `WINVM=winvm11 scripts/vm-test.sh` that it prints `ALL ASSERTIONS PASSED` with these checks:
  - A database with the old `CHECK` and rules (a file rule, a folder rule, a blocked browser rule, a rule with an App Limit, and a deleted rule above the highest id) migrates: each row keeps its id and its values, the next insert gets an id above the deleted one, and a Package Rule insert works.
  - A second start does not rebuild the table again and inserts no second default Package Rule.
  - A deleted default Package Rule stays deleted after a new start.
  - `CategoryConfigCache.Fallback()` resolves `C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_11.2609.11.0_x64__8wekyb3d8bbwe\Notepad\Notepad.exe` to System.
  - `AppRuleRepository.Insert` of a Package Rule with the block on throws `ArgumentException`; a duplicate family name in another letter case throws `InvalidOperationException`.

## 3. Admin API and web admin

- [ ] 3.1 `WebServerHost`: `ReadRuleAsync` accepts `"package"` with the new error text; the GET `/api/admin/app-rules` mapping uses an explicit `switch` (design D8). Verify on the Mac with `dotnet build -p:EnableWindowsTargeting=true`, and on VM 103 in task 4.4.
- [ ] 3.2 Web admin: `RuleMatchType` in `src/api/types.ts`; the label `Store-App`, no block switch for a Package Rule in `RuleRow`; the third option, the placeholder and the disabled block box in `NewRuleForm` (`src/views/CategoriesPanel.tsx`); the new keys `matchPackage` and `packagePlaceholder` in `src/i18n/de.ts`; a Package Rule in `src/test/fixtures.ts`. No raw HTML.
- [ ] 3.3 Vitest tests: the rule list shows a Package Rule with `Store-App` and without a block switch; the new rule form posts `{ matchType: 'package', pattern: 'Microsoft.MinecraftUWP_8wekyb3d8bbwe', category: 'Games', ... }` without `blocked: true`; a change of category of a Package Rule sends `matchType: 'package'`. Verify in `web/admin` that `npm run lint`, `npm run typecheck` and `npm test` pass.

## 4. Check on the Windows 11 test VM (VM 103)

Setup for 4.1 to 4.6: stop VM 102. Roll back VM 103 to the snapshot `w11-base` and start it. Set the service environment value `PARENTAL_CONTROL_TEST_PROBE_TRACE=1`, as in the run of 2026-11-28 (`docs/test-runs/2026-11-28-windows11-vm103.md`). Restrict `Kid` (300 minutes). Turn the Breaks off for `Kid`. Use the Proxmox console for `Kid`, not RDP (`docs/vm.md`, "Windows 11 VM 103").

- [ ] 4.1 Tests on Windows 11: `WINVM=winvm11 scripts/vm-test.sh`. Expected: `ALL ASSERTIONS PASSED`, and the Domain tests pass.
- [ ] 4.2 Family names. As `Kid` and as `nick`: `powershell -NoProfile -Command "Get-AppxPackage | Select Name, PackageFamilyName, InstallLocation"`, and `[Environment]::GetFolderPath('ProgramFiles')` in the service context (the service log line of `LocalWindowsAppsFolder`). Expected: the 7 family names of design D5 exist with these exact strings, below `C:\Program Files\WindowsApps\`, and the exes are `Notepad.exe`, `WindowsTerminal.exe`, `WidgetBoard.exe`, `CalculatorApp.exe`, `SnippingTool.exe`, `Time.exe` and `mspaint.exe`. Record the list here. Correct `CategoryDefaults.PackageRules()` and design D5 for each difference before 4.3.
- [ ] 4.3 Upgrade path. `deploy.ps1` publishes from `C:\dev\parental-control`, the tree that `scripts/vm-test.sh` copies. Do these steps:
  1. Make a `git worktree` of `main` on the Mac, and run `WINVM=winvm11 scripts/vm-test.sh` from it. This copies `main` to the VM.
  2. On the VM, run `scripts/vm/guest/deploy.ps1` (a database of the previous version). The service starts once. Add a folder rule `C:\Games\` → Games if it is missing. Record the ids of the rules (`GET /api/admin/app-rules`).
  3. Run `WINVM=winvm11 scripts/vm-test.sh` from this branch.
  4. Run `deploy.ps1` again.

  Expected:
  - The 7 default Package Rules exist one time each, with `isDefault: true`.
  - Each old rule has its old id, category, App Limit and block. The browser rules are still blocked with the same ids.
  - Restart the service two times. The rule count does not change, and no Package Rule is there two times.
  - Delete the Package Rule for Calculator in the web admin and restart the service. The rule stays deleted.
- [ ] 4.4 Counting. As `Kid`, with the trace on, keep each app in front for at least 30 seconds: Notepad (Store), Windows Terminal (a cmd window), the Widgets board (Win+W). Expected: the trace lines of these samples show `counted=[]`, and the Category Usage of `Kid` does not increase for these apps. Then the test game below `C:\Games\` in front for 1 minute. Expected: the trace shows `TestGame.exe=Games/Foreground`, and Games usage increases. Calculator (its rule is deleted in 4.3) shows `CalculatorApp.exe=Unknown/Focus`.
- [ ] 4.5 Web admin and block. In the web admin: the rule list shows the Package Rules as `Store-App` without a block switch; change the Widgets rule to Unknown and back to System; add a Package Rule `Microsoft.MinecraftUWP_8wekyb3d8bbwe` → Games, then delete it. A POST with `matchType: "package"` and `blocked: true` gives HTTP 400. A POST with the pattern `C:\Program Files\WindowsApps\x_8wekyb3d8bbwe` gives HTTP 400. Then add a file rule `Notepad.exe` with the block on, and `Kid` starts Notepad. Expected: the service closes the Store Notepad as a Blocked Start (event `PROGRAM_BLOCKED`). Delete the file rule after the check.
- [ ] 4.6 Developer Mode. As `Kid`: `reg query HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock /v AllowDevelopmentWithoutDevLicense` and `reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock /v AllowDevelopmentWithoutDevLicense /t REG_DWORD /d 1 /f`. Expected: the value is absent or 0, and `reg add` gives "Access is denied" (design D3). Do not build or sign a package.
- [ ] 4.7 After the check, roll back VM 103 to `w11-base` and stop it. Record the results of 4.1 to 4.6 in `docs/test-runs/` with the build and the date.

No regression line on VM 102 (Windows 10). On Windows 10, Notepad and `conhost.exe` are below `C:\Windows`, and the Windows folder rule, which does not change, gives them System. The only Windows 10 app with a new result is Calculator (a Store app there too), and it uses the same code path as on VM 103. The Domain tests cover the path parse on the Mac. The rebuild and the seed run the same on both versions of Windows, and task 4.1 runs the console tests on VM 103.

## 5. Docs

- [ ] 5.1 `GLOSSARY.md`: the new terms "Package Rule" and "Package Family Name"; the entry "App Rule" names the three match types and the precedence file, then package, then folder; the entry "Blocked Program" says that a Package Rule has no block. Verify that the terms match the delta specs.
- [ ] 5.2 `openspec validate store-package-rules --strict` and `openspec validate --all --strict` pass.

## Workflow follow-up

- `/opsx:verify` after group 4 passes.
- `/opsx:archive` after the review. Then `openspec validate --all --strict` passes.
- Do the final check on the child's PC (task 9.1 of `session-probe-and-agent-channel`, #63): Notepad, Terminal and Widgets count nothing.
