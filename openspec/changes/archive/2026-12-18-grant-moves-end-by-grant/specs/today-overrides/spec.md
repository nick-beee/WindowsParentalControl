## MODIFIED Requirements

### Requirement: The Fitting End of an approval
For a grant of N minutes of today, the service SHALL compute the Fitting End as the earlier of two ends, rounded up to 5 minutes, at most 23:59:
- the end of the time: the later of now and today's start, plus the remaining Allowance Time with the N minutes, plus the Breaks of the Break Plan of that time and one more Break;
- the end of the grant: the later of now and today's end, plus N, plus the Breaks of the Break Plan of N and one more Break.
There is no Break if the rule is off or off today. So a grant moves today's end only by the granted time and the Breaks in it, not by all the remaining Allowance Time.

#### Scenario: Real case
- **WHEN** it is 19:25, today's end is 20:00, 20 minutes of Allowance Time are left, the parent approves 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:15

#### Scenario: Breaks in the time
- **WHEN** it is 18:00, today's end is 19:00, 0 minutes are left, the parent approves 60 minutes and the Break Rule is 45/10 on
- **THEN** the Break Plan of 60 minutes has one Break, the running cycle adds one more, and the Fitting End is 19:20

#### Scenario: Time fits
- **WHEN** the Fitting End is not later than today's end
- **THEN** the grant does not move today's end

#### Scenario: Unused Allowance Time
- **WHEN** it is 19:30, today's end is 20:00, 120 minutes of Allowance Time are left, the parent gives 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:30, not 22:00

#### Scenario: Breaks in the granted time
- **WHEN** it is 19:30, today's end is 20:00, 90 minutes are left, the parent gives 30 minutes and the Break Rule is 45/10 on
- **THEN** the Break Plan of 30 minutes has no Break, the running cycle adds one, and the Fitting End is 20:40

#### Scenario: After the end with time left
- **WHEN** it is 20:10, today's end was 20:00, 120 minutes are left, the parent gives 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:40

### Requirement: The inputs of the Fitting End
The inputs of the Fitting End SHALL be the values at the moment of the grant: "now", the remaining Allowance Time before the grant, and the N minutes of the grant. The extra Break of the Fitting End covers the Continuous Use of the running cycle. Without a daily allowance below 1440 minutes there is no end of the time, and the Fitting End SHALL be the end of the grant. A grant of 0 minutes has no Fitting End.

#### Scenario: A Break near the grant
- **WHEN** it is 10:14, today's end is 10:20, 1 minute is left, the parent approves 15 minutes, the Break Rule is 45/10 on and the child used the PC for 39 minutes without a Break
- **THEN** the Fitting End is 10:40, so the Break of 10 minutes comes and the child still uses all 16 minutes

#### Scenario: No daily allowance
- **WHEN** it is 19:30, today's end is 20:00, the day has no daily allowance below 1440 minutes, the parent gives 30 minutes and the Break Rule is off
- **THEN** the Fitting End is 20:30 and the grant moves today's end to 20:30
