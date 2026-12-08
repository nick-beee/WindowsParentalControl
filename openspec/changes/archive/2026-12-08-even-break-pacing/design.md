# Design

## Context

See proposal.md for the request of the parent and the spec deltas for the required behaviour.

The current code has these properties:

- `BreakPlanner.Tick` (pure, `src/ParentalControl.Domain/Breaks/`) starts a Break when `ContinuousUseMinutes` reaches `rule.UseMinutes` (N). It sends the warnings at N − 5 and N − 1. It sends no warning if `MinutesUntilOtherLock` (the minutes until the Allowance Time or the Schedule Window ends) is at most the minutes before the Break, and it starts no Break if that value is 0.
- `BreakEnforcer.OtherLockTimes` computes `MinutesUntilOtherLock` as min(remaining allowance, minutes to the Schedule Window end). The remaining allowance is `DailyMinutes + BonusMinutes − AllowanceUsed`, with the limit from `ScheduleRepository.GetEffectiveLimit` (schedule exception, else `schedule_days`, else the base limit). An approved Grace Request adds Bonus Minutes or a schedule exception, so it is in this value.
- `BreakEnforcer.MinutesUntilNextBreak` gives N − Continuous Use to `CategoryBreakEnforcer`, so a session Break that comes first stops a Category Break (category-breaks D5).
- `CategoryBreakPlanner.Tick` works the same way with `PlayMinutes` and gets `MinutesUntilCategoryLimit` (null without a limit, or after the limit ended in an earlier tick).
- `BreakTelegramTexts` shows "x von N Min." for `/break`.
- The Policy Server has the policy of each device (`limits`, `schedule_days`, `schedule_exceptions`, `category_limits`), the Control Time Zone of the PC and the usage of each day that the PC sends (`minutesUsed`, `bonusMinutes`). Its route `GET /breaks` answers the rule without the live state.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-08.

## Terms

- **Break Plan**: the division of the remaining time of a day into k blocks of at most N minutes with the same length (at most 1 minute of difference), with a Break between two blocks. New entry in `GLOSSARY.md`.
- **Break Point**: the Continuous Use (or Category Play Time) at which the next Break of the cycle starts. New entry in `GLOSSARY.md`.

## Decisions

### D1. The rule

New pure static class `BreakPacing` in `src/ParentalControl.Domain/Breaks/`:

```
BreakPace? Plan(int n, int m, int? allowance, int? window)
record BreakPace(int Blocks, int BlockMinutes, int PlayMinutes) { int Breaks => Blocks - 1; int ShortestBlockMinutes => PlayMinutes / Blocks; }
```

- `allowance` (A) is the time that the plan divides: Continuous Use plus the remaining Allowance Time. Null means no allowance cap: the result is null, and the Break Point is N (plain rule, as today).
- k_A = ceil(A / N). If `window` (W) is null, or A + (k_A − 1) × M ≤ W, then T = A and k = k_A.
- Else (D3) k is the smallest k ≥ 1 with min(A, W − (k − 1) × M) ≤ k × N, and T = min(A, W − (k − 1) × M).
- T ≤ 0 gives null (no time left; the limits lock the session).
- `BlockMinutes` = ceil(T / k). With k = 1 the block is T, so the Break Point is the end of the day and no Break comes (D5).

Ceil and not floor: the first blocks get the extra minute, and the planner computes the plan again at the start of each cycle with the remaining time, so the blocks are ceil(T/k) or floor(T/k) and no extra block comes. Example 130/45: 44, 43, 43. With floor the extra minute goes to the last block (43, 43, 44); both are valid, ceil is simpler to explain ("at most N", "the first blocks are 1 minute longer").

Rejected: a fixed plan for the whole day from the morning. The child can start late, take Rests, or get a bonus; a plan of the remaining time at each cycle start follows that without its own state for the day.

### D2. What the remaining Allowance Time is

A = Continuous Use + max(0, `DailyMinutes` + today's `BonusMinutes` − used), with the values of `OtherLockTimes` (the used minutes include the Pending Usage). `BonusMinutes` already contains the local Bonus Minutes, the Bonus Grants of the Policy Server and the minutes of approved Grace Requests. A schedule exception (a Grace Request for another schedule, or the parent) comes through `GetEffectiveLimit`, so per-weekday allowances (`schedule_days`) and exceptions work without a new path.

`DailyMinutes` ≥ 1440 (the maximum of each editor) means no allowance cap: A is null and the Break Point is N. No limit (`GetEffectiveLimit` null) is the same.

### D3. The Schedule Window caps the plan, with the Breaks in it

A Break uses no Allowance Time, but it uses time of the Schedule Window. So the cap is not min(A, W): with the window 18:00 to 20:00, A = 120 and 45/10, the plan of A gives 3 × 40 + 2 × 10 = 140 minutes, and the window cuts the third block. D1 checks if the plan of A fits (A + (k_A − 1) × M ≤ W). Only if it does not fit, the loop of D1 finds the smallest k for which the blocks and the Breaks fit. The example gives T = 100 and k = 3: 34, 33, 33, and the third block ends at 20:00.

W = Continuous Use + the minutes until today's Schedule Window end. A window end at 23:59 or later is no cap (W null): the day ends there, and a window of 00:00 to 23:59 must not shorten each block a little (the test "1440 → plain N").

The window caps only a plan of the Allowance Time. Without an allowance cap (A null), there is no plan, also if the window ends early. Then the old rule applies with the margin of D5. Rejected: a plan against the window alone. A user with 1440 minutes and a window end would get blocks a little below N each day, which the parent did not ask for.

### D4. The Break Point of a cycle is stored and stays fixed

The inputs of the plan move inside a cycle without a change by the parent: the minutes to the window end go down during a short Rest, and the used minutes include the Pending Usage, which comes at a different time than the count of Continuous Use. A plan that each tick computes again can then jump (T = 91 with N = 45 gives 3 × 31, T = 90 gives 2 × 45) or come close to Continuous Use without a warning.

So the planner stores the Break Point of the cycle with its basis:

- New columns: `break_state.planned_use_minutes INTEGER NULL`, `break_state.plan_basis TEXT NULL`, `category_break_state.planned_play_minutes INTEGER NULL`, `category_break_state.plan_basis TEXT NULL`. The migration adds them with `ALTER TABLE … ADD COLUMN` in `DatabaseManager`, as for the other added columns. A row without them has null, which means "compute at the next tick". No WinAPI call is new or changed.
- The basis is a text that the enforcer builds: session `yyyy-MM-dd|<DailyMinutes + BonusMinutes, or ->|<window end HH:mm, or ->`; category `yyyy-MM-dd|<LimitMinutes with bonus, or ->`. The planner only compares it. It changes when the parent changes the allowance or the window, when Bonus Minutes arrive, and at the start of a new day.
- `BreakPlanner.Tick`: if the stored point is set and the basis is the same, it uses the stored point. If a warning of the cycle went out (`Warned5`), it keeps the stored point and stores the new basis (the promise to the child holds). Else it computes `BreakPacing.Plan` (or N without a plan), sets the point to max(plan, min(N, Continuous Use + 5)), and stores the point and the basis.
- `ResetCycle` clears both. So each cycle after a Rest or a Break starts with a new plan of the remaining time.
- `ChangeRule`: a new N clears both (Continuous Use is already capped to N − 5 and the warnings reset). A new M clears both if no warning went out. Off and on reset the cycle.
- The `_unsaved` overlay of the enforcers keeps the state record, so the new fields survive a failed write in memory, as the other fields.

The clamp "at least Continuous Use + 5" makes the 5-minute warning come before each Break after a new plan, as the N − 5 cap of `ChangeRule` does today. It replaces the old sentence "Bonus Minutes … SHALL NOT move the next Break" of `usage-breaks`: a bonus now changes the plan, but only before the warning and never to less than 5 minutes ahead.

### D5. No Break in the last 5 minutes of the day (minimum block)

A plan never gives a short block: with k = ceil(T / N), T > (k − 1) × N, so each block has at least N / 2 minutes for k ≥ 2 (at least 5 minutes for N = 10), and the 5-minute warning fits. No new setting "minimum block" is needed. An xUnit test covers the bound for each N from 10 to 240 and each T up to 1440.

A short block can still come at the end of the day: from the clamp of D4 after a late bonus, from the Pending Usage (the stored point can be 1 minute before the real end of the allowance), or with the plain rule and a window end. So `Tick` treats the Allowance Time or the Schedule Window as "first" also when it ends at most 5 minutes (`BreakPacing.EndMarginMinutes`) after the Break Point: no warning and no Break. The child then uses the rest of the day, at most N + 5 minutes in one block. The same margin applies to the Category Limit of a Category Break (`CategoryBreakPlanner.OtherFirst`). The margin of 1 minute before and after the end of the session limits for a Category Break stays as it is.

Rejected: a margin of 0 (a 1-minute block after a Break of 10 minutes is the problem the parent named), and a larger margin (it lets a block grow far past N).

### D6. Warnings

The 5-minute and the 1-minute warnings stay, with the same keys and texts. They count to the Break Point. With the margin of D5 they do not go out for a Break that will not start. No new child text: the warning and the start message already say the minutes and the end time, which stay true. The proposal names why a new text is out of scope (ADR 0017 decision 5).

### D7. Category Breaks

Same rule if the category has a Category Limit today that has not ended: A = Category Play Time + `MinutesUntilCategoryLimit`, no window term (a Category Break suspends only its category; the session limits come first as today). Without a limit, or after the limit ended (`MinutesUntilCategoryLimit` null; only an exe with a longer App Limit still adds play time), the Break Point is N. The basis uses `LimitStatus.LimitMinutes`, which includes today's Bonus Minutes, and gets the suffix `|ended` after the limit ended, so that the Break Point of the limit plan moves to N and the warnings come again. `CategoryBreakState` gets `PlannedPlayMinutes` and `PlanBasis` with the same rules as D4.

`BreakEnforcer.MinutesUntilNextBreak` gives the stored Break Point minus Continuous Use (N if none is stored yet), so the rule "the session Break comes first" uses the real next Break.

### D8. Display in the web admin

New field `breakPointMinutes` in the same items: the stored Break Point of the cycle (N before the first tick; null for a rule that is off and on the Policy Server, which has no live state). The state line counts to it ("31 / 40 Min. am Stück") instead of N. New field `todayPlan` in each item of `GET /api/admin/breaks` and in each category item of `GET /api/admin/category-breaks`, on the PC and on the Policy Server: `{ blocks, blockMinutes, breaks, playMinutes }` or null. It is the plan of the whole day, from the values at the start of the day: `BreakPacing.DayPlan(rule, dailyMinutes, bonusMinutes, windowMinutes)` with the daily allowance plus today's Bonus Minutes, and the window length (end − start; null if the end is 23:59 or later; 0 if the end is not after the start). For a category: the Category Limit of today with its bonus, no window. Null if the rule is off or there is no plan. It is not the live plan of the current cycle: a parent understands "3 × 40" for the day; the live state stays the Continuous Use line.

- On the PC, `WebServerHost` computes it from `GetEffectiveLimit` and `UsageRepository.GetUsage` (Control Time Zone), and for a category from `CategoryLimitCalculator` of `CategoryConfigCache`.
- On the Policy Server, `AdminPolicyApi` computes it from the policy of the device for today in its Control Time Zone (exception, else schedule day, else limit; the same order as `TelegramViews.TodayLimit`), the Category Limits of the policy (weekday or weekend value) and `bonusMinutes` of the usage day that the PC sent for today (0 without one).
- `web/admin`: one line under the state: "Heute: 3 × 40 Min., 2 Pausen", or "Heute: 3 × 43–44 Min., 2 Pausen" if the blocks differ by 1 minute, "Heute: 1 × 30 Min., keine Pause" for one block. Texts in `i18n/de.ts`. An older PC or server without the field shows no line.

### D9. Sync with the Policy Server and Server Mode

No new policy field, no guard key and no Policy Feature. The behaviour belongs to the existing Break Rule and Category Break Rule.

- An older PC with a newer server keeps the plain rule. It gives ceil(A / N) − 1 Breaks, the same number as the plan, and no block longer than N. So it restricts the child at least as much; this is not fail open (ADR 0017 is about a dropped restriction).
- A newer PC with an older server: no new field is needed, so nothing changes.
- The server shows `todayPlan` also for an older PC. The difference is only the length of the last blocks. Rejected: a Policy Feature only for the display; it adds a name to each poll and a branch to the card for a text that the next update of the PC makes true.

### D10. Telegram `/break`

`BreakStatus` gets the Break Point. The line of `/break` says "x von <Break Point> Min." instead of "x von N Min.". No other Telegram text changes.

## Risks and trade-offs

- With a window cap, the child gets a little less play time than the plain rule when the plain rule ends the day with a Break that the window cuts short (window 50 minutes, 45/10: plain 45, plan 2 × 20). The parent asked for even blocks; the case needs a window much shorter than the allowance. Accepted.
- The last block can be up to N + 5 minutes after a late bonus (D5). Accepted: the alternative is a Break of M minutes for a block of 1 to 5 minutes.
- If the use of a cycle is already N or more when a new plan starts (for example after a restart of the service in the middle of a long cycle without a stored point), the Break Point is N and the Break starts without a 5-minute warning. This is the behaviour before this change. Accepted.
- A Rest shorter than M inside a cycle with a window cap does not change the stored point, so the window can still cut the last block by a few minutes. Accepted; the next cycle plans again with the real time.

## Migration

The two `ALTER TABLE` statements run at the service start. Existing rows get null and a plan at the next tick. A cycle that runs at the update gets the clamp of D4, so its Break is at least 5 minutes after the update, with the warning.
