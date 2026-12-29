# Tasks

## 1. Domain (pure, xUnit on the Mac)

- [x] 1.1 `BonusPlacement`: the unseen Bonus Minutes and the Bonus Minutes of the cycle (design D2), and the Break Point of a new plan with them (design D3).
- [x] 1.2 `BreakState` and `CategoryBreakState`: `BonusDay`, `BonusSeenMinutes`, `CycleBonusMinutes`. `ResetCycle` clears the Bonus Minutes of the cycle only for a cycle with use; `ClearPlan` keeps them (design D2).
- [x] 1.3 `BreakTick` and `CategoryBreakTick`: `Day` and `BonusMinutes`. `BreakPlanner.WithBreakPoint` and `CategoryBreakPlanner.WithBreakPoint` put new Bonus Minutes into the current block and clear the warnings if a bonus moves a point (design D3).
- [x] 1.4 `BreakPacing.DayPlan` and `CategoryDayPlan`: the blocks without the Bonus Minutes; `BreakPace.BonusMinutes` and `DayMinutes` (design D5).
- [x] 1.5 Tests: the user case (120, 60/15, +15 at minute 2: blocks 75 and 60, countdown 73), a bonus early and late in a block, a bonus after the warning (new warnings), a bonus during a Break, a bonus in the last block, +60 in one block, a new basis that keeps the bonus of the cycle, a lower bonus, a new day, a state from before the change, no allowance cap, `ResetCycle`, the plan of today with a bonus and with a window cap, and the same cases for a category.

## 2. PC

- [x] 2.1 Migration: the columns `bonus_day`, `bonus_seen_minutes` and `cycle_bonus_minutes` in `break_state` and `category_break_state`; `BreakRepository` and `CategoryBreakRepository` read and write them (design D2).
- [x] 2.2 `BreakEnforcer.PlanInputs`: the basis without the Bonus Minutes, the day and today's Bonus Minutes for the tick and the Break Countdown. `CategoryBreakEnforcer`: the basis with the Category Limit without the Bonus Minutes, the day and the bonus of the Category Limit; the plan of today with the bonus apart (design D1, D2, D5).
- [x] 2.3 `todayPlan` of the break routes: `playMinutes` with the bonus and the new `bonusMinutes` (design D5). VM check `CategoryBreakChecks`: the upgrade adds the new columns, the new fields round-trip, `PlanInputs` gives the basis without the bonus and the bonus, and the Break Countdown of 120, 60/15 and +15 is 75 minutes.

## 3. Policy Server and web admin

- [x] 3.1 `TodayBreakPlans`: the plan of a category without the bonus; `todayPlan` with `bonusMinutes`. Server tests: the bonus of the usage day (3 × 40 + 15), the user case (2 × 60 + 15), and a category with a bonus. The admin API parity cases get `bonusMinutes: 0`.
- [x] 3.2 Web admin: `breakPlanText` and the German text "Heute: 2 × 60 Min. + 15 Min. Bonus, 1 Pause"; a Vitest case.

## 4. Docs

- [x] 4.1 `GLOSSARY.md`: Break Rule, Break Plan and Break Point name the Bonus Minutes of the cycle.

## 5. Checks

- [x] 5.1 `dotnet build -p:EnableWindowsTargeting=true`, `dotnet test tests/ParentalControl.Domain.Tests` and `dotnet test tests/ParentalControl.Server.Tests` on the Mac; `npm run lint`, `npm run typecheck` and `npm test` in `web/admin`.
- [x] 5.2 `scripts/vm-test.sh` on VM 102 prints `ALL ASSERTIONS PASSED`. Expected: the checks of `CategoryBreakChecks` with the bonus pass.
  - Done: VM 102 on 2026-12-29 at 12:30 (Control Time Zone W. Europe), `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED`; the countdown part of the bonus check ran (not skipped).
- 5.3 Deferred, not done (optional, no checkbox): manual check on VM 102 (the Proxmox console, user `Kid`), optional because the Domain tests cover the rule: set 120 minutes and the Break Rule 60/15, sign in as `Kid`, give +15 in the web admin after 2 minutes. Expected: the widget countdown goes from about 58 to about 73 minutes, not to 43. A Break locks the session and closes no program.
