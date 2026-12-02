## Release notes: App Names (change `app-identity`)

This text is the draft for the next PC release and the next server image. Copy the parts into the two GitHub releases.

**Kurz auf Deutsch:** Die Nutzungsanzeige zeigt jetzt den Namen des Programms oder Spiels vor dem Dateinamen, zum Beispiel „Beach Buggy Racing 2 (`Game_x64.exe`)“ statt nur `Game_x64.exe`. Zwei Spiele mit demselben Dateinamen haben jetzt zwei Zeilen. Wenn Sie einer Zeile eine Kategorie geben, gilt die Regel für den Spielordner oder die Store-App, nicht mehr für jeden Dateinamen. Der Name ändert nie eine Kategorie oder ein Limit. Fenstertitel gehen weiter nicht an den Server.

### PC release

- New **App Name** for each counted exe: the display name of its Store package, else the game folder below a game library folder (Steam `steamapps\common`, `Epic Games`, `Riot Games`, `XboxGames`), else the ProductName or the FileDescription of the exe. A row without one shows the exe name as before.
- The App Name is cosmetic and untrusted text. It never changes a category, a limit, a Break, a Category Break or a block. The admin pages always show the exe name with it, and the web admin shows the exe path as a tooltip.
- App Usage rows are kept per exe name **and** App Name. Two games with the same exe name get two rows.
- "Assign a category" in the App Usage table makes a Package Rule for a Store app and a folder rule for the game folder of a game below a game library folder. Other exes still get a file-name rule.
- The Telegram `/status` names the active app with its App Name and the exe name.
- The Admin app has the column "App Name" in its App Usage table.
- The usage upload in Server Mode carries the App Name and the exe path of each App Activity row. It still carries no window title.

### Database

- The PC writes the App Usage to two new tables, `app_usage_named` and `app_activity_named`. At the first start of this version it copies the rows of the old tables `app_usage` and `app_activity_hourly` one time into the new tables, without an App Name. The old tables stay unchanged and become empty after 30 days.
- On the day of the update, one exe can show twice: the copied minutes of the old version without an App Name, and the new minutes with an App Name.
- **Downgrade:** a previous release reads its old tables again. It does not show the App Usage of the days with this version. The 30-day statistics then have a gap for these days. The limits and the Category Usage are not affected.

### Server image

- The dashboard and the usage card of each PC show the App Name before the exe name, and the path as a tooltip.
- The server accepts a summary without App Names from an older PC and shows its rows with the exe name only. It refuses an upload with an App Name over 128 characters or an exe path over 1024 characters.
- The order of the update does not matter: an older server ignores the new fields, and the server stores the day summaries as JSON, so it needs no schema step.
