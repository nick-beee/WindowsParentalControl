# 20. Legacy Shape of the Policy for Older PCs

## Status
Accepted (2026-12-15, PR #179, change `category-allow-deny`). The design is in `openspec/changes/category-allow-deny/design.md` (D7 to D10, D16). It extends ADR 0017.

## Context
ADR 0017 protects an older PC from a new restricting item: the server adds the guard key `policy_requires`, and the older PC refuses the whole revision. This is correct for an item that a parent adds to one PC. It is wrong for a change of the shape of items that each revision has. The change `category-allow-deny` moves the 15 default browser rules into the new category Browser, and a PC before that change refuses each revision that names an unknown category. With only ADR 0017, each paired older PC would refuse each revision from the update of the server until its own update: no Bonus Grant, no schedule change, no Bedtime Extension. A paired PC of v1.7.4 is in the field.

The same problem exists on the PC itself. A rollback to an older version reads the rule table of the newer version. An older version skips a rule with an unknown category, so a rollback would let the browsers run.

## Decision
1. **A new policy shape gets a Legacy Shape.** When a change adds a value that an older PC does not know to an existing item (a category, a field with a new meaning), the change also defines a pure projection of the new policy into the shape that the older PC reads: the Legacy Shape. The projection has a flag `Exact`: true when the older PC makes the same block, limit and break decision for each exe as the newer PC.
2. **The server sends the Legacy Shape to a PC without the feature.** For a device that does not report the Policy Feature of the change, the server writes each revision in the Legacy Shape if it is exact, without a guard key.
3. **The guard key only when the Legacy Shape is not exact.** If it is not exact (a downgrade, a race), the server writes the full shape and the guard key of ADR 0017. The older PC refuses it and keeps its last policy.
4. **The server refuses a change that makes the Legacy Shape not exact.** For each paired, not removed device without the feature, the server computes the Legacy Shape of the policy after the change. If one is not exact, the route answers 409 with a German text that names these devices, and stores nothing. This is ADR 0017 decision 3 for global items.
5. **The PC table keeps the Legacy Shape.** The PC keeps the old columns in the Legacy Shape and adds new columns for the truth. One transaction writes both. A row that an older version wrote last (its truth columns are empty, or the projection of its truth differs from its old columns) is read from the old columns.
6. **One function.** The PC table, the server revision and the server check use the same projection, so they cannot disagree.

### Rejected alternatives
- **Only the guard key of ADR 0017.** Each older PC stops each sync at the server update.
- **Old and new fields in one document** (for example a second list of categories). The revision carries the policy two times, and the newer PC has two sources of truth.
- **A new category name in the old column.** An older version after a rollback skips the row: fail open.

## Consequences
- The release order stays: the server first, then the PCs. The server update no longer stops the sync of older PCs.
- Each later change of the shape of an existing item writes a Legacy Shape projection with tests of the `Exact` flag, or states why the change needs only the guard key.
- The parent can see why the server refuses a change, and which PC to update.
- The PC keeps redundant columns. A later change can drop them when no supported rollback target reads them.
