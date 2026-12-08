# Spec Delta

## ADDED Requirements

### Requirement: No Break on a day with Breaks Off Today
On a day with Breaks Off Today of the user (change `bedtime-extension`), the service SHALL apply the Break Rule as off: no Continuous Use count, no warning and no Break. The stored rule, the admin API and the policy keep the rule of the parent. When the day off starts, the service ends a running Break as the end by the parent does. When it ends (next day or the parent), a new cycle starts at 0.

#### Scenario: Day off
- **WHEN** the user has Breaks Off Today and uses the PC for 60 minutes with the Break Rule 45/10
- **THEN** no warning and no Break comes, and `GET /api/admin/breaks` still shows the rule 45/10 on with `offToday` true

#### Scenario: Next day
- **WHEN** the next day of the Control Time Zone starts
- **THEN** Continuous Use is 0 and the Break Rule applies

#### Scenario: Running Break at the start of the day off
- **WHEN** a Break runs and the day off starts
- **THEN** the Break ends and the session stays locked until the child unlocks it

### Requirement: The breaks routes show the day off
Each item of `GET /api/admin/breaks` on the PC and on the Policy Server SHALL contain `offToday` (true on a day with Breaks Off Today), and the admin card SHALL show "Heute aus" for such a user.

#### Scenario: Admin card
- **WHEN** the parent opens the breaks card on a day with Breaks Off Today
- **THEN** the card shows "Heute aus" and the stored rule
