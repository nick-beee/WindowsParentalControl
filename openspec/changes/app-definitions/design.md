# Design

## Context

See proposal.md for the motivation and the delta specs for the required behavior. This design assumes the change `category-allow-deny` is built: the category Browser, `app_categories.mode`, the Rule Exception on each App Rule, the Legacy Shape columns of `app_rules`, the projection `LegacyShape.Project`, and the Policy Feature `category_modes`. The delta specs of this change that modify `app-categories` and `blocked-programs` are written against the text after that change. Three of them modify requirements that only `category-allow-deny` adds ("Each App Category has a Category Mode", "The limits of a Blocked category stay", "A Rule Exception on each App Rule"); `openspec validate` reports that the archive refuses them until that change is archived. Archive `category-allow-deny` first.

The current state that shapes the approach:

- **Rules.** After `category-allow-deny`, each row of `app_rules` holds one pattern with its own category, App Limit and Rule Exception (truth columns `app_category` and `exception`, Legacy Shape columns `category` and `is_blocked`). `CategoryResolver` selects one rule. `LimitStatus.Key` is `rule:{id}` for an App Limit and keys the warnings of a day. `AppRuleTarget.For` gives the first rule that applies for an App Usage row (file rule of the exe name, Package Rule, game folder, file rule).
- **App Usage.** `app_usage_named` and `app_activity_named` hold per user and day the exe name, the App Name (cosmetic, untrusted, from the package manifest, the game library folder or the version information) and the last exe path. A PC in Server Mode uploads them with `exePath` (`DeviceProtocol.AppActivityHour`, app-identity D5); an older PC uploads no path. The retention of the usage is 30 days.
- **App Limit.** An App Limit is a threshold for the exes of its rule on the Category Usage of the category (`category-limits` "App Limit replaces the Category Limit for its app"), not a count of the time of the app. So two rules with the same category and the same App Limit act exactly like one App with both rules.
- **Web admin.** The page "Kategorien & Apps" (`#/apps`, `AppsPage` in `views/pages.tsx`) shows `CategoriesPanel` (limits, modes, rules) and `BlockedStartsPanel`. The page "Nutzung" has the App Usage table with a category select per row (`ActivityPanel`). Both hosts serve the same SPA; the server routes are below `/api/admin/devices/{deviceId}`.
- **Server.** `app_rules` has `device_scope` (NULL for all devices) and the unique index `(match_type, pattern COLLATE NOCASE, IFNULL(device_scope, ''))`.

## Goals / Non-Goals

**Goals:**
- One App holds the category, the App Limit and the Rule Exception of all of its rules, with no change of what is enforced for an exe.
- The parent sees names, not only patterns, and can add an App from the programs that the PC saw.
- A PC before this change and a PC of `category-allow-deny` enforce the same from a server of this version, with no guard key.

**Non-Goals:**
- A new limit or a new usage counter (decision 1 of the parent in `proposal.md`).
- A change of the rule precedence or of the match types.
- A match by the publisher signature of an exe (a later idea).

## Decisions

Each decision below was decided by the design sub-agent under the parent's delegation (concept approved 2026-12-11). The proposal lists the open ones for the parent.

### D1. An App owns the category, the App Limit and the Rule Exception; an App Rule is one match
- Domain: `Apps/App(long Id, string Label, AppCategory Category, DailyLimit? AppLimit, RuleException Exception, bool IsDefault, IReadOnlyList<AppRule> Rules)`. `AppRule` gets `AppId` and keeps `MatchType` and `Pattern`; its category, App Limit and exception come from the App.
- `CategoryResolver` selects one rule with the precedence of today and returns the rule and its App. `CategoryResolution.Category`, the App Limit and the Effective Block come from the App. So `BlockedStartDecider`, `SuspensionPlanner` and `CategoryLimitCalculator` need no change of their logic, only of the source of the three values.
- `LimitStatus.Key` becomes `app:{appId}`. The migration gives each App the id of its rule (D6), so the value after the update equals `rule:{id}` only in its number; the warnings of the update day can repeat one time. This is accepted (a repeated 5-minute warning on one day).
- Terms: **App** and **App Label** (new), **App Rule** (one match of an App). The App Name of `app-usage` keeps its name and meaning.
- *Rejected:* the App as a tag on rules (a group name, each rule keeps its own values). Then the values of the rules of one App can differ, and the parent sees a group with three App Limits.

### D2. The rule precedence stays on the rules
The precedence file → package → longest folder selects a rule, then its App. A file rule of App A beats a folder rule of App B for one exe. The dialog shows this before the save (D12).
- *Rejected:* a precedence between Apps (for example "the App with more rules wins"). It is hard to predict, and the rule precedence is known and specified.

### D3. One match, one App; an App has at least one rule
- The unique index of `app_rules` stays (PC: `UNIQUE (match_type, pattern COLLATE NOCASE)`; server: with the device scope). A second App with the same match in the same scope gets 409 with the German text of the spec and the label of the other App.
- On the server, a match of an App for one device and the same match of an App for all devices stay possible, as for rules today (`RevisionBuilder.EffectiveRules`): in the revision of that device the rule of the device App replaces the rule of the global App. A global App that loses all of its rules in this way is not in that revision. So a revision never has one match in two Apps, and the PC check of D9 holds. The Pairing stores the Apps of the PC for that device, so this case is normal after a Pairing.
- An App with no rule has no effect and confuses the parent. The routes refuse a change that removes the last rule (400). The delete of an App deletes its rules in the same transaction. Decision 4 of the parent in `proposal.md`.
- *Rejected:* move the rule to the new App without a question. The parent can lose a category or a block of the other App without a notice.

### D4. The App Limit keeps its meaning
The App Limit stays a threshold on the Category Usage for the exes of the App. With Apps, this is exactly "one App Limit for launcher and game": both rules resolve to the same App Limit. A limit that counts only the time of one App needs a new counter per App and day, new upload fields and new texts; it is a later change. Decision 1 of the parent in `proposal.md`.

### D5. The App Label is trusted text; the App Name stays untrusted
- `AppLabel.Clean(text)`: remove control characters (as the App Name lookup does), trim, refuse empty, refuse more than 64 characters. No other character check; the web admin shows it only as text (React text nodes; no `dangerouslySetInnerHTML`, `AdminSpaSourceTests`), and the Telegram texts escape it as each name.
- Only a parent action (a save in the web admin, a revision of the server, which the parent made) sets a label. The App Name of an exe never changes a label. The migration (D6) and the proposals of the dialog (D12) take the App Name only from exes in folders that only an administrator can change.
- Labels are unique in one scope, without letter case (decision of the parent, 2026-12-15). The scope is the PC, and on the server all devices or one device, as for a match (D3). A save with a label of another App in the same scope gets 409 with the German text of the spec. `AppLabel.SameLabel` compares after `AppLabel.Clean` with an ordinal compare that ignores case. The check runs in the transaction of the save; there is no unique index, because SQLite `NOCASE` folds only ASCII letters and the texts are German.
- The migration (D6), the server step (D8), a Pairing and the repair of a row of an older version (D7) never fail for a double label: `AppLabel.MakeUnique(label, taken)` adds " (2)", " (3)" and so on, and shortens the text first if the result has more than 64 characters.
- A global App and an App for one device can have the same label, and both can be in the revision of that device. So the PC accepts a revision with a double label, and `PolicyContentValidator` does not check it.
- The child texts of an App Limit name the App Label (spec `category-limits` "App Limit messages name the App Label"). Before this change they named the app of the rule; now the parent's name is the more correct one, and it is trusted.

### D6. Migration on the PC
One transaction at the first start with this version, after the migration of `category-allow-deny`. Setting key `apps_migrated`.
1. For each row of `app_rules`: an App with `id = rule.id`, the category, the App Limit and the Rule Exception of the rule (truth columns), `is_default` of the rule, and `app_rules.app_id = id`. `sqlite_sequence` of `apps` starts at the highest rule id, so a later App gets a new id.
2. The label (spec "The label of a migrated App"), from a pure function `AppMigrationPlan.LabelFor(rule, usageRows, folders)`:
   1. The fixed label of a default rule from `CategoryDefaults` (for example "Windows", "Parental Control", "Steam-Spiele", "Epic-Games-Spiele", "Riot-Games-Spiele", "Roblox", "Minecraft", "Word", "Excel", "PowerPoint", "OneNote", "Google Chrome", "Firefox", "Microsoft Edge", "Opera", "Brave", "Vivaldi", "Yandex Browser", "Internet Explorer", "Chromium", "Waterfox", "LibreWolf", "Floorp", "Pale Moon", "Thorium", "DuckDuckGo", "Editor", "Windows-Terminal", "Widgets", "Rechner", "Snipping Tool", "Uhr", "Paint").
   2. The App Name of the newest App Usage row of the last 30 days whose last exe path the rule matches, if that path is below the real WindowsApps folder, a Program Files folder or the Windows folder. Only an administrator can write there, so the child cannot choose this text.
   3. A name from the pattern: the exe file name without `.exe`, the last folder name, or the Name part of the Package Family Name.
   The label then goes through `AppLabel.Clean`; a label that is empty after the clean falls to the next source. At the end `AppLabel.MakeUnique` (D5) makes it unique, in the order of the rule ids.
- The plan has xUnit tests: each exe of a test set has the same category, App Limit and Effective Block before and after the plan.
- *Rejected:* the App Name from each source. A game in the Downloads folder could name itself "Mathe" in its version information, and the parent's list would show that name in Games. Decision 2 of the parent in `proposal.md`.

### D7. PC storage
- New table `apps (id INTEGER PRIMARY KEY AUTOINCREMENT, label TEXT NOT NULL, category TEXT NOT NULL, weekday_minutes INTEGER NULL, weekend_minutes INTEGER NULL, exception TEXT NOT NULL CHECK (exception IN ('inherit', 'allow', 'block')), is_default INTEGER NOT NULL DEFAULT 0, policy_key TEXT NULL, created_at TEXT NOT NULL)`. `policy_key` is the key of the App in a Policy Revision (D9), NULL in Local Mode.
- New column `app_rules.app_id INTEGER NULL REFERENCES apps(id)` (ALTER TABLE ADD COLUMN).
- `app_rules` keeps a copy of its App on each row: the truth columns of `category-allow-deny` (`app_category`, `exception`), the App Limit columns, and the Legacy Shape columns (`category`, `is_blocked`). `AppRepository` writes the App and the copies of all of its rules in one transaction. So the version of `category-allow-deny` and each version before it read the same policy after a rollback (spec "Stored rules keep a copy of their App").
- After a rollback and a new update, a rule row can have `app_id` NULL (a new row of the older version) or a copy that differs from its App (a row that the older version changed). The reader makes such a row an App of its own, with the values of the row and a label from D6, and writes it at once. So no change of the parent in the older version is lost.
- *Rejected:* drop the per-rule columns. A rollback would read rules without a category (fail open for the browsers).

### D8. Server storage
One schema step:
- `apps (id INTEGER PRIMARY KEY AUTOINCREMENT, label TEXT NOT NULL, category TEXT NOT NULL, weekday_minutes INTEGER NULL, weekend_minutes INTEGER NULL, exception TEXT NOT NULL, is_default INTEGER NOT NULL DEFAULT 0, device_scope TEXT NULL REFERENCES devices(device_id) ON DELETE CASCADE, created_at TEXT NOT NULL)`.
- `app_rules.app_id INTEGER NOT NULL REFERENCES apps(id) ON DELETE CASCADE` after the step fills it (the step rebuilds `app_rules`, keeps each id, and drops the per-rule category, App Limit and exception, because the server has no rollback to an older schema: the older image refuses the newer schema). `app_rules.device_scope` stays and always equals the scope of its App, so the unique index stays.
- Migration: one App per rule, with the scope of the rule; the label from D6 step 1 or 3 (the server has no file access, and its App Usage has no trust level for the path).

### D9. Policy Revision: `apps` next to the flat `appRules`
- `PolicyContent` gets `[JsonPropertyName("apps")] IReadOnlyList<PolicyApp>? Apps = null` with `JsonIgnore(WhenWritingNull)`. `PolicyApp(string Key, string Label, string Category, int? WeekdayMinutes, int? WeekendMinutes, string Exception, bool IsDefault, IReadOnlyList<PolicyAppMatch> Rules)`; `PolicyAppMatch(string MatchType, string Pattern)`. `Key` is the server id of the App as text.
- `appRules` stays: one rule for each match, with the values of its App, in the full shape or in the Legacy Shape (`category-allow-deny` D9). A PC before this change and a PC of `category-allow-deny` read only `appRules` and enforce the same as a PC of this version, because the App Limit is a threshold per exe (D4). So this change needs no guard key and no new Policy Feature: no older PC can enforce less.
- The PC of this version: with `apps`, it replaces its Apps and rules from `apps` and ignores `appRules`; an App with a known `policy_key` keeps its local id (so `LimitStatus.Key` stays over revisions). Without `apps` (a server of `category-allow-deny` or older), it applies `appRules` and runs the plan of D6 on them; a stored App with exactly the same rules keeps its label.
- `PolicyContentValidator` checks `apps`: at least one rule per App, a clean label, each key one time, each rule valid (`AppRule.Validate` with the exception of the App), and no match two times.
- *Rejected:* a new Policy Feature `app_definitions` with a guard key. The flat rules are exact; a guard key would stop older PCs for no gain.
- *Rejected:* `apps` only, without `appRules`. Each older PC would lose all of its rules.

### D10. Admin routes on both hosts
- `GET /api/admin/apps` → `200 { "apps": [{ "id", "label", "category", "weekdayMinutes", "weekendMinutes", "exception", "blocked" (the Effective Block), "isDefault", "defaultBrowser", "deviceScope" (server only), "usageTodayMinutes", "rules": [{ "id", "matchType", "pattern" }] }], "maxMinutes": 1440 }`.
- `POST /api/admin/apps` with `{ "label", "category", "weekdayMinutes"?, "weekendMinutes"?, "exception"?, "rules": [{ "matchType", "pattern" }], "deviceScope"? }` → `200 { "id" }`; `400` for an invalid value; `409` for a match of another App (D3), for a label of another App (D5) and, on the server, for the check of `category-allow-deny` D10.
- `PUT /api/admin/apps/{id}` with the same body (the rules replace the rules of the App) → `200`; `400` for no rule; `404`; `409` as above.
- `DELETE /api/admin/apps/{id}` → `200`; `404`.
- `GET /api/admin/apps/seen?days=30` → `200 { "programs": [{ "processName", "appName", "exePath", "minutes", "lastSeen", "appId" (the App it resolves to, or null), "proposal": { "matchType", "pattern", "label", "appId" (the App of an existing rule with that match, or null) } }] }`. On the PC from `app_usage_named` of all Restricted Users; on the server from the uploaded App Usage of the device (spec "Seen programs on the server").
- The routes `/api/admin/app-rules*` go away (404). The SPA is served by the same host, so no older client remains after a reload.
- The deny-by-default gate of `AdminRoutePolicy` covers the routes; in Server Mode the PC answers 403 as for each admin route.

### D11. The page "Programme"
- Route `programme` in `PC_ROUTES` and `SERVER_ROUTES`, nav item "Programme" with the lucide icon `AppWindow`, in place of "Kategorien & Apps". `resolveRoute` maps the old id `apps` to `programme` (an alias list in `router.ts`), so an old bookmark works.
- `views/ProgramsPage.tsx` loads `/api/admin/categories`, `/api/admin/apps` and `/api/admin/apps/seen?days=7` with its own data loads and interval (ADR 0018). Order on the page: the box "Neue Programme" (D13), the search field, one section per category in the order Games, Video, Social, Browser, Study, Creative, Unknown, System, then `BlockedStartsPanel`.
- A section (`ProgramsSection.tsx`) has a header with the category name, the mode select (`category-allow-deny` D13), the weekday and weekend limit, and "{n} Min. heute". Below are the Apps of the category as rows: the App Label, the rules as small chips with the type icon (lucide `FileCode` for a file, `Folder` for a folder, `Package` for a Store app) and the pattern, the exception select, the App Limit, "{n} Min. heute", the badge "gesperrt" (lucide `Ban`), the badge "Standard-Browser", and the buttons edit (lucide `Pencil`) and delete (lucide `Trash2`). A collapsed section shows only the header; System and Unknown start collapsed.
- The search field filters the rows by App Label and pattern (case-insensitive), and opens each section with a hit.
- Each change saves through the save bar of the page, as today.
- Classes of `src/styles.css` only; no runtime `<style>`, no raw HTML. All texts in `de.ts`.

### D12. The dialog "App hinzufügen" (and "App bearbeiten")
- `AddAppDialog.tsx` in the existing `Modal`. Fields: App Label, category, exception, App Limit, and the list of rules.
- Section "Gesehene Programme": the seen programs of 30 days (`/api/admin/apps/seen?days=30`), with a search field, each row with App Name, exe name, minutes and the last path as a tooltip. A click adds the proposed rule (`AppRuleTarget.For`, the first rule that applies) and, if the label is empty, the proposed label (the source order of D6; for a path outside the administrator folders, the pattern name). The App Name is shown next to the label field with a button "Name übernehmen", so the parent can take it with one deliberate click.
- Section "Regel von Hand": type (Datei, Ordner, Store-App) and pattern, with the placeholders of today.
- For each rule, the dialog shows "jetzt in: {App}" and "nach dem Speichern in: {App}" from the resolution of the seen path with the current Apps and with the new App (computed by the host in the `proposal`, and in the SPA for a typed rule with the same precedence function in TypeScript; a Vitest test checks it against the cases of the C# tests).
- "App bearbeiten" is the same dialog with the values of the App.

### D13. The box "Neue Programme"
- Source: the seen programs of the last 7 days with `appId` null (no rule matches; the exe is in Unknown), the most recent first, at most 10. Decision 3 of the parent in `proposal.md`.
- Each row: App Name and exe name, the minutes of the 7 days, a category select "Einordnen…" and a button "Sperren" (lucide `Ban`), and "Bleibt unbekannt" (creates an App in Unknown with "Wie Kategorie", so the row leaves the box).
- A category or "Sperren" creates an App with the first rule that applies (spec `app-categories` "Parent assigns a category from the App Usage table"), the label of D6, and the exception `inherit` or `block`.
- The box is hidden when it is empty.

### D14. The App Usage table
`ActivityPanel` keeps its category select per row. A change calls `PUT /api/admin/apps/{id}` for the App of the first rule that applies, or `POST /api/admin/apps` with one rule. The row shows the App Label next to the App Name when the row has an App.

### D15. German texts
New strings in `web/admin/src/i18n/de.ts`, for example `navPrograms: 'Programme'`, `programsSearch: 'Programm suchen'`, `newProgramsTitle: 'Neue Programme'`, `newProgramsHint: 'Programme ohne Regel, die das Kind in den letzten 7 Tagen benutzt hat.'`, `assignCategory: 'Einordnen…'`, `blockProgram: 'Sperren'`, `keepUnknown: 'Bleibt unbekannt'`, `addApp: 'App hinzufügen'`, `editApp: 'App bearbeiten'`, `appLabel: 'Name der App'`, `takeAppName: 'Name übernehmen'`, `seenPrograms: 'Gesehene Programme'`, `typedRule: 'Regel von Hand'`, `nowIn: (app: string) => \`jetzt in: ${app}\``, `afterSaveIn: (app: string) => \`nach dem Speichern in: ${app}\``, `minutesToday: (n: number) => \`${n} Min. heute\``, `appNeedsRule: 'Eine App braucht mindestens eine Regel. Lösche die App, wenn du sie nicht mehr brauchst.'`, `ruleOfOtherApp: (app: string) => \`Diese Regel gehört schon zur App „${app}“.\``. The texts of the routes are German too.

### D16. ADR 0019
The App as the owner of the category, the App Limit and the exception, the copy on each rule, and the flat `appRules` next to `apps` are hard to reverse (tables on both hosts, the revision format). ADR 0019 "Apps with several App Rules" records them (status Proposed).

### D17. Data summary
- PC: table `apps`, column `app_rules.app_id`, setting key `apps_migrated`. No new event type.
- Server: table `apps`, the rebuild of `app_rules` with `app_id` (D8), one schema step.
- No new WinAPI call: the enforcement path does not change.

## Risks / Trade-offs

- [The parent merges two rules of different categories into one App.] → The App has one category; the dialog shows "jetzt in" and "nach dem Speichern in", so the parent sees the move.
- [A label from the pattern is not nice ("Game_x64").] → The parent renames it; the App Name is next to it with "Name übernehmen".
- [The use today of an App is computed with the current rules, also for minutes before a rule change.] → Accepted; the page says "heute" and the Category Usage stays the measure for limits.
- [The list of seen programs is long.] → It is the App Usage of 30 days, the same data as the page "Nutzung"; the dialog filters it.
- [A repeated App Limit warning on the update day (D1).] → Accepted, one time.
- [Older server, newer PC: the PC derives Apps from flat rules at each revision, so local labels become pattern names.] → In Server Mode the server is the source; the release order (server first) avoids it.

## Migration Plan

1. Build and archive `category-allow-deny` first.
2. Release a server image with this change. It migrates its rules to Apps and sends `apps` and the flat `appRules`. PCs before this change keep their full policy.
3. Release the PC version. Its first start migrates the local rules to Apps (D6).
4. Release notes: the page "Programme" replaces "Kategorien & Apps"; each rule is now an App with a name; the box "Neue Programme".
5. Rollback of a PC: install the previous version. It reads the per-rule copies (D7) and enforces the same. Rollback of the server: the older image refuses the newer schema; keep a copy of `/data` before the update.
