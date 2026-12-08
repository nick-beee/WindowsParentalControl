# Tasks

## 1. Domain

- [x] 1.1 Add `BreakPacing` and `BreakPace` in `src/ParentalControl.Domain/Breaks/` (design D1, D3, D5, D8): `Plan`, `DayPlan`, `EndMarginMinutes = 5`. Verify with xUnit tests: 120/45 → 3 × 40; 180/45 → 4 × 45; 90/45 → 2 × 45; 100/30 → 4 × 25; 130/45 → 44 then 43, 43 when planned again; allowance null (1440) → null; window 18:00–20:00 with 120 and 45/10 → 34, 33, 33; window with enough time → no cap; window end 23:59 → no cap; T ≤ 0 → null; each block ≥ N / 2 for N 10..240 and T up to 1440.
- [x] 1.2 Add `PlannedUseMinutes` and `PlanBasis` to `BreakState` (cleared by `ResetCycle`), the allowance, the window and the basis to `BreakTick`, and use the Break Point in `BreakPlanner.Tick` and `ChangeRule` (design D4, D5, D6). Verify with xUnit tests: a full day of 120/45 gives Breaks at 40, 40 and none after the third block; the stored point stays while the basis stays; a bonus before the warning gives a new point; a bonus after the warning keeps the point; the clamp to Continuous Use + 5; the end margin of 5 minutes for the allowance and the window; a short Rest keeps the point; a new N and a new M clear the point; 1440 gives N; part of the day used gives 2 × 45.
- [x] 1.3 Add `PlannedPlayMinutes` and `PlanBasis` to `CategoryBreakState`, the basis to `CategoryBreakTick`, and use the Break Point and the end margin of the Category Limit in `CategoryBreakPlanner` (design D7). Verify with xUnit tests: Games limit 100 with 45/10 → 34, then a new cycle 33; no limit → N; limit ended → N; bonus before and after the warning; the end margin.
- [x] 1.4 Show the Break Point in `BreakTelegramTexts` (design D10). Verify with an xUnit test of the `/break` line.

## 2. Storage and service

- [x] 2.1 Add the columns `break_state.planned_use_minutes`, `break_state.plan_basis`, `category_break_state.planned_play_minutes` and `category_break_state.plan_basis` (migration in `DatabaseManager`), and read and write them in `BreakRepository` and `CategoryBreakRepository` (design D4). Verify with a console check in `tests/ParentalControl.Tests`: a state with a point and a basis survives a write and a read; an old row reads as null.
- [x] 2.2 In `BreakEnforcer`, give the remaining allowance (null for ≥ 1440 or no limit), the minutes to the window end (null for an end at 23:59 or later) and the basis to `BreakTick`; `MinutesUntilNextBreak` uses the stored point; `BreakStatus` gets the point (design D2, D3, D7, D10). Verify: `dotnet build -p:EnableWindowsTargeting=true` passes.
- [x] 2.3 In `CategoryBreakEnforcer`, give the basis from `LimitStatus.LimitMinutes` to `CategoryBreakTick` (design D7). Verify: the build passes.
- [x] 2.4 Add `todayPlan` and `breakPointMinutes` to `GET /api/admin/breaks` and to each category item of `GET /api/admin/category-breaks` in `WebServerHost` (design D8). Verify: the build passes; the shared parity cases (`tests/shared/AdminApiParity`) have both fields.

## 3. Policy Server

- [x] 3.1 Add `todayPlan` to `GET /breaks` and `GET /category-breaks` of a device in `AdminPolicyApi` from the policy of today in the Control Time Zone of the PC and the usage day that it sent (design D8). Verify with xUnit tests in `tests/ParentalControl.Server.Tests`: 180 minutes and 45/10 → 4 × 45; a schedule exception for today wins; a Bonus Minutes value of the usage day counts; a rule that is off gives null; Games limit 90 and 45/10 → 2 × 45.

## 4. Web admin

- [x] 4.1 Show the plan line in `BreaksCard` and `CategoryBreaksSection` with texts in `i18n/de.ts` (design D8). Verify with Vitest tests: "Heute: 3 × 40 Min., 2 Pausen", "Heute: 3 × 43–44 Min., 2 Pausen", "Heute: 1 × 30 Min., keine Pause", and no line without `todayPlan`. `npm run lint`, `npm run typecheck` and `npm test` pass in `web/admin`.

## 5. Docs

- [x] 5.1 Add the terms Break Plan and Break Point to `GLOSSARY.md`, and change the entry Break Rule (N is the longest block).

## 6. Verification

- [x] 6.1 On the Mac: `dotnet build -p:EnableWindowsTargeting=true`, `dotnet test tests/ParentalControl.Domain.Tests`, `dotnet test tests/ParentalControl.Server.Tests` and `openspec validate --all --strict` pass.
  - Done 2026-12-08: Domain 2421 of 2421, Server 246 of 246, web admin 211 of 211 (lint and typecheck pass), all specs valid.
- [x] 6.2 Run `scripts/vm-test.sh` on VM 102. Expect: `ALL ASSERTIONS PASSED`.
- [x] 6.3 On VM 102 (VM 103 stopped, snapshot `test-base-net10` restored before the install, `Kid` restricted and signed in on the Proxmox console, not RDP), with the build of this branch: set the daily allowance of `Kid` for today to 30 minutes with the Schedule Window 00:00 to 23:59 (no cap), with no use of `Kid` today before the test, and the Break Rule to 20/5 (the minimum M is 5, so 20/2 of the request is not possible). Expect:
  1. `GET /api/admin/breaks` gives `todayPlan` `{ "blocks": 2, "blockMinutes": 15, "breaks": 1, "playMinutes": 30 }`.
  2. After 10 minutes of use, the 5-minute break warning; after 15 minutes, the Break message "für 5 Minuten gesperrt" and the Enforced Workstation Lock (screenshot of the console).
  3. After the Break, unlock: the second block runs 15 minutes without a break warning and without a Break; then the Allowance Time ends and locks the session.
  4. No program of `Kid` closed by the service (service log); a program that ran before the Break still runs with the same process ID after it.
  Record the run in `docs/test-runs/`. Roll back VM 102 to `test-base-net10` and stop it.
  - Done 2026-12-08: passed, see `docs/test-runs/2026-12-08-even-break-pacing-vm102.md`. The Allowance warning of 15 minutes came in the same tick as the Break and covered the Break message.

## Workflow follow-up

- Open the PRs against `main` of the fork: the proposal, the build, and the archive with the VM record. Merge each when CI is green.
- Archive the change after 6.3 passes.
