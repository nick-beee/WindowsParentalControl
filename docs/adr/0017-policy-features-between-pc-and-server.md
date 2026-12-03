# 17. Policy Features Between the PC and the Policy Server

## Status
Accepted (change `category-breaks`, 2026-12-01; archived 2026-12-03). The orchestrator decided the details under the user's delegation and approved the proposal (PR #120). The design is in `openspec/changes/archive/2026-12-03-category-breaks/design.md` (D10). The build: PR #122 (the guard key, `PolicyFeatures`, the field `categoryBreakRules`), PR #123 (the enforcement on the PC), PR #124 (Server Mode on the PC: the `features` poll parameter, the apply, `end_category_break`) and PR #125 (the Policy Server and the web admin). The VM runs of group 8 in `tasks.md` passed: `docs/test-runs/2026-12-02-category-breaks-vm102.md`, `docs/test-runs/2026-12-02-category-breaks-vm103.md`, `docs/test-runs/2026-12-02-foreground-history-and-signout-vm102.md`, `docs/test-runs/2026-12-03-server-telegram-vm103.md` (8.11 to 8.13 and the Telegram part of 8.8) and `docs/test-runs/2026-12-03-vm102-gate-9.2-category-breaks-69.md` (8.4, 8.6 and the web admin part of 8.8).

## Context
A Policy Server serves PCs of different versions: the parent updates the server and the PCs at different times, and a PC can also go back to an older version. The PC parses a Policy Revision with `PolicyJson`, which ignores an unknown property, so that a newer server can add a field. For a field that restricts the child, this is fail open: an older PC drops a Category Break Rule without an error and enforces fewer limits than the parent set. The same PC refuses a whole revision for a settings key outside its allowlist and refuses an unknown Server Command kind. The settings of the server are global, so a new settings key goes to each PC. Until now the server reported its features to the PC (`features`, change `server-telegram`), but the PC reported nothing to the server.

## Decision
1. **A new restricting field goes with a guard key.** When a revision contains a new item that restricts the child and that an older PC does not know, the server adds the settings key `policy_requires` with the names of the needed policy features, separated by commas. A PC before this ADR refuses the key because it is not in its allowlist. A PC with this ADR refuses the revision if it does not know one of the names. In both cases the PC keeps its last applied policy and shows the refusal. The key is never stored and never comes from the settings of the parent. The first name is `category_breaks`.
2. **The PC reports its policy features in each poll.** The poll target gets the query parameter `features`. The query is part of the signed canonical string of the device request, so the server can trust it as the statement of that device. The server keeps the names of the last valid poll per device.
3. **The server refuses a policy item that the device cannot enforce.** For a device without the feature, the admin route answers 409 with a German text, and the card says that the PC needs an update first. So the guard key of decision 1 reaches an older PC only after a downgrade or a race.
4. **A new action is a new Server Command kind.** A new optional field on an existing kind is permitted only if an older PC that ignores it still does the right action. Else the action gets a new kind, which an older PC refuses.
5. **A new settings key goes only to a device that knows it.** A change that adds a settings key (for example an editable child text) must filter the settings per device by its features, or it must wait until such a filter exists. A global new key would make each older PC refuse each revision.
6. **A missing new field from an older server keeps the local value.** The PC treats a missing field (null) as "the server does not know it" and keeps its stored rows. The newer server always sends the field, also as an empty list.

### Rejected alternatives
- **Rely on "ignore an unknown property"**: fail open for each new limit.
- **A format version number in the revision**: a PC before this ADR does not check it.
- **The server sends each new field to each PC and hopes that the PCs are updated**: the parent cannot see which PC enforces the rule.
- **A feature header that is not signed**: the server could not trust it as the statement of the device.

## Consequences
- An older PC that gets a revision with the guard key gets no part of it, also no Bonus Grant, until it updates or the parent removes the item. The device list shows the PC as behind and without the feature.
- The order of a release is the server first, then the PCs.
- Each later change that adds a restricting policy item adds a feature name, the guard key on the server, the check on the PC and a test with the allowlist of the release before.
- New settings keys need per-device settings first (decision 5). The child texts of a Category Break are therefore fixed texts of the Language Preset, and the Category Break notice uses the existing setting `telegram_notify_break`.
