# app-identity: re-run of 6.3 and 6.6 (2026-12-02)

This run checks the tasks 6.3 and 6.6 of the change `app-identity` again (branch `feat/app-identity` at e63a716). Two commits after the run of 2026-12-01 (`2026-12-01-app-identity-vm.md`) change the checked behaviour:

- ae65ff2: "assign a category" in the web admin targets the file-name rule that decides first, then the package, then the game folder, then the file (`AppRuleTarget.For`).
- 4143da7: `AppNameLookup.PackageDisplayName` also tries `SHLoadIndirectString` with `@{<package folder>\resources.pri?<URI>}`, because the full-package-name form fails as SYSTEM (0x80073B37).

Result:

- 6.3 passes on VM 102. The folder rule, the Video minutes and the category of the `C:\Games\Other` copy are as expected. The new case of ae65ff2 also passes: with a file-name rule `Game_x64.exe`, an assign changes that rule and adds no rule.
- 6.6 passes on VM 103. The service shows "Paint", not "Microsoft.Paint". The first lookup took 23.2 ms. The assign changes the Package Rule `Microsoft.Paint_8wekyb3d8bbwe`. This closes the defect of the run of 2026-12-01.

The run found no violation of the hard rule. The service closed no program of `Kid`. It closed only one Blocked Start of Edge at the first sign-in of `Kid` on VM 102 (10:10:35). The test operator (`nick`) ended the test games with `taskkill` between the steps (10:19:53 and about 10:25 on VM 102). The rollback of VM 103 stopped Paint with the VM.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VMs | VM 103 was stopped. VM 102 rolled back to `test-base-net10` and started at 10:06:58. After the checks on VM 102, VM 102 rolled back to `test-base-net10` and stopped at 10:25:28. Then VM 103 rolled back to `w11-base` and started at 10:25:37. |
| Branch build | `feat/app-identity` at e63a716, copied with the `tar` step of `scripts/vm-test.sh` (without the test run). `scripts/vm/guest/deploy.ps1` installed the build (VmTest, framework-dependent) on a clean snapshot: VM 102 at 10:09, VM 103 at 10:27. No v1.6.0 step. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`). The web admin sign-in used `VmTool totp setup` and `VmTool totp code`. |
| Breaks | The default Break Rule 45/10 of `Kid` was turned off in the web admin: 10:13:48 on VM 102, 10:29:17 on VM 103. |
| Test games | `TestGame` published as one framework-dependent file (`-p:PublishSingleFile=true -r win-x64`). Copies: `C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe` and `C:\Games\Other\Game_x64.exe`. ProductName and FileDescription of each copy: "TestGame". Each copy started as `Kid` through a scheduled task with `/ru Kid /it` and the argument `sound=off`. `front.ps1` brought it to the front. Only one copy ran at a time. |
| Rules before the run | The default folder rule `C:\Program Files (x86)\Steam\steamapps\common\` → Games and the default Package Rule 36 `Microsoft.Paint_8wekyb3d8bbwe` → Creative exist. No file-name rule `Game_x64.exe` and no file-name rule `mspaint.exe` exist. No folder rule for `C:\Games\`, so `C:\Games\Other` is not below a game library folder and counts for Unknown. |
| Web admin | An SSH tunnel from the Mac to `127.0.0.1:5050` on the VM, and the web admin in Playwright on the Mac. |
| Console | `Kid` signed in on the Proxmox console with a temporary password (`net user`, kept only in the scratchpad). The rollback restores the password. |
| After the run | VM 103 rolled back to `w11-base` and stopped at 10:34:47. VM 102 and VM 103 are stopped. |

## Results

| Task | Time | Result |
|---|---|---|
| 6.3 Assign the "Test Game" row (VM 102) | 10:14–10:25 | PASS. See "6.3". |
| 6.6 Store app on Windows 11 (VM 103) | 10:29–10:34 | PASS. See "6.6". |

### 6.3

Part 1: the folder rule.

1. `Kid` signed in at about 10:12. The Steam copy was in front from 10:14:11. The log: `App Name lookup of C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe: Test Game in 0.0 ms`.
2. At 10:17:13 the Category Usage was Games 3. The App Usage row: `Game_x64.exe | Test Game | C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe | 3`. The category list of the row showed "(keine eigene Regel)".
3. At 10:17:21 the run selected "Video" in the category list of the row "Test Game (Game_x64.exe)". The log: `Web Admin added App Rule 37: "Folder" C:\Program Files (x86)\Steam\steamapps\common\Test Game\ -> "Video", blocked false`. `app_rules` had rule 37 `folder | C:\Program Files (x86)\Steam\steamapps\common\Test Game\ | Video`, with a `\` at the end.
4. The next minutes counted for Video: at 10:19:47 the Category Usage was Games 3 and Video 2.
5. At 10:19:53 the operator ended the Steam copy. The `C:\Games\Other` copy was in front from 10:20:03 (`App Name lookup of C:\Games\Other\Game_x64.exe: TestGame in 0.2 ms`). At 10:22:33 the Category Usage was Games 3, Video 2 and Unknown 2. So the copy kept its category Unknown. The App Usage had the Steam row with 5 minutes and the row `Game_x64.exe | TestGame | C:\Games\Other\Game_x64.exe | 2`.

![The "Test Game" row after the assign to Video](img/2026-12-02-app-identity-vm102-folder-rule.png)

Part 2: a file-name rule that decides (ae65ff2). The `C:\Games\Other` copy stayed in front.

1. At 10:22:41 the run added a file-name rule on the rules form of the web admin: `Game_x64.exe` → Lernen. The log: `Web Admin added App Rule 38: "File" Game_x64.exe -> "Study", blocked false`. The rule count went from 37 to 38.
2. The category list of each `Game_x64.exe` row then showed "Lernen", the category of rule 38. The Steam row too, because a file-name rule decides before a folder rule. This is correct behaviour, not a defect: with rule 38, each `Game_x64.exe` counts for the category of rule 38.
3. At 10:22:56 the run selected "Kreativ" in the row "TestGame (Game_x64.exe)" (`C:\Games\Other`). The log: `Web Admin changed App Rule 38: "File" Game_x64.exe -> "Creative", blocked unchanged`. No new rule: the count stayed 38.
4. At 10:23:09 the run selected "Soziale Medien" in the row "Test Game (Game_x64.exe)" (the Steam copy, below a game library folder). The log: `Web Admin changed App Rule 38: "File" Game_x64.exe -> "Social", blocked unchanged`. Rule 37 stayed `folder | … \Test Game\ | Video`. The count stayed 38. Both rows then showed "Soziale Medien".
5. At 10:25:12 the Category Usage was Games 3, Video 2, Unknown 2 and Social 2. The next minutes of the copy in front counted for Social. Study and Creative show no minute: these rule states lasted about 15 s (Study) and 13 s (Creative).

Only step 4 of part 2 tests the fix of ae65ff2. The `C:\Games\Other` row is not below a game library folder, so its target was already the file-name rule `Game_x64.exe` before ae65ff2, and step 3 gives the same result with or without the fix. The Steam row is below a game library folder: before ae65ff2 its target was the folder rule 37.

![Both rows after the assign through the file-name rule](img/2026-12-02-app-identity-vm102-file-rule.png)

### 6.6

1. VM 103 (Windows 11, de-DE). `Kid` signed in at about 10:28:30. Paint started at 10:29:26 (`explorer.exe shell:AppsFolder\Microsoft.Paint_8wekyb3d8bbwe!App`, as `Kid`) and was in front from 10:29:28.
2. The log: `App Name lookup of C:\Program Files\WindowsApps\Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe: Paint in 23.2 ms`. The App Name is the English default name from `resources.pri`, as expected for SYSTEM. The other first lookup on VM 103 took 2.6 ms (`explorer.exe`). Each first lookup took less than 50 ms (design D4).
3. At 10:32:28 the Category Usage was Creative 2. The row: `mspaint.exe | Paint | C:\Program Files\WindowsApps\Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe | 2`.
4. The web admin showed "Paint" with `mspaint.exe`, not "Microsoft.Paint". The `title` of the program cell was "Pfad: C:\Program Files\WindowsApps\Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe". The category list showed "Kreativ", the category of the Package Rule 36.
5. At 10:32:43 the run selected "Spiele". The log: `Web Admin changed App Rule 36: "Package" Microsoft.Paint_8wekyb3d8bbwe -> "Games", blocked unchanged`. No new rule: the count stayed 36. At 10:34:31 the Category Usage was Creative 3 and Games 1.

![Paint row on VM 103](img/2026-12-02-app-identity-vm103-paint.png)

## Findings

- **Start error on both VMs.** At the first start of the service on a clean snapshot, the log has `ERR Could not write the Control Time Zone W. Europe Standard Time` (VM 102 at 10:09:24, VM 103 at 10:27:16). The run of 2026-12-01 saw it on VM 103 only. It is not part of this change.
- **Log encoding.** In the console output of `Get-Content` over SSH, the "®" of a ProductName shows as other characters. The database values are correct.

## Not run

- 6.5 (Telegram `/status`): not part of this run.
- The child's PC.
