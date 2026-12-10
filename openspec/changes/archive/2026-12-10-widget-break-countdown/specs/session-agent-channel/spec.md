# Spec Delta

## ADDED Requirements

### Requirement: The status answer carries the Break Countdown
The status answer of a Restricted User SHALL carry the field `breakInSeconds`: the seconds until the next Break starts. The service SHALL compute it only from its own state: the Break Rule with Breaks Off Today, the break state, the Break Point that the next break tick uses, and the remaining Allowance Time and Schedule Window. The value SHALL be the minutes of Continuous Use before the Break Point times 60, less the seconds since the last count of the session (at most 59), and at least 0.

#### Scenario: Even break pacing
- **WHEN** the Break Rule is "45 minutes of use, 10 minutes of break", the Break Plan gives blocks of 40 minutes, and Continuous Use is 28 minutes at the last count, 20 seconds ago
- **THEN** the status answer has `breakInSeconds` 700

#### Scenario: Bonus Minutes change the plan
- **WHEN** the parent grants Bonus Minutes, no break warning of the cycle went out, and the Break Plan of the new time gives another Break Point
- **THEN** the next status answer gives the seconds to the new Break Point, also before the next break tick stores it

### Requirement: The Break Countdown is null when no Break comes
The field `breakInSeconds` SHALL be null if the Break Rule is off, if Breaks Off Today applies, if a Break runs, if the Allowance Time or the Schedule Window already ended, or if one of them ends at the Break Point, before it, or 5 minutes or less after it. The status answer of a user that is not a Restricted User SHALL NOT carry a value. An agent without this change SHALL get the status answer without an error.

#### Scenario: Day ends before the Break
- **WHEN** the Break Point is in 12 minutes and the Allowance Time ends in 15 minutes
- **THEN** the status answer has no `breakInSeconds`, and no Break starts

#### Scenario: Running Break
- **WHEN** a Break of the child runs
- **THEN** the status answer has no `breakInSeconds`

#### Scenario: Agent data
- **WHEN** the agent of the child sends a status poll with a field `breakInSeconds`
- **THEN** the service ignores the field, and no Break Point and no Break changes
