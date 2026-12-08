# Spec Delta

## ADDED Requirements

### Requirement: No Category Break on a day with Breaks Off Today
On a day with Breaks Off Today of the user (change `bedtime-extension`), the service SHALL apply each Category Break Rule of the user as off: no Category Play Time count, no warning and no Category Break. The stored rules keep the values of the parent. When the day off starts, each running Category Break ends as the end by the parent does, and its Suspended Apps resume. When it ends, the Category Play Time starts at 0.

#### Scenario: Day off
- **WHEN** the user has Breaks Off Today and plays a game for 60 minutes with the Category Break Rule 30/10 of Games
- **THEN** no Category Break comes, and the rule stays 30/10 on

#### Scenario: Running Category Break
- **WHEN** a Category Break of Games runs and the day off starts
- **THEN** the Category Break ends and the suspended games resume; no program closes

### Requirement: The category breaks routes show the day off
Each user item of `GET /api/admin/category-breaks` on the PC and on the Policy Server SHALL contain `offToday`, and the admin card SHALL show "Heute aus" for such a user.

#### Scenario: Card
- **WHEN** the parent opens the Category Break card on a day with Breaks Off Today
- **THEN** the card shows "Heute aus" for the user
