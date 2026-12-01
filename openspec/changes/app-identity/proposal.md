# Proposal

## Why

On the child's PC, 76 minutes on 2026-11-30 show only as `Game_x64.exe`. The window title says that the game is "Beach Buggy Racing 2: Island Adventure", but the parent sees the title only in the App Usage table of the local web admin. The Policy Server gets no title (the upload leaves out the window titles on purpose), so in Server Mode, the preferred mode, the parent sees the bare exe name. Many games use a generic exe name (`Game_x64.exe`, `game.exe`, `Launcher.exe`). The App Usage rows are keyed by the exe name only, so two games with the same exe name merge into one row. A category rule made from such a row is a file-name rule, which matches each game with that exe name.

## What Changes

- New **App Name**: a display name for each exe that the Session Probe counts. The service finds it from the exe path, in this order:
  1. The display name of the Store package, for an exe below the WindowsApps folder.
  2. The game folder, for an exe below a game library folder (Steam `steamapps\common\<Game>`, `Epic Games\<Game>`, `Riot Games\<Game>`, `XboxGames\<Game>`).
  3. The ProductName, then the FileDescription, from the version information of the exe.
  4. No App Name. The web admin then shows the exe name as today.
- The App Name is cosmetic. It never changes a category, a limit, a break or a block. It is untrusted text, like the exe name and the window title.
- App Usage and App Activity rows are kept for each exe name **and** App Name. Two games with the same exe name but different App Names get two rows. Each row also keeps the last exe path that it saw.
- The usage upload to the Policy Server carries the App Name and the exe path for each App Activity row. It still carries no window title. This was a choice in the code only. The spec now states it.
- The web admin (on the PC and on the Policy Server) shows the App Name before the exe name in the App Usage table, the top-apps bar and the usage card of the server. It shows the exe path as a tooltip.
- "Assign a category" from the App Usage table makes a Package Rule for an exe of a Store package, and a folder rule for the game folder of an exe below a game library folder. Other exes still get a file-name rule.
- The Telegram `/status` on the PC names the active app with its App Name and the exe name.
- The Admin app (WPF) shows the App Name in its App Usage table.

Out of scope:
- The window title in the upload. It can contain private text (chat names, web page titles). It stays on the PC.
- A Telegram `/status` with apps on the Policy Server. The change `server-telegram` owns the server `/status` and is not archived yet. A later change can add the top apps there.
- An App Name for blocked starts. They keep the exe name and the path.
- A list of "generic" exe names that the web admin warns about.
- A guess of the game from the window title, the command line or an online catalog, and the LLM classification (roadmap item `server-app-classification`). That item can use the App Name later, only as data in a strict JSON schema.
- A change of the categories or of the counting of time.
- An install on the child's PC during the shadow week (up to about 2026-12-06). The change comes to the child's PC with the next release.

## Capabilities

### New Capabilities
- `app-usage`: the App Usage and App Activity of a Restricted User: what a row is, the App Name and its sources, and how the admin pages and the Telegram `/status` of the PC show an app.

### Modified Capabilities
- `app-categories`: "Parent edits categories and rules in the web admin" (a rule from the App Usage table matches the Store package or the game folder when there is one); "Exe data is untrusted" (the App Name is untrusted text too, and it never matches a rule).
- `server-mode`: "Usage summaries go to the server" (the App Activity carries the App Name and the exe path, and never a window title).
- `policy-server`: "Usage summaries are shown as text" (the App Name is shown as text too, and an old PC without App Names still shows).

## Impact

- Service: `SessionProbeHost` (the App Usage write and `LiveActivities`), a new App Name lookup with a cache (`FileVersionInfo`, the AppxManifest of the package), `AppUsageRepository`, `UsageSummaryReader`, `WebServerHost` (dashboard and `/status`), two new tables in `DatabaseManager` with a one-time copy of the old rows. The old tables `app_usage` and `app_activity_hourly` stay unchanged.
- Domain: a pure App Name resolver (the source order, the game library folders, the cleanup of the text), `DeviceProtocol.AppActivityHour` (two optional fields).
- Policy Server: `UsageUploadCheck` (length limits), `AdminPolicyApi.Dashboard` (the grouping and the new keys). No server table change: the server keeps the whole day summary as JSON.
- Web admin: `api/types.ts`, `ActivityPanel.tsx`, `server/UsageCard.tsx`, `i18n/de.ts`, and the shared admin API parity cases.
- Admin app: `UserDetailView.xaml` and `UserDetailViewModel`.
- `GLOSSARY.md`: new term App Name.
- Compatibility: an old PC sends no App Name, and the new server shows its rows as today. An old server ignores the new fields. After a downgrade the old service writes and reads its old tables again; the App Usage of the days with the new version is then missing from its view (design D3).
