# Proposal

## Why

The user reported a bug on 2026-12-29. The child has a daily allowance of 120 minutes and the Break Rule 60/15. The parent gave 15 Bonus Minutes about 2 minutes into the first block. The break countdown went from about 60 to 43 minutes.

The cause is the Break Plan of `even-break-pacing`. The basis of the plan contains the allowance with the Bonus Minutes. So a bonus gives a new plan of all the remaining time: T = 135, k = ceil(135 / 60) = 3, blocks of 45 minutes. The bonus added a Break and moved the next Break earlier.

The user decided on 2026-12-29: "Bonus Minutes never add a Break and never move a Break earlier. All new Bonus Minutes go into the current block (the block before the next Break)." The user chose this over a bonus that the plan spreads over all blocks, and over N as a hard maximum. So a block with Bonus Minutes can be longer than N.

## What Changes

- **Bonus Minutes go into the current block.** New Bonus Minutes move the Break Point of the running cycle later by their minutes. They never add a Break and never move a Break earlier. Example: 120 minutes, 60/15, +15 at minute 2. The blocks are 75 and 60 minutes with one Break, and the countdown shows 73 minutes.
- **The basis of the plan has no Bonus Minutes.** A change of the Bonus Minutes alone gives no new plan. The daily allowance, the Schedule Window end, the day and the rule still give a new plan.
- **A bonus after a warning moves the Break later.** The warnings of the cycle go out again before the later Break.
- **A bonus during a Break goes into the next block.** The running Break does not change.
- **A bonus in the last block gives no Break.** The Break Point and the end of the Allowance Time move together.
- **The service stores the Bonus Minutes that a Break Point already has.** Each Bonus Minute moves a Break Point one time only, also after a restart of the service.
- **The plan of today shows the bonus apart.** The web admin of the PC and of the Policy Server shows, for example, "Heute: 2 × 60 Min. + 15 Min. Bonus, 1 Pause". The field `todayPlan` gets `bonusMinutes`; `playMinutes` keeps the Bonus Minutes.
- **The same rule applies to the Category Breaks** with the Bonus Minutes of the Category Limit.
- Decided by the user, 2026-12-29: all new Bonus Minutes go into the current block.
- Decided by the orchestrator under the user's delegation, 2026-12-29: the details in design.md (the stored fields, the Bonus Minutes of the cycle in a new plan, the window of a new plan, the state from before the change, the plan of today).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `usage-breaks`: "Bonus Minutes do not skip a Break", "The Break Plan sets the Break Point", "The Break Point of a cycle stays fixed", "Break state survives a service restart", "Admin API for Breaks", "Admin page for Breaks" and "Breaks in Server Mode".
- `category-breaks`: "Bonus Minutes and Grace Requests do not skip a Category Break", "The Break Plan of a category with a Category Limit", "The Break Point of a Category Break stays fixed", "Category Break state survives a service restart", "Admin card for Category Breaks" and "Admin card on the Policy Server".

## Impact

- Domain: `BreakPlanner.WithBreakPoint`, `CategoryBreakPlanner.WithBreakPoint`, a new `BonusPlacement`, `BreakState`, `CategoryBreakState`, `BreakTick`, `CategoryBreakTick`, `BreakPacing.DayPlan`, `BreakPacing.CategoryDayPlan` and `BreakPace`.
- PC: `BreakEnforcer.PlanInputs`, `CategoryBreakEnforcer`, `BreakRepository`, `CategoryBreakRepository`, the migration list of `DatabaseManager`, and the field `todayPlan` of the break routes.
- Policy Server: `TodayBreakPlans` and the field `todayPlan`. The server needs a new release (`server-v*`) for its web admin to show the bonus apart.
- Web admin: `breakPlanText` and the German text `breakPlan`.
- Tests: the Domain tests of the Breaks, the server tests of `todayPlan`, the web test of `breakPlanText`, and the VM checks of `CategoryBreakChecks`.

## Out of scope

- `TodayEnd.BreakPadding` (the Fitting End of a grant). It stays as it is: it can give a later end than the new plan needs, and a later end costs the child no time.
- A change of the Break Rule, of the Rest or of the warnings without Bonus Minutes.
- A new setting or a new Policy Feature. An older PC keeps the old plan; an older host sends no `bonusMinutes`, and the page then shows the plan as before.
- The hard rule stays: a Break locks the session and a Category Break suspends processes. Neither closes or kills a program.
