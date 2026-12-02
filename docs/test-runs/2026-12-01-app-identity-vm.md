# app-identity on VM 102 and VM 103 (2026-12-01)

This run checks the manual tasks 6.2 to 6.8 and the open task 2.8 of the change `app-identity` (PR #127, branch `feat/app-identity` at 154c19f). The task list of the change is `openspec/changes/app-identity/tasks.md`.

Result:

- 6.2, 6.3, 6.4 (and with it 2.8) and 6.7 pass.
- 6.6 fails. The service shows the package name `Microsoft.Paint`, not the display name "Paint". The lookup time and the Package Rule pass. See "Defect".
- 6.5 was not run: no Telegram test bot was usable.
- 6.1 was not part of this run.

The run found no violation of the hard rule. The service closed no program of `Kid`. It closed only Blocked Starts of Edge at the first sign-in of `Kid` on VM 102 (v1.6.0). The test operator (`nick`) ended the test games with `taskkill` between the steps.

All times are local time (CET, UTC+1). The Mac and the VMs had the same clock within 1 s.

## Setup

| Item | Value |
|---|---|
| VM 102 | Windows 10 22H2. Rolled back to `test-base-net10` and started at 16:08. VM 103 was stopped. |
| v1.6.0 | `ParentalControlSetup.exe` from the release v1.6.0 of the fork. The SHA-256 (`7fd29f76…5d83b8`) was equal to the published `.sha256`. Silent install as `nick` at 16:09:14–16:09:39 ("Installation process succeeded"). |
| Branch build | `feat/app-identity` at 154c19f, copied with the `tar` step of `scripts/vm-test.sh` (without the test run). On VM 102 the service was stopped at 16:20:58, the four program folders of v1.6.0 (`service`, `agent`, `admin`, `probe`) were deleted, and `scripts/vm/guest/deploy.ps1` installed the build (VmTest, framework-dependent) into the same folders. The data folder `C:\ProgramData\ParentalControl` stayed. The service ran again at 16:21:39. The VM has no Inno Setup, so the run did not build the installer. On VM 103 `deploy.ps1` installed the same build on a clean `w11-base`. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`). `VmTool` was built from the branch, but it does not call `DatabaseManager.Initialize`. Before the upgrade, the database had no `app_usage_named` and no `app_activity_named` table, and no `app_usage_named_copied` row. |
| Breaks | The default Break Rule 45/10 of `Kid` was turned off in the web admin (16:22:43 on VM 102), before 45 minutes of use. |
| Test games | `TestGame` published as one framework-dependent file (`-p:PublishSingleFile=true -r win-x64`), so that a copy with a new name runs. Copies: `C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe` and `C:\Games\Other\Game_x64.exe`. ProductName and FileDescription of each copy: "TestGame". For the v1.6.0 step: `C:\Games\TestGame\TestGame.exe` (normal publish). No folder rule for `C:\Games\`, so `C:\Games\…` counts for Unknown. The default folder rule `C:\Program Files (x86)\Steam\steamapps\common\` → Games exists. |
| Web admin | An SSH tunnel from the Mac to `127.0.0.1:5050` on the VM, and the web admin in Playwright on the Mac. The sign-in used `VmTool totp setup` and `VmTool totp code`. |
| Console | `Kid` and `nick` signed in on the Proxmox console with temporary passwords (`net user`, kept only in the scratchpad). The rollback restores the passwords. |
| Policy Server (6.7) | A throwaway server: the image built from the same tree (`docker build -f deploy/server/Dockerfile`), run in Docker on the Mac with its own volume, port 8443, self-signed certificate. VM 103 used the LAN address of the Mac. The server on LXC 221 was not used. The Setup Token from `docker logs`, the TOTP setup and the Pairing Code through the API with a Python script (HMAC-SHA1). |
| After the run | VM 102 rolled back to `test-base-net10` at 16:38 and stopped. VM 103 rolled back to `w11-base` at 16:59 and stopped. The container, its volume and the test image were removed at 16:59. |

## Results

| Task | Time | Result |
|---|---|---|
| 6.2 Install over v1.6.0 | 16:09–16:29 | PASS. See "6.2". |
| 6.3 Assign the "Test Game" row | 16:29–16:36 | PASS. See "6.3". |
| 6.4 Admin app (and 2.8) | 16:37–16:38 | PASS. The App Usage table of `Kid` has the column "App Name" before "Process Name". The rows: "Test Game" / `Game_x64.exe` (7 min), "TestGame" / `Game_x64.exe` (6 min), and an empty App Name / `TestGame.exe` (7 min, the row of v1.6.0). `deploy.ps1` built `ParentalControl.Admin` from the branch without errors. |
| 6.5 Telegram `/status` | — | NOT RUN. No Telegram test bot was usable: the bot token was not available to this run, and the parent chat must send `/start` to the test bot again (#13). The unit tests of task 2.7 are the only check of the text. |
| 6.6 Store app on Windows 11 | 16:42–16:48 | FAIL for the display name. PASS for the lookup time and the Package Rule. See "6.6" and "Defect". |
| 6.7 Server Mode | 16:48–16:58 | PASS. See "6.7". |
| 6.8 Record | — | This file. |

### 6.2

1. v1.6.0: `Kid` signed in at 16:11:40. `TestGame.exe` was in front from 16:13:29. At 16:20:53 the database had one App Usage row `TestGame.exe` (window title "TestGame.exe (pid 9596)", 7 minutes), one App Activity row (hour 16, 7 minutes) and Unknown 7.
2. The branch build started at 16:21:39. The copy ran one time (`app_usage_named_copied` = 2026-12-01T15:21:39Z). `app_usage_named` and `app_activity_named` had the old row with an empty App Name and an empty path, 7 minutes. The old tables stayed.
3. The service log has a lookup line for each new exe:
   - 16:21:44.087 `App Name lookup of C:\Games\TestGame\TestGame.exe:  in 2.9 ms` (empty: the ProductName "TestGame" is equal to the file name without `.exe`, so the resolver skips it)
   - 16:22:06.814 `App Name lookup of C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe: Test Game in 0.0 ms`
   - 16:25:48.220 `App Name lookup of C:\Games\Other\Game_x64.exe: TestGame in 0.2 ms`
4. The Steam copy was in front from 16:22:06 to 16:25:40, then the `C:\Games\Other` copy from 16:25:48 to 16:29:58.
5. At 16:29:23 the database had:

   | Exe name | App Name | Path | Minutes |
   |---|---|---|---|
   | `TestGame.exe` | (none) | (none) | 7 |
   | `Game_x64.exe` | Test Game | `C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe` | 3 |
   | `Game_x64.exe` | TestGame | `C:\Games\Other\Game_x64.exe` | 3 |

   The Category Usage was Games 3 (the Steam copy only) and Unknown 10 (7 + 3). The sum of the App Usage (13 minutes) was equal to the sum of the Category Usage (13 minutes).
6. The web admin showed the old row and the two `Game_x64.exe` rows (screenshot below). Each row shows the App Name first and the exe name in `<code>` next to it. The `title` of the program cell was "Pfad: C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe", "Pfad: C:\Games\Other\Game_x64.exe", and "Pfad unbekannt" for the old row. The top-apps bar had "Test Game (Game_x64.exe): 3 Min. (23%)" and "TestGame (Game_x64.exe): 3 Min. (23%)".
7. The service log from 16:21 to 16:38 has no storage error, no error and no warning except "The admin sign-in is not set up" at the start.

![Web admin on VM 102 after the upgrade](img/2026-12-01-app-identity-vm102-usage.png)

### 6.3

1. The Steam copy was in front again from 16:29:58.
2. At 16:30:01 the run selected "Video" in the category list of the row "Test Game (Game_x64.exe)". The log: `Web Admin added App Rule 37: "Folder" C:\Program Files (x86)\Steam\steamapps\common\Test Game\ -> "Video", blocked false`. `app_rules` had rule 37 `folder | C:\Program Files (x86)\Steam\steamapps\common\Test Game\ | Video`, with the trailing `\`.
3. The next minutes counted for Video: Video 2 at 16:32:44 and Video 3 at 16:33:30. Games stayed 3.
4. The `C:\Games\Other` copy was in front from 16:33:47. At 16:36:04 Unknown went from 11 to 14, and Video and Games did not change. So the copy kept its category Unknown.
5. At 16:36:04 the App Usage had 7 + 7 + 6 = 20 minutes, and the Category Usage had Games 3 + Video 3 + Unknown 14 = 20 minutes. At 16:33:30 the two sums were 18 and 17. The difference came from the seconds of the minute of the rule change: they went partly to Games and partly to Video, and each category rounds its own seconds. The next minute made the sums equal again.

### 6.6

1. VM 103 (Windows 11, de-DE). `Kid` signed in at 16:41:36. The Calculator ("Rechner") was in front from 16:42:56. The Calculator has the default Package Rule → System, so the service counts no time for it and writes no App Usage row. The live activity showed `ApplicationFrameHost.exe — Rechner`. So the run used Paint (default Package Rule → Creative).
2. Paint started at 16:46:36 (`shell:AppsFolder\Microsoft.Paint_8wekyb3d8bbwe!App`) and was in front from 16:46:38.
3. Lookup time: `App Name lookup of C:\Program Files\WindowsApps\Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe: Microsoft.Paint in 18.7 ms`. The other first lookups on VM 103 took 12.2 ms (`explorer.exe`), 0.3 ms, 0.4 ms and 0.0 ms. On VM 102 the slowest first lookup took 2.9 ms. Each first lookup took less than 50 ms (design D4). PASS.
4. The row: `mspaint.exe | Microsoft.Paint | C:\Program Files\WindowsApps\Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe`. The web admin showed "Microsoft.Paint" with `mspaint.exe`. This is the fallback `StorePackage.NameOf`, the package name. Expected: "Paint". FAIL.
5. The category list of the row showed "Kreativ", the category of the existing Package Rule (`ruleCategory`). At 16:48:27 the run selected "Spiele". The log: `Web Admin changed App Rule 36: "Package" Microsoft.Paint_8wekyb3d8bbwe -> "Games", blocked unchanged`. No new rule was made. The next Paint minutes counted for Games. PASS.

![Paint row on VM 103](img/2026-12-01-app-identity-vm103-paint.png)

### 6.7

1. 16:51–16:52: `nick` signed in on the console and paired VM 103 with the throwaway server in the Admin app ("Connect to server", the address and the Pairing Code through the clipboard of the console session). The TLS fingerprint (`67X2RTBW …`) and the fingerprint of the Server Signing Key (`YNGM5XFM …`) in the dialogs were equal to the server log. "This PC is now connected to the server … (revision 1)." 16:52:45 "Server Mode: the sync with https://… starts".
2. `Kid` unlocked again. The Steam copy was in front from 16:53:53 (`App Name lookup … Game_x64.exe: Test Game in 0.0 ms`). At 16:57:34 the PC had 3 minutes for "Test Game".
3. The server received the summary at 16:57:46. `GET /api/admin/devices/{id}/usage` gave in `appActivity`: `{"processName":"Game_x64.exe","hour":16,"minutes":3,"appName":"Test Game","exePath":"C:\\Program Files (x86)\\Steam\\steamapps\\common\\Test Game\\Game_x64.exe"}` and the Paint item. The stored summary has no `windowTitle` key and no window title: no "(pid", no "Unbenannt".
4. The device dashboard (`GET /api/admin/devices/{id}/dashboard`) gave the row `appName` "Test Game", `processName` `Game_x64.exe`, `windowTitle` null, `ruleTarget` folder `C:\Program Files (x86)\Steam\steamapps\common\Test Game\`. The server web admin showed "Test Game" with `Game_x64.exe` in the App Usage and in the usage card ("Programme: Test Game Game_x64.exe 3 Min."), and the path as a tooltip.

![Usage card on the Policy Server](img/2026-12-01-app-identity-server-usage-card.png)

![App Usage on the Policy Server](img/2026-12-01-app-identity-server-dashboard.png)

### 6.4

![Admin app on VM 102: the column "App Name"](img/2026-12-01-app-identity-vm102-admin-app.png)

## Defect

**The display name of a Store package does not resolve in the service (task 6.6).** The service runs as LocalSystem. `SHLoadIndirectString` with the package form `@{<PackageFullName>?<ms-resource URI>}` fails for SYSTEM, so `AppNameLookup` uses the fallback `StorePackage.NameOf` and the row shows "Microsoft.Paint". The run checked the call on VM 103 with a test script, as `nick` and as SYSTEM (a scheduled task):

| Source string | As `nick` | As SYSTEM |
|---|---|---|
| `@{Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe?ms-resource:AppDisplayName}` | 0x80073B17, empty | 0x80073B37, empty |
| `@{Microsoft.Paint_…?ms-resource://Microsoft.Paint/Resources/AppDisplayName}` | 0, "Paint" | 0x80073B37, empty |
| `@{Microsoft.WindowsCalculator_11.2502.2.0_x64__8wekyb3d8bbwe?ms-resource://Microsoft.WindowsCalculator/Resources/AppStoreName}` | 0, "Windows-Rechner" | 0x80073B37, empty |
| `@{C:\Program Files\WindowsApps\Microsoft.Paint_…\resources.pri?ms-resource://Microsoft.Paint/Resources/AppDisplayName}` | not tried | 0, "Paint" |
| `@{C:\Program Files\WindowsApps\Microsoft.WindowsCalculator_…\resources.pri?ms-resource://Microsoft.WindowsCalculator/Resources/AppStoreName}` | not tried | 0, "Windows Calculator" |

The manifest values are `ms-resource:AppDisplayName` (Paint) and `ms-resource:AppStoreName` (Calculator). The full form of the URI (design D4) works for a user, but not for SYSTEM. The packages are registered for the users, not for SYSTEM. The cause is not confirmed further. The form with the path of `resources.pri` worked as SYSTEM, but it gave the English text, not the German text of the user. The design and the unit tests do not cover a run as SYSTEM. The run did not change the code.

## Findings

- **Calculator counts no App Usage.** A program in the category System counts no time, so it has no App Usage row. The default Package Rules put the Calculator, Notepad, Terminal, Widgets, Snipping Tool and Clock in System. A check of the App Name of these apps needs another category first. The live activity of the Calculator shows `ApplicationFrameHost.exe`, the frame of the window, with the App Name "Microsoft® Windows® Operating System". This is the behaviour before this change.
- **An exe with its own name as the ProductName has no App Name.** `TestGame.exe` (ProductName "TestGame") has no App Name. A copy with another file name (`Game_x64.exe`) shows "TestGame". This agrees with the skip rule of design D2.
- **The rows of the old version.** The copied row of v1.6.0 has no App Name and no path. The web admin shows "Pfad unbekannt" for it. This agrees with design D3.
- **Start error on VM 103.** At the first start of the service on a clean VM 103, the log has `ERR Could not write the Control Time Zone` with `DataFolderUnsafeException` (16:40:35). The service set the zone 1 s before. This is the start order of the installer record of 2026-11-28 (there a warning), not this change.
- **Log encoding.** In the console output of `Get-Content`, the "®" of a ProductName shows as other characters. The database values are correct.

## Not run

- 6.5: no usable Telegram test bot (see above).
- 6.1 (`scripts/vm-test.sh`): not part of this run.
- An install with the installer of the branch. The VM has no Inno Setup. `deploy.ps1` replaced the program files over the data of v1.6.0.
- 6.4 on Windows 11.
- The child's PC.
