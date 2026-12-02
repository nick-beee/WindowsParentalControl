# Tasks

## 1. Domain: App Name and rule target

- [x] 1.1 Add `Categories/AppNameResolver` (design D2): the source order, the game library folders (any `\steamapps\common\`, `<ProgramFiles>\Epic Games\`, `<ProgramFilesX86>\Epic Games\`, `<SystemDrive>\Riot Games\`, `<drive>:\XboxGames\`), the skip rule (empty, white space, equal to the file name without `.exe`), the removal of control and bidi characters, the trim and the cut to 128 characters. The I/O comes in as two callbacks. Verify with xUnit tests in `tests/ParentalControl.Domain.Tests` for each scenario of the `app-usage` requirements "The App Name comes from the exe path" and "The App Name lookup is safe", a Steam library on `D:\SteamLibrary`, a callback that throws (next source), and a value of 300 characters (`dotnet test tests/ParentalControl.Domain.Tests`).
- [x] 1.2 Add `Categories/AppRuleTarget.For(processName, exePath, folders, rules)` (design D6): a file-name rule that decides the category wins, then a Package Rule target below WindowsApps, a folder target (with a trailing `\`) below a game library folder, else the file name; a null or relative path gives the file name. Verify with xUnit tests for the three scenarios of "Parent edits categories and rules in the web admin" in the delta, and that the folder target passes `AppRule` validation.
- [x] 1.3 Add the optional `appName` and `exePath` to `PolicySync/DeviceProtocol.AppActivityHour` (design D5). Change `DeviceProtocolTests` to the new exact JSON. Verify with xUnit tests that an `appActivity` item without the two fields parses with null values, and that a full item round-trips.
- [x] 1.4 Add the terms App Name and App Usage to `GLOSSARY.md` (design D8). Verify that the text matches design D8 and that the specs and the code use these terms.

## 2. Core and Service on the PC

- [x] 2.1 Add the tables `app_usage_named` and `app_activity_named` with their indexes, and the one-time copy guarded by `app_settings.app_usage_named_copied` (design D3), after the repair of the inflated rows. Verify with a test in `tests/ParentalControl.Tests` that creates the old tables with rows (one pair that differs only in case), runs `Initialize` two times, and finds each minute one time in the new tables (`scripts/vm-test.sh`, expect `ALL ASSERTIONS PASSED`).
- [x] 2.2 Change `AppUsageRepository` to write and read the new tables: `AddSeconds`/`AddMinutes` take the App Name and the exe path, the accumulator key is `(userId, processName lower case, appName)`, the readers group by exe name and App Name and return the App Name and the last path, and `DeleteOlderThan` deletes from the old and the new tables. Change `UserRepository.DeleteBySid` the same way. Change the existing console tests (`Program.cs` App Usage block) to the new signature. Verify with tests in `tests/ParentalControl.Tests` for "Two games with the same exe name", retention and user delete (`scripts/vm-test.sh`).
- [x] 2.3 Add `AppNameLookup` in the service (design D4): the package display name from `AppxManifest.xml` (XML reader with DTD processing off), `SHLoadIndirectString` for an `ms-resource:` value with the fallback `StorePackage.NameOf`, `FileVersionInfo.GetVersionInfo`, and the cache (512 entries, check of the last-write time and size at most every 10 minutes, `''` for 10 minutes and one log warning after an error). It never calls `StorageHealth`. Verify with a test in `tests/ParentalControl.Tests` against `notepad.exe` (a ProductName), a temporary exe copy below a fake `steamapps\common\Test Game\` (the folder name wins), and a path that does not exist (`''`, no exception).
- [x] 2.4 Change `SessionProbeHost.Count` to call `AppNameLookup.Get` and pass the App Name and the canonical path to `AppUsageRepository.AddSeconds`; give `LiveActivities` the App Name. Keep the order after the probe locks. Verify that `ProbeSourceTests` stays green (update its search strings only if the call text changes), and with `scripts/vm-test.sh`.
- [x] 2.5 Change `UsageSummaryReader.ReadAppActivity` to read `app_activity_named` and fill `appName` and `exePath` (null for `''`), never a window title. Verify with a test in `ServerPairingChecks` that the upload of a day has the App Name and the path, and that no JSON property of the upload contains the window title of the test row.
- [x] 2.6 Change the dashboard of `WebServerHost` to the row of design D6 (`appName`, `exePath`, `windowTitle`, `ruleTarget`, `ruleCategory`; no `fileRuleCategory`). Verify with the PC side of the shared parity cases (`AdminApiParityChecks`) after task 4.1.
- [x] 2.7 Change the Telegram `/status` line of the PC (design D7) with `ParentTelegramTexts.Escape` on the App Name and the exe name. Verify with a test of the status text for "Active game" and "Markdown in an App Name".
- [x] 2.8 Add the "App Name" column to the App Usage DataGrid of the Admin app (`UserDetailView.xaml`, `UserDetailViewModel`). Verify with a build of `ParentalControl.Admin` (`dotnet build -p:EnableWindowsTargeting=true`) and the manual check 6.4.

## 3. Policy Server

- [x] 3.1 Change `UsageUploadCheck` to refuse an `AppName` over 128 characters and an `ExePath` over `MaxPathLength`; keep rows with null values in `UsageDayRow.Parse`. Verify with xUnit tests in `tests/ParentalControl.Server.Tests` (`ServerLimitsTests`) for "App Name too long", a path of 1025 characters, and "Summary of an older PC" (`dotnet test tests/ParentalControl.Server.Tests`).
- [x] 3.2 Change `AdminPolicyApi.Dashboard` to group by sid, exe name (ignore case) and App Name, keep the last non-null path, and return the row of design D6 with `windowTitle` null. Verify with tests in `DeviceDataTests` for "Generic exe on the Policy Server", two games with the same exe name, an older summary without App Names, and an App Name with markup returned as text.

## 4. Web admin and parity

- [x] 4.1 Change the shared parity cases (`tests/shared/AdminApiParity/admin-api-cases.json`) for the dashboard row of design D6. Verify that both hosts pass: the server side with `dotnet test tests/ParentalControl.Server.Tests`, the PC side with `scripts/vm-test.sh`.
- [x] 4.2 Change `api/types.ts`, `ActivityPanel.tsx` and `server/UsageCard.tsx`: the App Name first, the exe name in `<code>` next to it, the path as a `title` tooltip, the top-apps bar label with the App Name, the row key with the App Name, and `assign()` with `ruleTarget` (change the rule with the same match type and pattern, else create it). Add the German texts to `i18n/de.ts`. Verify with Vitest tests: an App Name is shown with the exe name, a row without an App Name shows the exe name only, an App Name with markup shows as text, and `assign()` sends a folder rule for a Steam row and a file rule for a row without a path (`npm test`, `npm run lint`, `npm run typecheck` in `web/admin`).

## 5. Docs

- [x] 5.1 Add a note to the release notes draft of the next release: the App Name, the new tables, and that a downgrade does not show the App Usage of the days with this version (design D3). Verify that the note is in the PR.

## 6. Checks on the test VMs

Run only one VM at a time. Before each run, check that the snapshot `test-base-net10` (VM 102) or `w11-base` (VM 103) exists, and roll back to it after a run that leaves the VM in a bad state. Use `Kid` as the Restricted User. Do not install this change on the child's PC.

- [x] 6.1 Run `scripts/vm-test.sh` on VM 102. Expected: `ALL ASSERTIONS PASSED` and green Domain tests.
- [x] 6.2 VM 102: install the build over v1.6.0 with App Usage rows of the day. Copy `TestGame.exe` to `C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe` and to `C:\Games\Other\Game_x64.exe`. `Kid` plays each for 3 minutes in front. Expected: the old rows of the day are still in the web admin; there are two rows `Game_x64.exe`, one with "Test Game" and one with the ProductName of `TestGame.exe` (or the exe name if it has none); the Steam row counts for Games; the path shows as a tooltip; the service log has no storage error and the time of the counted minutes is the same as the Category Usage.
- [x] 6.3 VM 102: in the web admin, assign the "Test Game" row to Video. Expected: a folder rule `C:\Program Files (x86)\Steam\steamapps\common\Test Game\` → Video; the next minute of the Steam copy counts for Video; the copy in `C:\Games\Other` keeps its category.
- [x] 6.4 VM 102: open the Admin app on the user `Kid`. Expected: the App Usage table has the column "App Name" with "Test Game".
- [ ] 6.5 VM 102: with the Telegram test bot, send `/status` while `Kid` plays the Steam copy. Expected: "Aktives Programm: Test Game (`Game_x64.exe`)".
- [x] 6.6 VM 103 (Windows 11): `Kid` uses Paint (a Store app; the Calculator counts as System and gets no row) for 2 minutes. Expected: the row shows the display name of the package ("Paint", from `resources.pri` because the service runs as SYSTEM) and not the package name `Microsoft.Paint`; assigning it makes a Package Rule; the measured time of the first lookup of a new exe is under 50 ms in the debug log (design D4).
- [x] 6.7 VM 103 in Server Mode with the Policy Server of the test run: play the Steam copy for 3 minutes and wait for the upload. Expected: the device dashboard on the server shows "Test Game" with `Game_x64.exe`, the usage card shows the App Name, and the stored summary (`GET /api/admin/devices/{id}/usage`) has `appName` and `exePath` but no window title.
- [x] 6.8 Record the run in `docs/test-runs/` in the style of the earlier records.

## Workflow follow-up

- After the shadow week and a release: check on the child's PC that `Game_x64.exe` shows as "Beach Buggy Racing 2" (or the folder name of its store client), and fill in the open question of design.md.
- `/opsx:archive` after group 6 is done.
