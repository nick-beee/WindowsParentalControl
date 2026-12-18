# Tasks

## 1. Domain (pure, xUnit on the Mac)

- [x] 1.1 `TodayEnd.FittingEnd(now, start, end, int? remainingBeforeGrant, int grantMinutes, BreakRule? effectiveRule)`: the earlier of the end of the time and the end of the grant, both with the Break padding (design D1, D2, D3).
- [x] 1.2 `TodayEndTests`: each existing case with the minutes of the grant and the same result; new cases for unused Allowance Time, a grant after the end with time left, no daily allowance (rule off and 45/10), the padding of the end of the grant, a grant of 0 minutes or less, and a negative remaining time.

## 2. PC and Policy Server

- [x] 2.1 `TodayCommands.FitEnd`: the remaining Allowance Time before the grant (null without a daily allowance) and the minutes of the grant; no early null for a null `AllowanceCap` (design D3). The doc comments of `FitEnd` and `GrantToday` follow.
- [x] 2.2 `ServerToday.FitEnd`: the same (design D3, D4).
- [x] 2.3 Server tests: `TelegramMenuTests` "Zeit geben" with 90 minutes left and 45/10 gives 20:40; `TodayServerTests` late tap after the end; a new test for unused Allowance Time (grant route and Grace Request card) and for a day without a daily allowance.
- [x] 2.4 VM check `TodayChecks.CheckGrant`: the comment and a bound that the end moves by the grant only.

## 3. Checks

- [x] 3.1 `dotnet build -p:EnableWindowsTargeting=true`, `dotnet test tests/ParentalControl.Domain.Tests` and `dotnet test tests/ParentalControl.Server.Tests` on the Mac.
- [x] 3.2 `scripts/vm-test.sh` on VM 102 prints `ALL ASSERTIONS PASSED`.
  - Done: VM 102 on 2026-12-18, `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED`; the grant checks of `TodayChecks` ran (11:14, not skipped).
