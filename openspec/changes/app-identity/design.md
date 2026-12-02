# Design

## Context

See proposal.md for the motivation. The current state:

- `SessionProbeHost.Count` knows the full exe path of the counted Foreground Window (`CountedProcess.ExePath`, from `QueryFullProcessImageNameW` in `ProcessControl.ReadSampleEntry`). The App Usage write passes only `WindowsPath.GetFileName(shown.ExePath)` and the window title to `AppUsageRepository.AddSeconds`. `LiveActivities` keeps the file name and the title.
- `app_usage` (`UNIQUE(user_id, date, process_name)`, last window title wins) and `app_activity_hourly` (`UNIQUE(user_id, date, hour, process_name)`) are keyed by the file name only. Both use `INSERT … ON CONFLICT(<that key>)`.
- `UsageSummaryReader` uploads `app_activity_hourly` as `AppActivityHour(processName, hour, minutes)`. It leaves out `app_usage` and so the window titles. The Policy Server keeps each day summary as JSON (`usage_days.summary`) and builds the dashboard from it (`AdminPolicyApi.Dashboard`, `windowTitle = null`). There is no server table for app activity.
- `PolicyJson` ignores unknown properties, and an optional constructor parameter with a default is not required. So a new optional field in the upload is compatible in both directions.
- The web admin `ActivityPanel` makes a file-name rule from a row (`exeFileName(app.processName)`). The dashboard row has `fileRuleCategory`, the category of a file-name rule with that name.
- No code reads exe version information or a package manifest today. `StorePackage.TryGetFamilyName` parses the package folder below WindowsApps. `CategoryDefaults` knows the Steam, Epic and Riot folders.

## Goals / Non-Goals

**Goals:**
- A row per app, not per exe name, in the App Usage and the App Activity, on the PC and on the Policy Server.
- A readable App Name from the most trusted source that has one.
- A category assignment from a row that matches only that app when the path allows it.
- No risk for the counting, the limits and the locks: a failed or slow lookup only loses the App Name.

**Non-Goals:**
- An App Name for Blocked Starts, the Grace Requests or the Parent Alerts.
- Any use of the window title outside the PC.
- A server-side app catalog or an LLM classification.

## Decisions

### D1. A row is keyed by the exe name and the App Name

New rows are unique per `(user_id, date, process_name, app_name)` (and `hour` for the App Activity). The App Name is `''` when there is none. Each row keeps the last `exe_path` and, in the day table, the last `window_title`.

Alternatives:
- *App Name as a display column only, key unchanged.* Rejected: two games with `Game_x64.exe` still merge, and the row has one name for two games.
- *Key by the full exe path.* Rejected: many apps change their path at an update (Roblox `Versions\version-<hash>\`, launchers with a version folder). One app would split into several rows on the day of an update. The App Name is stable over an update.

Two different apps with the same exe name and no App Name still share a row. This is the behaviour of today and is rare after D2.

### D2. The sources of the App Name and their order

A pure Domain class `AppNameResolver` (no WinAPI) takes the canonical exe path, the WindowsApps folder, the known folders, and two callbacks for the I/O (package display name, version information). It returns the first usable value of:

1. **Store package.** `StorePackage.TryGetFamilyName` decides if the path is below the WindowsApps folder. The package full name is the first folder below WindowsApps. The service reads `<package folder>\AppxManifest.xml` and takes `Package/Properties/DisplayName`. If the value starts with `ms-resource:`, the service resolves it with `SHLoadIndirectString` (shlwapi.dll) and the source string `@{<PackageFullName>?<ms-resource URI>}`. It tries the URI as the manifest gives it, then the full form `ms-resource://<Identity Name>/Resources/<key>`, because a bare key (for example `ms-resource:AppStoreName`) often resolves only in the full form. The service runs as SYSTEM, and as SYSTEM the source string with the full name fails (`0x80073B37`, check 6.6 on VM 103). So the service then tries the two URIs with the source string `@{<package folder>\resources.pri?<URI>}`. This form works as SYSTEM and gives the name in the default language of the package (for example "Paint", not a German name). If all fail, the value is the Name part of the family name (`StorePackage.NameOf`). The XML reader has DTD processing off and no resolver.
2. **Game library folder.** The first folder below one of: any `\steamapps\common\` segment (Steam libraries on any drive); `<ProgramFiles>\Epic Games\` and `<ProgramFilesX86>\Epic Games\`; `<SystemDrive>\Riot Games\`; `<drive>:\XboxGames\`. Example: `…\steamapps\common\Beach Buggy Racing 2\Game_x64.exe` → "Beach Buggy Racing 2".
3. **Version information.** `System.Diagnostics.FileVersionInfo.GetVersionInfo(path)` (it calls `GetFileVersionInfoSizeEx`, `GetFileVersionInfoEx` and `VerQueryValue` of version.dll): `ProductName`, then `FileDescription`.
4. Else `''`.

The resolver skips a candidate that is empty, white space, or equal (ignoring case) to the file name without `.exe` (for example a ProductName "Game_x64"). It removes control characters (`char.IsControl`, and the bidi controls U+202A–U+202E and U+2066–U+2069), trims, and cuts to 128 characters.

Why this order: sources 1 and 2 come from folders that a standard account cannot write (WindowsApps, Program Files) or from the install folder name of a store client. So the child cannot easily choose them. Source 3 is in the exe file, so any exe that the child can run from its profile can claim any name. This is acceptable because the App Name is cosmetic (spec "The App Name is cosmetic"), and the admin pages always show the exe name and the path with it. A Steam library on a second drive can be writable by the child. The same argument applies to it.

The service resolves the known folders as `CategoryDefaults` does. The Policy Server needs the game folder and the package for the rule target (D6) and uses the fixed 64-bit defaults (`C:\Program Files`, `C:\Program Files (x86)`, `C:\`, `C:\Program Files\WindowsApps`), as its dashboard already does for the WindowsApps folder.

### D3. Two new tables, the old tables stay

New tables in `DatabaseManager.Initialize`:

```sql
CREATE TABLE IF NOT EXISTS app_usage_named (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    date TEXT NOT NULL,
    process_name TEXT NOT NULL COLLATE NOCASE,
    app_name TEXT NOT NULL DEFAULT '',
    exe_path TEXT NOT NULL DEFAULT '',
    window_title TEXT NOT NULL DEFAULT '',
    minutes INTEGER NOT NULL DEFAULT 0,
    UNIQUE(user_id, date, process_name, app_name),
    FOREIGN KEY (user_id) REFERENCES users(id)
);
CREATE TABLE IF NOT EXISTS app_activity_named (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    user_id INTEGER NOT NULL,
    date TEXT NOT NULL,
    hour INTEGER NOT NULL,
    process_name TEXT NOT NULL COLLATE NOCASE,
    app_name TEXT NOT NULL DEFAULT '',
    exe_path TEXT NOT NULL DEFAULT '',
    minutes INTEGER NOT NULL DEFAULT 0,
    UNIQUE(user_id, date, hour, process_name, app_name),
    FOREIGN KEY (user_id) REFERENCES users(id)
);
```

Plus an index on `(user_id, date)` for each. After the existing repair of the inflated rows, a one-time copy runs in one transaction: `INSERT INTO app_usage_named (user_id, date, process_name, window_title, minutes) SELECT … FROM app_usage` and the same for the hourly table, with `ON CONFLICT DO UPDATE SET minutes = minutes + excluded.minutes`, because NOCASE can merge rows that differ only in case. A row `app_usage_named_copied` in `app_settings` marks the copy as done. The mark and the copy are in one `BEGIN IMMEDIATE` transaction: the mark goes in first with `INSERT OR IGNORE`, and the copy runs only if that insert added the row. So two processes that start at the same time (the Admin app and the service at install) copy one time, and the second one does not fail on the primary key of `app_settings`.

All writers and readers use the new tables. Retention (`DeleteOlderThan`) and the user delete (`UserRepository.DeleteBySid`) delete from the old and the new tables. The old tables become empty after 30 days.

Alternative: *rebuild `app_usage` and `app_activity_hourly` with the new key* (the pattern of `RebuildForPackageRulesIfNeeded`). Rejected: after a downgrade, the old service runs `ON CONFLICT(user_id, date, process_name)` against a table without that unique key. SQLite refuses the statement, each App Usage write fails, and `StorageHealth.ReportFailure` counts the failures toward a Storage Lockdown. With new tables, an old service keeps its working tables and only misses the rows of the days with the new version.

### D4. The write path in `SessionProbeHost`

At the App Usage write (after the probe locks, as `ProbeSourceTests` requires), the service calls `AppNameLookup.Get(shown.ExePath)` and passes the file name, the App Name, the canonical path and the title to `AppUsageRepository.AddSeconds`. The accumulator key becomes `(userId, processName.ToLowerInvariant(), appName)`. `LiveActivities` gets the App Name as a fourth value.

`AppNameLookup` (service, Windows) holds the I/O callbacks of D2 and a cache. The cache policy is a pure Domain class `AppNameCache` (I/O callbacks and a `TimeProvider`), so xUnit tests on the Mac check it: key = canonical path (ignore case), value = App Name, last-write time and size of the file, and the time of the last check. It checks the file's last-write time and size at most every 10 minutes. It reads again only if they changed. At most 512 entries; the oldest entry goes first. A lookup with a read error keeps its result for 10 minutes and then reads again, and writes one warning to the log for each path. The result is `''` if the failed source was the last one; else it is the value of a later source, because a failed read only skips its source (spec "The App Name lookup is safe"). It never calls `StorageHealth`. The call in `SessionProbeHost` is outside `StorageHealth.TryWrite`, and each lookup that reads the exe logs its time at the Information level (the minimum level of the service log) for the 50 ms check.

The first lookup of a path runs on the sample thread. It reads one small file (the version resource or the manifest). If a measurement on the test VM shows more than 50 ms for one lookup, the apply moves the read to a background task. Until the read is done, the row uses the folder or package source only, which does not need I/O.

### D5. The upload carries the App Name and the path, never the title

```csharp
public sealed record AppActivityHour(
    [property: JsonPropertyName("processName")] string ProcessName,
    [property: JsonPropertyName("hour")] int Hour,
    [property: JsonPropertyName("minutes")] int Minutes,
    [property: JsonPropertyName("appName")] string? AppName = null,
    [property: JsonPropertyName("exePath")] string? ExePath = null);
```

`UsageSummaryReader.ReadAppActivity` reads `app_activity_named` and sends `appName` (null for `''`) and `exePath` (null for `''`) through `AppActivityHour.ForUpload`: a path over `AppActivityHour.MaxExePathLength` (1024) goes up as null, and an App Name over `AppActivityHour.MaxAppNameLength` (128) is cut. One value over a limit would refuse the whole upload, and the PC would send the same batch again and again. It still never reads a window title. `UsageUploadCheck` refuses an `AppName` over 128 characters and an `ExePath` over `MaxPathLength` (1024); both limits are the shared constants of `AppActivityHour`. `UsageDayRow.Parse` keeps the rows with a null App Name.

The upload goes from the device to the server, so the `policy_requires` guard of ADR 0017 is not needed. That guard protects a Policy Revision from an old PC. An old server ignores the two fields. A new server reads an old PC's summary with null values.

### D6. The dashboard rows and the rule target

Both hosts return the same `appUsage` item: `{ userId, username, processName, appName, exePath, windowTitle, minutes, percentage, ruleTarget, ruleCategory }`.

- `appName`: `string | null`. `exePath`: the last path, `string | null`. `windowTitle`: the last title on the PC, always null on the server.
- `ruleTarget`: `{ matchType: "package" | "folder" | "file", pattern }` from a pure Domain function `AppRuleTarget.For(processName, exePath, folders, rules)`. `CategoryResolver` applies a file-name rule before a Package Rule and before a folder rule. So if a file-name rule matches the exe name of the row (stored pattern, ignoring case; of two such rules the lowest id, as in the resolver), the target is that file rule: it decides the category, and a new Package Rule or folder rule would have no effect. Examples: the default file rule `Minecraft.Windows.exe` → Games, and an older file rule `Game_x64.exe`. Else the function returns the Package Family Name for a path below WindowsApps, the game folder (D2 source 2, with a trailing `\`) for a path below a game library folder, and else the file name, with `.exe` added if it has none (as `CategoryResolver.ResolveFileName` and the web admin did before). The game folder comes from the same Domain function `GameLibrary.TryGetGameFolder` as the App Name, so the two cannot disagree. The known folders are a record `AppFolders`; the Policy Server uses `AppFolders.Defaults`. The rules are the rules of the PC on each host (`CategoryConfigCache.Current.Rules` on the PC, the rules of the device on the server); the parameter is required, so that a caller cannot skip the deciding file rule.
- `ruleCategory`: the category of the target rule if it exists (exactly that match type and pattern; of two such rules the lowest id), else null. So the row shows the category that the resolver gives the exe. It replaces `fileRuleCategory`. Both hosts and the SPA change together, because each host serves its own SPA.

The PC groups the rows by `(user_id, process_name, app_name)` over the range. The server groups by `(sid, processName ignoring case, appName ?? "")` and keeps the last non-null `exePath`. The top-apps bar and the hourly timeline use the same rows.

`ActivityPanel.assign()` sends the `ruleTarget` to the existing rule routes: it changes the rule if one with that match type and pattern exists, and else creates it. For a target that is a deciding file rule, the assign so changes that file rule (a PUT without `blocked` keeps its block). The rule routes already check each match type, so no route changes. `UsageCard` (server) groups `summary.appActivity` by `processName` and `appName` and shows the App Name before the exe name.

The shared parity cases in `tests/shared/AdminApiParity/admin-api-cases.json` get the new keys and lose `fileRuleCategory`.

### D7. Telegram `/status` on the PC and the Admin app

`/status` writes `🎮 Aktives Programm: <App Name> (`<exe>`)` with `ParentTelegramTexts.Escape` on both values, or the line of today when there is no App Name. The line is the pure function `ParentTelegramTexts.ActiveProgram`, so an xUnit test checks it. The Admin app (WPF) gets an "App Name" column before "Process Name" in its App Usage DataGrid (English, as the rest of the Admin app).

### D8. Vocabulary

`GLOSSARY.md` gets **App Name**: the display name of a counted exe, from its Store package, its game library folder or its version information; cosmetic and untrusted; it never matches a rule. It also gets **App Usage**: the minutes of a Restricted User for one exe name and App Name on one day, from the Session Probe samples. These two terms close a gap, because the specs already use "App Usage" without a definition.

## Risks / Trade-offs

- [The ProductName of an exe in the profile can claim a false name.] → The admin pages always show the exe name, and the web admin shows the path as a tooltip. The App Name never changes a category or a limit. The `app-usage` spec has a scenario for this case.
- [The first version lookup of a new exe runs on the sample thread.] → It is cached, it reads one small resource, and D4 sets a 50 ms limit with a measurement on the VM.
- [`SHLoadIndirectString` can fail for some packages.] → The fallback is the Name part of the family name. That name is less readable, but the parent can still tell the app.
- [An old service after a downgrade misses the rows of the new days.] → This is acceptable for 30-day statistics. The release notes name it.
- [Steam folder names are not always the store title (for example `BeachBuggyRacing2`).] → This is still better than `Game_x64.exe`. Source 3 is not used for these folders, because source 2 is more trusted.
- [A rule target folder from the server's fixed defaults can differ on a PC with Program Files on another drive.] → The `\steamapps\common\` and `XboxGames` rules do not depend on the drive. In the other cases the target falls back to a file-name rule, which is the behaviour of today.

## Migration Plan

1. The release with this change creates the new tables and copies the old rows one time at the first start.
2. The Policy Server can update before or after the PCs (D5).
3. Rollback: install the previous release. It uses its old tables (D3). The Policy Server rollback needs nothing, because the extra JSON fields in the stored summaries are ignored.
4. The child's PC gets the change only with a release after the shadow week.

## Open Questions

- The exact folder of Beach Buggy Racing 2 on the child's PC (Steam, Epic or Xbox). The PC was asleep when this change was written. Each of these cases is covered by D2, so the answer changes only the example in the final check.
