# Design

## Context

See proposal.md for the report and the decision of the user, and the spec deltas for the required behaviour.

The current code (change `even-break-pacing`) has these properties:

- `BreakEnforcer.PlanInputs` gives the tick the remaining Allowance Time with today's Bonus Minutes and a plan basis `day|allowance with bonus|window end`.
- `BreakPlanner.WithBreakPoint` keeps a stored Break Point while the basis is the same, or after a warning of the cycle. Else it computes the point from `BreakPacing.Plan(N, M, used + remaining, used + window)`.
- So a bonus changes the basis, and the new plan spreads the bonus over all blocks. With 120 + 15 and 60/15 that is 3 blocks of 45 instead of 2 blocks of 60.
- `CategoryBreakEnforcer` and `CategoryBreakPlanner` do the same with the Category Limit. `CategoryLimitCalculator.Evaluate` adds today's Bonus Minutes of the user to each Category Limit and each App Limit.
- `BreakPacing.DayPlan` and `BreakPacing.CategoryDayPlan` give the plan of today for the web admin, with the Bonus Minutes in the time.

The decision of the user (2026-12-29) is in proposal.md. Each decision below is decided by the orchestrator under the user's delegation, 2026-12-29, unless it says otherwise.

## Decisions

### D1. The basis of the plan has no Bonus Minutes

The plan basis of the session is `day|daily allowance without bonus|window end`. The plan basis of a category is `day|Category Limit without bonus` (and `|ended` as before). A change of the Bonus Minutes alone gives no new plan. A change of the daily allowance, the Schedule Window end, the day or the rule gives a new plan, as before.

The remaining Allowance Time (`MinutesUntilAllowanceEnd`) and the remaining Category Limit still contain all Bonus Minutes, because the end of the day comes later with them.

### D2. The service stores the Bonus Minutes that a Break Point has

New nullable columns (migration list of `DatabaseManager`), in `break_state` and in `category_break_state`:

- `bonus_day` TEXT: the day (yyyy-MM-dd of the Control Time Zone) of `bonus_seen_minutes`.
- `bonus_seen_minutes` INTEGER: the Bonus Minutes of that day that the planner already put into a Break Point.
- `cycle_bonus_minutes` INTEGER: the Bonus Minutes in the Break Point of the running cycle.

`BreakState` and `CategoryBreakState` get the fields `BonusDay`, `BonusSeenMinutes` and `CycleBonusMinutes`. The repositories read and write them. Null reads as 0.

The tick gets the day and today's Bonus Minutes (`BreakTick.Day`, `BreakTick.BonusMinutes`, the same in `CategoryBreakTick`). For a category, the Bonus Minutes are the bonus of the Category Limit: today's Bonus Minutes of the user if the category has a Category Limit today, else 0.

For each step, `BonusPlacement.Of` gives two numbers:

- unseen D = max(0, bonus − seen). On another day, seen counts as 0.
- in-cycle C = `cycle_bonus_minutes` of the same day, else 0.

Without a cap (no daily allowance below 1440 minutes, or no Category Limit that has not ended) D and C are 0: the Bonus Minutes then change no Break Point, as before. After each step, the state stores the day and seen = bonus. A bonus lower than seen (a correction) sets seen = bonus and does not move the point.

`ResetCycle` (a Rest, the end of a Break, the parent) sets C to 0 and keeps the day and seen. `ClearPlan` (a new N or M) keeps C. A reset of a cycle without use keeps C, because the cycle used none of its Bonus Minutes. This case occurs with a Category Break: the gap check of the first minute of play after the Category Break resets the cycle that the tick at the end of the Category Break planned.

### D3. Where a bonus goes

In `WithBreakPoint` (session and category, the same rule):

1. A stored point stays (same basis, or a new basis after a warning of the cycle; this rule of `even-break-pacing` stays). The point becomes point + D, and C becomes C + D. If D > 0, Warned5 and Warned1 become false, so the warnings come again before the later Break.
2. Else (no stored point, or a new basis without a warning) the planner makes a new plan. B = D + C, all the Bonus Minutes of the cycle. The plan is `BreakPacing.Plan(N, M, A − B, W − B)`, where A = use + remaining time (with all Bonus Minutes) and W = use + minutes to the window end. The point is `BreakPacing.BreakPoint(N, max(0, use − B), plan) + B`. C becomes B.

Why W − B: the Bonus Minutes use time of the Schedule Window too. Without it, the next blocks would not fit before the window end, and the window would cut the last block. The task brief said "W as now"; this is a deviation, decided by the orchestrator.

Why C in a new plan: a grant of Bonus Minutes also moves today's end (change `bonus-moves-today-end`), so the basis can change in a later tick. Without C, the new plan would spread the bonus of the cycle over all blocks again, and it could add a Break. With C, the bonus stays in the current block. The task brief had only `bonus_seen_minutes`; `cycle_bonus_minutes` is an addition, decided by the orchestrator.

`BreakPoint(N, max(0, use − B), plan) + B` keeps the rule "at least 5 minutes ahead": the point is at least min(N, use − B + 5) + B.

While a Break runs, the planner makes no plan. So a bonus during a Break is unseen at the first tick of the next cycle, and it goes into the next block.

Hand checks (Break Rule 60/15 unless stated, allowance 120 without a window cap):

| Case | Before | After |
|---|---|---|
| +15 at minute 2 | 45, 45, 45 (countdown 43) | 75, 60 (countdown 73) |
| 45/10, +30 at 20 of 40 | 38, 38, 37, 37 | 70, 40, 40 |
| 45/10, +30 at 37, warning at 35 | 40, 37, 37, 36 | 70 with new warnings at 65 and 69, then 40, 40 |
| 45/10, +30 during the first Break | 40, 37, 37, 36 | 40, 70, 40 |
| 45/10, +30 at minute 110 (last block) | 40, 40, 35, 35 (a new Break) | 40, 40, 70 without a Break |
| +60 in the first block | 60, 60, 60 | 120, 60 (accepted by the user) |

### D4. The end of the day keeps its rule

The rule "no Break if the Allowance Time or the Schedule Window ends 5 minutes or less after the Break Point" (`otherLockFirst`, `OtherFirst`) stays. In the last block the plan has no Break, because the allowance ends at the point. A bonus moves the point and the end of the allowance by the same minutes, so the last block still gets no Break.

`BreakCountdown.SecondsUntilBreak` calls `BreakPlanner.WithBreakPoint` with the same tick inputs (`PlanInputs`), so the countdown shows the same point as the tick, before the tick stores it. `BreakEnforcer.MinutesUntilNextBreak` reads the stored point after the break tick, as before.

### D5. The plan of today shows the bonus apart

`BreakPacing.DayPlan` computes the blocks and the Breaks from the daily allowance without the Bonus Minutes. With a Schedule Window cap, the window of the plan is shorter by the Bonus Minutes (as in D3). `BreakPacing.CategoryDayPlan` takes the Category Limit without the Bonus Minutes. `BreakPace` gets `BonusMinutes`, and `DayMinutes` = `PlayMinutes` + `BonusMinutes`.

The field `todayPlan` of the PC and of the Policy Server: `blocks`, `blockMinutes`, `breaks` from the plan without the bonus, `playMinutes` with the bonus (as before), and the new `bonusMinutes`. The web admin computes the shortest block from `playMinutes − bonusMinutes` and shows "Heute: 2 × 60 Min. + 15 Min. Bonus, 1 Pause". Without `bonusMinutes` (an older host) it shows the plan as before.

The Policy Server changes (`TodayBreakPlans`, the JSON of `todayPlan`). It needs a new server release. The admin API parity cases get `bonusMinutes: 0`.

If the daily allowance without the bonus is 0, the plan of today is null, also with Bonus Minutes. The page then shows the rule. This case is rare.

### D6. A state from before the change

A stored state with a Break Point but without `bonus_day` comes from the old code. Its plan already had today's Bonus Minutes, so `BonusPlacement.Of` counts them as seen (D = 0, C = 0). Its old basis (with the bonus) differs from the new basis, so the cycle gets a new plan of all the remaining time if no warning went out, as the old code did. From the next cycle on, the new rule applies. A state without a Break Point (for example a new user) counts the Bonus Minutes as unseen.

### D7. TodayEnd stays

`TodayEnd.BreakPadding` (the Fitting End of a grant, change `grant-moves-end-by-grant`) counts the Breaks of the plan of the remaining time with the grant, and one more Break. With this change a bonus adds no Break, so the padding can be one Break too long. The end is then later than needed. A later end costs the child no time, so the padding stays.

## Known limits

- Bonus Minutes in a Break Point that a Rest ends before the child used them count as normal remaining time in the next plan. Example: +30 at minute 10 gives the point 70; the child locks the PC at 20 for a Rest of M minutes. The next plan spreads the remaining time with the 30 minutes over its blocks.
- A block with Bonus Minutes can be longer than N, without a limit. +60 in one block of 60 gives a block of 120. The user accepted this.

## Risks

- A bonus right after the 5-minute warning moves the Break and sends the warnings again. The child can get two 5-minute warnings in one cycle. This is correct, because the Break moved.
- The new columns are nullable, so an older version reads and writes the table without them after a rollback. An older version ignores them, and its next plan uses the old basis.
