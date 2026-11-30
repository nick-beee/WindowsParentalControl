# Spec Delta

## MODIFIED Requirements

### Requirement: Admin API for Breaks
The system SHALL have the routes `GET /api/admin/breaks` (Break Rule and state of each Restricted User), `PUT /api/admin/breaks/{userId}` (`enabled`, `useMinutes`, `breakMinutes`) and `POST /api/admin/breaks/{userId}/end`. Each route SHALL require an Admin Session. A value out of range SHALL give status 400 and no change. A user that is not a Restricted User SHALL give 404. In Server Mode the routes `PUT /api/admin/breaks/{userId}` SHALL refuse a change with status 409 as server-mode "Local editors are read-only in Server Mode" states, and the Policy Server SHALL offer the same change; `GET` and `POST .../end` SHALL work as before.

#### Scenario: Read the rules
- **WHEN** the parent sends `GET /api/admin/breaks` with a valid Admin Session
- **THEN** the response lists `Kid` with `enabled`, `useMinutes`, `breakMinutes`, `continuousUseMinutes` and `breakEndsAt` (null when no Break runs)

#### Scenario: Value out of range
- **WHEN** the parent sends `PUT /api/admin/breaks/{userId}` with `useMinutes` 5
- **THEN** the system answers with status 400 and keeps the old Break Rule

#### Scenario: Child ends its own Break
- **WHEN** a process of the Restricted User sends `POST /api/admin/breaks/{userId}/end` to `127.0.0.1:5050` without an Admin Session
- **THEN** the system answers with status 401 and the Break continues

#### Scenario: No Break runs
- **WHEN** the parent sends `POST /api/admin/breaks/{userId}/end` and no Break of that user runs
- **THEN** the system answers with status 409 and changes nothing


### Requirement: Admin page for Breaks
The web admin SHALL show for each Restricted User the Break Rule (on or off, N, M) with fields that the parent can change, and the state: the Continuous Use, or the end time of a running Break. For a running Break, it SHALL show a button that ends the Break. The settings of the web admin SHALL include `telegram_notify_break` and the three break texts. In Server Mode the web admin of the PC SHALL show the Break Rule read-only with the German server text, and the end button SHALL work as before; the web admin of the Policy Server SHALL let the parent change the rule.

#### Scenario: Parent changes the rule on the page
- **WHEN** the parent sets N to 30 and M to 5 for `Kid` on the page and saves
- **THEN** the page sends `PUT /api/admin/breaks/{userId}` with the three fields, and the system stores the new Break Rule

#### Scenario: Parent ends a Break on the page
- **WHEN** a Break of `Kid` runs and the parent clicks the end button and confirms
- **THEN** the page sends `POST /api/admin/breaks/{userId}/end`, the Break ends, and the session stays locked until the child unlocks it
