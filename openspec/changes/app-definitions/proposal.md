# Proposal

## Why

Today an App Rule is one pattern with its own category, App Limit and exception. A game with a launcher (for example a launcher exe and a game exe in two folders) needs two rules, and the parent must keep their category, App Limit and exception equal by hand. The parent also sees patterns (`RobloxPlayerBeta.exe`, `C:\...\steamapps\common\`), not program names, and must type a path to add a rule. The parent approved a concept on 2026-12-11: an "App" with a name, one or more matches, and one category, one App Limit and one exception, and a Programs page that shows the Apps by category with today's use. This change builds on the change `category-allow-deny` (the Browser category, the Category Mode and the Rule Exception) and must be archived after it.

## What Changes

- New **App**: an App Label that the parent sets, one or more App Rules (the matches: an exe file name, a folder prefix or a Store Package Family Name), and one App Category, one App Limit and one Rule Exception for all of its rules. A launcher and its game exe in one App share the category, the App Limit and the exception.
- An **App Rule** is now one match of an App. The rule precedence does not change (file → package → longest folder; no match = Unknown): it selects one App Rule, and the App of that rule gives the category, the App Limit and the Rule Exception.
- Two Apps cannot have the same match (the same match type and pattern). The server and the PC refuse it with a German text that names the other App. Two different matches of two Apps that both match one exe stay possible; the rule precedence decides, and the dialog shows which App gets the exe.
- The **App Label** is trusted text of the parent. It is not the App Name of `app-usage`, which comes from the exe and is untrusted. The App Label never matches an exe; it is shown as text only. The App Limit messages to the child name the App Label.
- The App Limit keeps its meaning of today: a limit for the exes of the App, compared with the Category Usage of the category of the App.
- Migration (PC and server, one time): each App Rule becomes an App with one rule and the same id. The App Label is a fixed label for a default rule; else the App Name of the exe if the exe is in a folder that only an administrator can change (the WindowsApps folder, Program Files, the Windows folder); else a name from the pattern.
- The PC keeps a copy of the category, the App Limit and the exception of the App on each of its rules, so an older version reads the same policy after a rollback. A Policy Revision gets the optional list `apps`; the list `appRules` stays with one rule for each match. So a PC before this change enforces the same, and no guard key is needed.
- New page **Programme** (`#/programme`, replaces "Kategorien & Apps"; `#/apps` opens it) on both hosts: a section for each category with its mode, its limit and its use today; the Apps of the category with their App Label, matches, exception, App Limit and use today; a search field; a box "Neue Programme" on top with the programs without a rule that the child used in the last 7 days (one click sets a category or blocks); and a dialog "App hinzufügen" that offers the programs that the PC saw in the last 30 days, so the parent selects one instead of a typed path. A typed pattern stays possible.
- The App Usage table of the page "Nutzung" assigns a category through the App of the row (or a new App).
- New terms in `GLOSSARY.md`: App, App Label. Changed: App Rule, App Limit, App Name.
- ADR 0019 records the data model.

Out of scope:
- A match by the publisher signature of the exe (the signing certificate). A later idea: one rule for each exe of one publisher.
- An App Limit that counts only the time of its own App. That needs a usage counter per App; the App Limit compares with the Category Usage as today. Decision 1 of the parent in `proposal.md`.
- Apps per Restricted User. Apps are global, as the App Rules are today (on the server: for all PCs or for one PC).
- An automatic category for a new program (AI classification, roadmap stage 4).
- Changes to the blocked-program message: it names the exe file name as today.
- The Admin app (WPF). It has no rule editor.

## Capabilities

### New Capabilities
- `app-definitions`: the App, the App Label, the rules of an App, the conflict rules, the migration, the Programs page with the box "Neue Programme" and the dialog "App hinzufügen", and the admin routes of Apps.

### Modified Capabilities
- `app-categories`: an App Rule is a match of an App; the App Limit is on the App; the web admin edits Apps; the App Usage table assigns a category through an App.
- `blocked-programs`: the Rule Exception is on the App; the admin API sets it on the App.
- `category-limits`: the App Limit messages name the App Label.
- `server-mode`: the field `apps` of a Policy Revision and the apply on the PC.
- `policy-server`: the storage of Apps with their device scope, the revision, the Pairing and the routes.

## Impact

- Domain: new `Apps/App` (label, category, App Limit, exception, rules), `AppLabel` (check and clean), `AppMigrationPlan`, `SeenProgram` and the suggestion from `AppRuleTarget`; `AppRule` gets `AppId`; `CategoryResolver` returns the App; `LimitStatus.Key` uses the App id; `PolicyRevisionDocument` (`apps`), `PolicyContentValidator`; `CategoryDefaults` (fixed labels).
- Core: new table `apps`, column `app_rules.app_id`, setting key `apps_migrated`, `AppRepository`, the copy columns of `app_rules`, `PolicyContentReader`, `PolicyRevisionStore`.
- Service: routes `/api/admin/apps` and `/api/admin/apps/seen` (the old `/api/admin/app-rules` routes go away), the App Limit texts.
- Server: table `apps`, column `app_rules.app_id` (one schema step with the migration), the revision builder, the Pairing, the routes.
- Web admin: new `views/ProgramsPage.tsx` and its parts (`ProgramsSection`, `NewProgramsBox`, `AddAppDialog`), the router and the nav of both hosts, the API types, `de.ts`; `CategoriesPanel.tsx` goes away; `ActivityPanel` (App Usage table) uses the App routes.
- No new WinAPI call.
- Release order: after `category-allow-deny`; the server first, then the PCs.

## Decisions of the parent (2026-12-15)

The parent answered the open questions of this proposal.

1. **The App Limit compares with the time of the whole category** (design D4), as today. A limit that counts only the time of one App is a separate change after this one.
2. **The migration takes the App Name only from exes in folders that only an administrator can change** (design D6).
3. **"Neue Programme" shows the last 7 days and at most 10 programs** (design D13).
4. **Removing the last rule of an App is refused** (design D3). The parent deletes the App instead.
5. **App Labels are unique in one scope** (design D5).
