# Proposal

## Why

Today the parent can block only one exe pattern at a time. The 15 default browsers are 15 separate block rules in Unknown, and a parent who wants "no games at all this week" must set the block on each games rule. The parent approved a concept on 2026-12-11: each App Category gets a mode (Allowed or Blocked), browsers get their own category, and each App Rule gets an exception to its category mode. This change is the first of two; the change `app-definitions` builds on it.

## What Changes

- New **Category Mode** for each App Category: Allowed (the limits apply, as today) or Blocked (each exe that a rule puts into the category is a Blocked Program). The mode is global, as the Category Limits are. A Blocked category uses the existing block path: a new start of its programs closes at once (a Blocked Start), and a program that already runs is suspended (`NtSuspendProcess`), never closed. The hard rule of `CLAUDE.md` does not change.
- System can never be Blocked. Unknown can never be Blocked in this version, because an allow-list mode stops installers, updaters and helper exes that have no rule.
- New fixed App Category **Browser** (the eighth category). It is Blocked by default and has no Category Limit. The parent can set it to Allowed, also with a Category Limit, App Limits and a Category Break Rule.
- The block switch of an App Rule becomes a **Rule Exception** with three values: "follow the category" (`inherit`, the default), "always allow" (`allow`) and "always block" (`block`). `allow` beats a Blocked category for the exes of that rule; `block` blocks in an Allowed category, as the block switch does today. The rule precedence (file → package → longest folder) still selects one rule, and that rule decides.
- A Package Rule can now have the exception `block` or `allow`, and a Blocked category blocks the Store exes that a Package Rule puts into it.
- Migration (on the PC and on the Policy Server, one time): a default browser rule that still has its seed state (Unknown, block on, no App Limit) moves to Browser with `inherit`. Each other rule keeps its category; a block becomes `block`, no block becomes `inherit`. So the update changes no block and no limit of any exe. A new install writes the 15 browser rules into Browser with `inherit`.
- Rollback safety on the PC: the table `app_rules` keeps the old columns `category` and `is_blocked` in the form that a version before this change reads (the Legacy Shape). So an older version after a rollback still blocks the browsers.
- Server Mode: new Policy Feature `category_modes`. For a PC without it, the server sends each revision in the Legacy Shape (Browser rules as Unknown, `isBlocked` = the effective block, no mode, no exception). The server refuses (409) a parent change that the Legacy Shape of such a PC cannot express, and a revision that cannot be expressed still gets the guard key `policy_requires` = `category_modes`, so an older PC refuses it as a whole and keeps its last policy (ADR 0017). ADR 0020 records the Legacy Shape rule.
- Web admin on both hosts: a mode select per category ("Erlaubt" / "Gesperrt"), and an exception select per rule ("Wie Kategorie" / "Immer erlauben" / "Immer sperren") in place of the block box. The "Standard-Browser" badge stays. The Telegram notice and the child message of a blocked start do not change.
- New terms in `GLOSSARY.md`: Category Mode, Rule Exception, Effective Block, Legacy Shape. Changed terms: App Category, App Rule, Package Rule, Blocked Program, Policy Feature.

Out of scope:
- Unknown as a Blocked category (an allow-list mode). A later change can add it with a list of helper exes that stay allowed.
- A Category Mode per Restricted User or per Device. The mode is global, as the Category Limit.
- A schedule for a Category Mode (for example "games blocked on school days"). The parent changes the mode by hand.
- A web filter or a list of allowed web sites. Browser Allowed means the whole browser runs.
- New child texts or a new Telegram setting. The existing blocked-program message and notice apply (ADR 0017 decision 5).
- Apps with more than one match and the new Programs page: change `app-definitions`.
- A match by the publisher signature of an exe.

## Capabilities

### New Capabilities
(none)

### Modified Capabilities
- `app-categories`: the eighth category Browser, the Category Mode, the Rule Exception, the rules for System and Unknown, the migration of the browser rules, the web admin.
- `blocked-programs`: a Blocked Program comes from the Effective Block (Rule Exception and Category Mode); a mode change acts as a block change; the default browsers are in Browser; a Package Rule can block.
- `server-mode`: the Category Modes and the Rule Exceptions in a Policy Revision, the feature `category_modes`, a PC with an older server.
- `policy-server`: the storage and routes of the modes and exceptions, the Legacy Shape for an older PC, the 409 check, the guard key, the server migration.

## Impact

- Domain (`src/ParentalControl.Domain`): `AppCategory.Browser` (appended after `Unknown`), `CategoryMode`, `RuleException`, the Effective Block in `BlockedStartDecider.IsBlockedProgram` and in the resolver output, `AppRule.Validate`, `CategoryDefaults` (browser seed and migration plan), a new pure `LegacyShape` projection, `PolicyRevisionDocument` (`mode`, `exception`), `PolicyContentValidator`, `PolicyFeatures` (`category_modes`), `CategoryNames`.
- Core: columns `app_categories.mode`, `app_rules.app_category`, `app_rules.exception`; the Legacy Shape columns `app_rules.category` and `app_rules.is_blocked`; the one-time migration; `AppRuleRepository`, `CategoryRepository`, `PolicyContentReader`, `PolicyRevisionStore`.
- Service: the block epoch moves at a mode change; the admin routes `/api/admin/categories` and `/api/admin/app-rules`; the poll `features`; the usage upload to an older server.
- Server: columns `app_categories.mode` and `app_rules.exception` (one schema step with the migration), the revision builder (Legacy Shape and guard key), the 409 check, the routes.
- Web admin: `CategoriesPanel.tsx`, `CategorySelect.tsx`, the API types, `de.ts`.
- No new WinAPI call. The block uses the existing path (WMI `Win32_ProcessStartTrace`, `TerminateProcess` for a Blocked Start, `NtSuspendProcess` and `NtResumeProcess`).
- Release order: the Policy Server first, then the PCs. A PC before this change keeps its full policy through the Legacy Shape.

## Open questions for the parent

Each question has a decision in `design.md`. The parent can change it before the build.

1. **Unknown cannot be Blocked** (design D2). An allow-list mode ("everything without a rule is blocked") stops installers, updaters, game launchers' helpers and Windows tools without a rule. Is "not in this version" correct?
2. **A browser rule that the parent changed stays where it is** (design D6). Example: an unblocked `chrome.exe` in Unknown stays in Unknown with "Wie Kategorie", so it keeps the Unknown limit. If it moved to Browser, it would become blocked again, or (with Browser Allowed and no limit) get more time. Should the parent's changed browser rules move to Browser too?
3. **Browser has no Category Limit by default** (design D5). When the parent sets Browser to Allowed, browsers run without a limit until the parent sets one. Should the switch to Allowed propose a default limit (for example 30 minutes)?
4. **The Category Mode is global** (design D1), for all Restricted Users and, on the server, for all PCs. Is one mode for all children correct?
5. **The server refuses a change for an older PC** (design D10). Example: Browser to Allowed while a paired PC has a version before this change. The parent must update that PC first, or remove it. Is this correct, or should the server accept the change and let the older PC keep its last policy?
