# 19. Apps with Several App Rules

## Status
Proposed (change `app-definitions`, 2026-12-11). The design is in `openspec/changes/app-definitions/design.md` (D1, D5 to D9). It builds on the change `category-allow-deny` and ADR 0020.

## Context
Until now an App Rule was one pattern (an exe file name, a folder prefix or a Store Package Family Name) with its own App Category, App Limit and block. A program with a launcher and a game exe needed two rules, and the parent had to keep their values equal by hand. The parent saw patterns, not names. The only name of a program was the App Name of the App Usage, which comes from the exe and is untrusted: the child can choose the version information of an exe in its own folders.

An App Limit is a threshold for the exes of a rule on the Category Usage of its category, not a count of the time of one program. So two rules with the same category and App Limit act like one limit for both.

A Policy Server serves PCs of different versions, and a PC can go back to an older version (ADR 0017, ADR 0020).

## Decision
1. **The App owns the values.** An App has an App Label, one or more App Rules, one App Category, an optional App Limit and one Rule Exception. An App Rule is one match of an App. The rule precedence (file → package → longest folder) selects one rule, and its App gives the values.
2. **One match, one App.** A match (match type and pattern) belongs to at most one App; a second App with the same match is refused. An App has at least one rule.
3. **The App Label is trusted text of the parent.** Only a parent action sets it. The App Name of an exe never changes it and never matches. A migration takes the App Name only from an exe in a folder that only an administrator can change; else it takes a name from the pattern.
4. **The App Limit keeps its meaning.** It stays a threshold on the Category Usage. A count per App is a later decision.
5. **Each rule keeps a copy of its App.** On the PC, each App Rule row keeps the category, the App Limit, the Rule Exception and the Legacy Shape of its App, written in the same transaction as the App. An older version after a rollback enforces the same.
6. **The revision carries the Apps and the flat rules.** A Policy Revision has the optional list `apps` and the list `appRules` with one rule for each match and the values of its App. A PC that does not know `apps` reads `appRules` and enforces the same, because of decision 4. So the Apps need no guard key and no Policy Feature.

### Rejected alternatives
- **A group name on each rule, with values per rule.** The values of one group could differ, and the parent would see three App Limits for one program.
- **`apps` without `appRules` in the revision.** Each older PC would lose all rules.
- **A guard key for `apps`.** The flat rules are exact; a guard key would stop the sync of older PCs for no gain.
- **The App Name of each source as the label of a migrated App.** A program in a folder of the child could choose its own label in the parent's list.

## Consequences
- The parent edits programs, not patterns, on the page "Programme".
- The PC keeps redundant per-rule columns. A later change can drop them when no supported rollback target reads them.
- A later per-App usage limit is a new decision that changes the meaning of decision 4; it then needs a guard key, because the flat rules would no longer be exact.
- A later match by the publisher signature becomes a fourth match type of an App Rule, under the same precedence rules.
