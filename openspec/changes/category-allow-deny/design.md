# Design

## Context

See proposal.md for the motivation and the four delta specs for the required behavior. The current state that shapes the approach:

- **Categories.** `AppCategory` (Domain) is an enum with Games, Video, Social, Study, Creative, System, Unknown. The PC stores the names as text (`app_categories.category`, `app_rules.category`, `category_usage.category`, `category_break_rules.category`). `AppCategories.TryParse` refuses an unknown name. The Telegram button of a Category Break carries the category as its enum index (`cbk_end:<userId>:<categoryIndex>:<start>`, category-breaks D8).
- **Rules.** `app_rules` has `match_type`, `pattern`, `category`, the two App Limit columns, `is_default`, `created_at` and `is_blocked`, with `UNIQUE (match_type, pattern COLLATE NOCASE)`. `AppRuleRepository.GetAllRows` skips a row with an unknown category. `AppRule.Validate` refuses a block on System, on protected folders, on `msedgewebview2.exe`, on an exe name of Parental Control, and on each Package Rule (store-package-rules D6).
- **Block decision.** `CategoryResolver` selects one rule (file → package → longest folder). `BlockedStartDecider.IsBlockedProgram` reads `resolution.Rule.IsBlocked`. `BlockEnforcer` uses the build time of the `CategoryConfigCache` snapshot as the block epoch, so each change that invalidates the cache moves the epoch: a process that started before it is suspended, never closed. `SuspensionPlanner` gets `ExeVerdict.IsBlocked`.
- **Default browsers.** `CategoryRepository.SeedBlockedBrowsersIfNeeded` writes 15 file rules in Unknown with the block on, one time per install (key `blocked_defaults_seeded`). The web admin marks them with `defaultBrowser` (`CategoryDefaults.IsBlockedBrowser`).
- **Policy sync.** `PolicyContentValidator` refuses a revision with an unknown category name in `appCategories` or in a rule, and a block on a Package Rule. So a PC of v1.7.4 refuses each revision that names Browser. `PolicyJson` ignores an unknown property and requires each constructor parameter without a default. The server stores `app_categories` for all devices and `app_rules` with `device_scope`. It stores the features of each device (`devices.policy_features`, ADR 0017). A paired PC of v1.7.4 is in the field.

## Goals / Non-Goals

**Goals:**
- The block of an exe comes from one pure function of the selected rule and the Category Mode, in `ParentalControl.Domain`, tested on the Mac.
- The update changes no verdict: each exe is blocked after the update if and only if it was blocked before, with the same limit.
- A PC before this change keeps a correct policy from a server of this version, and keeps the browsers blocked after a rollback.
- No new suspension or close path: the existing block path does all of the enforcement.

**Non-Goals:**
- A change of the rule precedence, the Category Limits, the App Limits or the Category Breaks.
- Apps with more than one match (change `app-definitions`).
- Per-device settings on the server (ADR 0017 decision 5).

## Decisions

Each decision below was decided by the design sub-agent under the parent's delegation (concept approved 2026-12-11). The proposal lists the open ones for the parent.

### D1. One global Category Mode per App Category
The mode is a column of `app_categories` (`mode TEXT NOT NULL DEFAULT 'allowed' CHECK (mode IN ('allowed', 'blocked'))`), on the PC and on the server. It is global, as the Category Limit in the same row. Browser gets `'blocked'` when its row is created; each other row keeps the default `'allowed'`.
- *Rejected:* a mode per Restricted User. The Category Limits are global too; a second axis needs a per-user table and a new editor. A later change can add it.
- *Rejected:* a mode per Device on the server. The server has no per-device categories (ADR 0017 decision 5).

### D2. System never Blocked, Unknown not Blocked in this version
`CategoryMode.IsAllowed(category, mode)` refuses Blocked for System and Unknown, on the PC (repository and revision check) and on the server.
- System: the service never counts or suspends System, and the Windows folder is protected.
- Unknown: a Blocked Unknown is an allow-list mode. Each installer, updater, launcher helper, driver tool and new Windows exe outside the Windows folder would close at its start. The child could not install a school program, and a game update could break. An allow-list needs a list of helper exes that stay allowed and a way for the parent to see what was stopped; that is a later change.
- *Rejected:* Unknown Blocked with a warning. The risk is a silent break of normal programs, and the parent cannot see each helper exe in advance.

### D3. The Rule Exception replaces the block switch
`app_rules` gets `exception TEXT NULL CHECK (exception IN ('inherit', 'allow', 'block'))`. The Domain type is `enum RuleException { Inherit, Allow, Block }` on `AppRule` in place of `bool IsBlocked`.
- `allow` is stored also in an Allowed category, where it has no effect. So the parent's "always allow" survives a later change of the category to Blocked.
- A System rule accepts only `inherit` (D2). `block` keeps each refusal of today except the one for a Package Rule (D4).
- *Rejected:* a second boolean `is_allowed` next to `is_blocked`. Two booleans have a fourth, invalid state.
- *Rejected:* a nullable boolean (null = inherit). The meaning of `false` (allow) is not clear to a reader of the table, and the old meaning of `false` (no block) is different.

### D4. The Effective Block
`EffectiveBlock(rule, mode) = rule.Exception == Block || (rule.Exception == Inherit && mode(rule.Category) == Blocked)`. `CategoryResolution` gets `IsBlocked` from this function when the resolver builds it, so `BlockedStartDecider.IsBlockedProgram`, `SuspensionPlanner` (through `ExeVerdict.IsBlocked`) and the App Limit warning read one value. The checks for System, an unreadable path and `ProtectedPrograms` in `IsBlockedProgram` stay. An exe without a rule is in Unknown, and Unknown is never Blocked, so it is never blocked by a mode.
- A Package Rule now accepts `block` and `allow`, and a Blocked category blocks the Store exes of its Package Rules. The reason of store-package-rules D6 was the order: a blocked file rule must win over a default Package Rule (Notepad). The order file → package → folder does not change, so a file rule with `block` still blocks a Store exe that a Package Rule puts into System, and a file rule with `allow` still allows it. A Blocked Start of a Store exe uses the same close as today's blocked file rule for a Store exe (scenario "Blocked file rule for a Store exe").
- *Rejected:* a Blocked category that does not act on Package Rules. Then "Games blocked" would let each Store game run, which the parent does not expect.

### D5. Browser is the eighth App Category
`AppCategory.Browser` is appended after `Unknown`, so the enum index of each existing category stays (the Telegram button of a Category Break carries the index). Names: "Browser" in the web admin and in the session texts of both presets (`CategoryNames`), "Browser" in the Admin app. Its row: no Category Limit, mode Blocked. It can have App Limits, a Category Limit and a Category Break Rule, as each category except System.
- `CategoryDefaults.BlockedBrowserRules()` gives the 15 rules in Browser with `inherit`. The name of the list and the `defaultBrowser` mark stay.
- *Rejected:* browsers as a mode of Unknown. Unknown cannot be Blocked (D2).
- *Rejected:* a Browser limit by default. The parent turns browsers on deliberately; a default limit would be a guess. Decision 3 of the parent in `proposal.md`.

### D6. Migration: the update changes no verdict
One transaction at the first start with this version, after the schema columns and before the browser seed. Setting key `category_modes_migrated`.
1. Each rule gets `app_category = category` and `exception = 'block'` if `is_blocked = 1`, else `'inherit'`. No rule gets `allow`: an `allow` from a migration would silently beat a later category block.
2. A rule in its seed state (a file rule whose pattern is in `CategoryDefaults.BlockedBrowsers`, in Unknown, `is_blocked = 1`, no App Limit) gets `app_category = 'Browser'` and `exception = 'inherit'`. Browser is Blocked, so the verdict stays.
3. Each other rule keeps its category. An unblocked `firefox.exe` stays in Unknown with `inherit` and keeps the Unknown limit; if it moved to Browser it would be blocked again, or get more time. Decision 2 of the parent in `proposal.md`.
4. `app_categories` gets the row Browser (`mode = 'blocked'`, no limit) and `mode = 'allowed'` for each other row.

The plan is a pure function `CategoryDefaults.PlanCategoryModeMigration(rules)` with xUnit tests: each rule of the input has the same Effective Block and the same limit after the plan.

The start order is: schema → `SeedIfNeeded` → migration → `SeedBlockedBrowsersIfNeeded` → `SeedPackageRulesIfNeeded`. On a new database the migration sees only the default rules (no block), then the browser seed writes the 15 rules into Browser with `inherit`. On an existing database the browser seed key is already set, so the migration moves the existing rules. The existing-rule branch of the seed (a database of a version before `add-blocked-programs`) sets `exception = 'block'` on a rule outside Browser.

### D7. The Legacy Shape: one pure projection
`LegacyShape.Project(categories, rules, categoryBreakRules)` (Domain, `PolicySync`) gives, for each rule, the legacy category (Browser → Unknown, else the same) and the legacy block, and the flag `Exact`. The legacy block is the Effective Block, except for a folder rule that cannot carry a block in the check of a PC before this change (a folder rule for the Windows folder, the install folder or below them): there it is false. Else a parent folder rule below `C:\Windows\` (issue #45) in a Blocked category would give `isBlocked` true, and a v1.7.4 PC would refuse each revision although the shape is exact. These programs are never blocked at run time, so the enforcement does not change. A Package Rule with the Effective Block makes the shape not exact. So does a file rule with the Effective Block for `msedgewebview2.exe` or an exe name of Parental Control: this version blocks a game with such a name outside the trusted folder, but a PC before this change refuses the block. `Exact` is true only if each rule of Browser has the Effective Block, no Package Rule and no such file rule has the Effective Block, and no Category Break Rule of Browser is on (spec "An exact Legacy Shape"). With these conditions a PC before this change makes the same verdict and the same limit for each exe: an exe in a Blocked category is blocked through its own rule, and an exe without a rule is in Unknown in both versions.

One function serves three places, so they cannot disagree:
1. **The PC table** keeps the legacy form in the old columns `category` and `is_blocked` (D8).
2. **The server revision** for a device without `category_modes` (D9).
3. **The server 409 check** (D10).

### D8. PC storage: new truth columns, old columns as the Legacy Shape
- `app_rules.app_category TEXT NULL` and `app_rules.exception TEXT NULL` are the truth for this version. `app_rules.category` and `app_rules.is_blocked` hold the Legacy Shape. The repository writes all four in one transaction: at each insert and change of a rule, and for each rule of a category at a change of its Category Mode.
- An older version can write a row after a rollback: a new row has `app_category` and `exception` NULL, and a changed row has old truth columns. So the reader of this version checks each row: if the truth columns are NULL, or if the Legacy Shape of the truth columns differs from the stored `category` and `is_blocked`, an older version wrote the row last. Then the reader takes `category` and `exception = is_blocked ? block : inherit`, and the next write of the row stores both forms again. So a rollback and a new update lose no block and no change of the parent.
- A version before this change reads only `category` and `is_blocked`. After a rollback it thus blocks each exe that this version blocked (spec "The stored rules stay readable for an older version"). It reads the browser rules as Unknown with the block on, which is the state before this change.
- The App Limit columns and the `UNIQUE` index do not change. The rule ids stay, so `LimitStatus.Key` (`rule:{id}`) and the warnings of the day stay.
- `app_categories.mode` (D1). The older version ignores the column and skips the row Browser.
- The migration adds the columns with `ALTER TABLE ... ADD COLUMN` in the existing column list of `DatabaseManager` (as `is_blocked` was added). No table rebuild.
- *Rejected:* store `Browser` in `category` and drop `is_blocked`. A rollback would skip each Browser row (`GetAllRows` refuses the unknown name), and Chrome would run: fail open.

### D9. Policy Revision fields and the feature `category_modes`
- `PolicyAppCategory` gets `[JsonPropertyName("mode")] string? Mode = null`, and `PolicyAppRule` gets `[JsonPropertyName("exception")] string? Exception = null`, both with `JsonIgnore(WhenWritingNull)` and a constructor default (else `PolicyJson` makes them required, category-breaks D10.1). In both shapes `isBlocked` is the legacy block of D7 (the Effective Block, false for a folder rule that cannot carry a block).
- The new PC: `mode` null keeps the stored mode; `exception` null gives `block` for `isBlocked` true, else `inherit`; a revision without Browser in `appCategories` keeps the stored row Browser (ADR 0017 decision 6). `PolicyContentValidator` checks the values (spec "Refuse a revision with an invalid mode or exception").
- The PC adds `category_modes` to its `features` (`PolicyFeatures.Known`) in the build step that enforces the modes, not before (as the note of category-breaks: "`PolicyFeatures.Known` stays empty until the PC applies and enforces the rules").
- The server reports `category_modes` and builds each revision per device:
  1. The device reports `category_modes`: the full shape (modes, exceptions, Browser).
  2. Else, if the Legacy Shape is exact: the Legacy Shape, with no guard key. A v1.7.4 PC applies it and enforces the same.
  3. Else (a downgrade or a race): the full shape and `policy_requires` with `category_modes` (and `category_breaks` if that guard applies). The older PC refuses it (ADR 0017 decision 1).
- *Rejected:* the guard key on each revision of a server of this version. After the server update each paired PC before this change would refuse each revision (the 15 browser rules are in Browser), and would get no Bonus Grant and no schedule change until its update.
- *Rejected:* one document with old and new fields side by side (`appCategories` without Browser plus a second list). It doubles the policy in each revision and keeps two sources of truth on the new PC.

### D10. The server refuses a change that an older PC cannot enforce
Each route that changes a Category Mode, an App Rule or a Category Break Rule computes, before it stores, the Legacy Shape of the policy after the change for each paired, not removed device without `category_modes` (a device that never sent features has none). A rule with `device_scope` checks only its device. If one of them is not exact, the route answers 409 with the German text of the spec and the device names, and stores nothing. This applies ADR 0017 decision 3 to global items: one older PC stops the change for all PCs, and the text tells the parent which PC to update or remove.
- *Rejected:* accept the change and send the guard key to the older PC. That PC would then get no revision at all (also no Bonus Grant) until its update, and the parent sees only "PC hinkt hinterher" in the device list. Decision 5 of the parent in `proposal.md`.

### D11. A mode change is a block change
`CategoryRepository.SetMode` writes the mode and the Legacy Shape columns of the rules of that category in one transaction, then calls `CategoryConfigCache.Invalidate()`. The snapshot carries the modes, so its new build time is the new block epoch of `BlockEnforcer`: a process of the category that started before the change is a Suspend, never a Close. `SuspensionPlanner` resumes a blocked record when `IsBlocked` turns false and the exe has time left, as for a rule change today. No new suspension path and no new WinAPI call.

### D12. Admin routes on both hosts
- `GET /api/admin/categories`: each item gets `mode` (`"allowed"` or `"blocked"`) and `modeEditable` (false for System and Unknown). Browser is in the list.
- `PUT /api/admin/categories/{category}/mode` with `{ "mode": "blocked" }` → `200 { "success": true }`; `400` for System, Unknown or an unknown value; `409` on the server (D10). The existing `PUT /api/admin/categories` for the limits does not change.
- `GET /api/admin/app-rules`: each rule gets `exception`; `blocked` stays and is now the Effective Block (read only).
- `POST /api/admin/app-rules`: optional `exception` (default `inherit`). `PUT /api/admin/app-rules/{id}`: optional `exception`; a missing value keeps the stored one. A body with `blocked` and without `exception` gets `400` with "Bitte lade die Seite neu.", so an open page of the old version cannot silently drop a block.
- On the server the same routes below `/api/admin/devices/{deviceId}`, with the 409 of D10. The deny-by-default gate of `AdminRoutePolicy` covers them; in Server Mode the PC answers 403 as for each admin route.

### D13. Web admin
`CategoriesPanel.tsx` (page "Kategorien & Apps", route `#/apps`), with the classes of `src/styles.css` and lucide icons (ADR 0018):
- The table of the categories gets a column "Modus" with a select "Erlaubt" / "Gesperrt". For System and Unknown the select is disabled and shows "Erlaubt" with the hint "System und Unbekannt kann man nicht sperren." The change saves through the save bar of the page, as a limit does.
- The column "Sperre" of the rules becomes "Ausnahme" with a select "Wie Kategorie" / "Immer erlauben" / "Immer sperren". A rule with the Effective Block shows a badge "gesperrt" with the lucide icon `Ban`. The badge "Standard-Browser" stays. The text `packageNoBlock` goes away.
- `CategorySelect` lists Browser ("Browser"), also in the App Usage table and in the card "Pausen".
- New strings in `de.ts`, for example `colMode: 'Modus'`, `modeAllowed: 'Erlaubt'`, `modeBlocked: 'Gesperrt'`, `modeLockedHint: 'System und Unbekannt kann man nicht sperren.'`, `colException: 'Ausnahme'`, `exceptionInherit: 'Wie Kategorie'`, `exceptionAllow: 'Immer erlauben'`, `exceptionBlock: 'Immer sperren'`, `effectiveBlocked: 'gesperrt'`. `blockedHint` becomes "Gesperrt: Parental Control schließt das Programm sofort beim Start, und das Kind bekommt eine Nachricht. Ein Programm, das schon läuft, pausiert. Die 15 Standard-Browser sind in der Kategorie „Browser“, die gesperrt ist. System-Regeln und Programme von Windows und Parental Control kann man nicht sperren."
- The 409 text of the server shows as an error notice. No raw HTML, no runtime `<style>`.

### D14. Usage summaries and an older server
`DeviceProtocol` maps the Category Usage of Browser to Unknown in the upload when the server does not report `category_modes` (the PC reads the features from its last server answer, `ServerContact`). Before the first answer after a start, the PC holds the upload until it knows the features. A server of this version accepts Browser in a usage summary.

### D15. Pairing
The PC sends its policy in the full shape at a Pairing. A server before this change refuses the category Browser, the Pairing fails, and the Admin app shows the error text of the server. The release order (server first) makes this rare. A server of this version runs the migration of D6 on a first policy without `exception` (a PC before this change) before it stores the rules for that device.

### D16. ADR 0020
D7 to D10 bind each later change of the policy format: a new restricting item first gets a Legacy Shape for older PCs, and the guard key only when that shape is not exact. This extends ADR 0017 and is hard to reverse, so it gets ADR 0020 "Legacy Shape of the policy for older PCs". `CLAUDE.md` then names 0021 as the next number.

### D17. Data summary
- PC (`data.db`): `app_categories.mode`, `app_rules.app_category`, `app_rules.exception` (ALTER TABLE ADD COLUMN); setting key `category_modes_migrated`; `app_rules.category` and `app_rules.is_blocked` keep the Legacy Shape. No new event type: a refused revision uses `SERVER_SYNC` as today.
- Server (`server.db`, one new schema step): `app_categories.mode`, `app_rules.exception`, the row Browser, and the migration of D6 on the stored rules. The server stores the truth in `app_rules.category` (it has no rollback to an older schema: the older image refuses the newer schema).

### D18. What the build changed (2026-12-15)
The build took the safest option where D1 to D17 were not complete. Each point changes nothing in the decisions of the parent.
1. **Pairing with the browsers allowed (D6, D15).** If the server has Browser on Allowed and a PC before this change pairs, the move of its blocked browser rules to Browser with `inherit` would end their block. So the migration of a first policy moves no rule in this case: the rules stay in Unknown with `block`. `PlanCategoryModeMigration(rules, browserMode)` gets the stored mode.
2. **The first feature report (D9, D15).** A PC names its features only in a poll, and the first revision is built before it. The first policy of a PC with this change has the field `mode`, so the server stores `category_modes` for this device at the Pairing. The next poll replaces the value.
3. **The shape of the newest revision (D9).** The features of a device can change without a change of the policy (an update or a rollback of the PC). If the newest revision has the wrong shape for the features in a poll, the server builds a new revision in the correct shape at that poll. Without it an updated PC would keep the Legacy Shape until the next change of the parent.
4. **The 409 check (D10)** also runs at the delete of a rule, and it looks at the state after the change, not at the cause. If the shape is already not exact (a PC that the parent downgraded), the server refuses each change of a rule or a mode that keeps it not exact. The way out is the update or the removal of that PC, or the change that makes the shape exact again.
5. **The warning in the device list (D9).** The device list has the field `categoryModesWarning` beside `categoryBreaksWarning`.
6. **The server schema (D17).** The schema step writes the row Browser only if the server already has categories: the first Pairing fills an empty table. The step drops `app_rules.is_blocked`, because the older image refuses the newer schema.
7. **A blocked Package Rule on the PC (D7, D8).** The projection keeps the block of a Package Rule in `is_blocked`, so a rollback to v1.7.4 still blocks the Store exe at run time. The shape is not exact, so a server never sends it to an older PC.
8. **A rule that v1.7.4 unblocked (D8).** It reads as `inherit`, so it follows the mode of its category. If the category is Blocked, the rule is blocked again after the new update. This is more enforcement, not less; the parent can set `allow`.
9. **The first upload (D14).** The usage loop checks every 2 seconds for the first server answer, so the hold does not delay the first upload by a full interval of 5 minutes. The sum of Browser and Unknown is at most 1440 minutes, because the server refuses a larger value.

10. **A file rule for a protected file name (D7).** The first design gave `isBlocked` false for `msedgewebview2.exe` and the exe names of Parental Control, and called the shape exact. The code review found that a v1.7.4 PC then runs a renamed game that this version blocks. Now such a rule with the Effective Block makes the shape not exact, and the PC keeps the block in `is_blocked` for a rollback.
11. **The order of the save bar (D13).** The web admin saves the rules before the modes. So an app with a new "Immer erlauben" is not suspended between two requests of one save.
12. **A new connection holds the upload (D14).** The hold starts again at each new connection, because a new Pairing can change the server without a restart of the service.

## Risks / Trade-offs

- [The parent sets Games to Blocked while the child plays.] → The game is suspended within 70 seconds and stays open (D11); a new start closes. The child gets the blocked-program message one time per program and day.
- [A Blocked category stops a helper exe that a rule puts into it, for example a launcher service of a game.] → Only exes that a rule puts into the category. The parent sees the closed starts in the card "Gesperrte Programme" and sets `allow` on the helper.
- [Store games in a Blocked Games category are closed at their start.] → This is the intent (D4). A VM 103 check confirms that the close of a Store game leaves no broken package state, as today's blocked file rule for a Store exe.
- [An older PC stops the parent's change on the server (D10).] → The 409 text names the PC; the parent updates or removes it. Decision 5 of the parent in `proposal.md`.
- [The Legacy Shape columns and the truth columns disagree after a bug.] → One function writes both in one transaction (D7, D8); a Domain test checks the projection, and a Windows test checks the stored columns after each repository call.
- [A rollback with Browser Allowed counts browser time in Unknown on the older version.] → Accepted: the older version knows no Browser. It does not block more or less than the Legacy Shape says.
- [Two category names in one tick: a mode change and a limit end.] → The planner keeps the first reason in the order block, limit, Category Break, as today.

## Migration Plan

1. Release a server image with this change first. It migrates its rules (D6), reports `category_modes`, and sends each PC before this change the exact Legacy Shape. The paired v1.7.4 PCs keep their full policy.
2. Release the PC version. Its first start migrates the local rules (D6). At its first poll it reports `category_modes` and gets the full shape.
3. Release notes: browsers are now the category "Browser", blocked by default; a parent can allow them with a limit. Update the Policy Server before the PCs. The server refuses a change that an older PC cannot enforce.
4. Rollback of a PC: install the previous version. The service stop resumes all Suspended Apps; the older version reads the Legacy Shape columns and blocks the same exes (D8). Rollback of the server: the older image refuses the newer schema; keep a copy of `/data` before the update.
5. Archive this change before `app-definitions`, because that change builds on the Rule Exception and the Category Mode.
