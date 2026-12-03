# Tasks

## 1. Domain

- [x] 1.1 Add `ResumeLockTexts`, `ResumeLockExeReason` and `ResumeLockBreakEnd` in `src/ParentalControl.Domain/Categories/` (design D4). Verify with xUnit tests: only Category Break reasons give the latest end and its category; an exe without time or a Blocked Program gives null; an exe without a reason is ignored; no reason gives null; the German and English child texts and the German alert with and without an end.
- [x] 1.2 Add the session text `resume_lock_break_body` in "de" and "en" with the placeholders `{name}` and `{break_end}`. Verify: the existing preset tests pass (same placeholders in each preset).
- [x] 1.3 Add the argument `hasSuspensionRecord` to `CategoryBreakPlanner.ServiceStart` (design D5). Verify with xUnit tests: a running break without a record ends without the end message; with a record it sends it; a break whose end passed while the service did not run follows the same rule.

## 2. Service

- [x] 2.1 In `CategoryBreakEnforcer.SendRunningMessage`, send nothing to a locked or untracked session, before the slot is taken (design D1). Verify with a console check in `CategoryBreakChecks`: no message to a locked session, and the slot is still free after the unlock.
- [x] 2.2 Add `CategoryBreakEnforcer.MarkFallbackLock` and call it from `CategoryEnforcer.Fallback` for the reason `CategoryBreak` when the session is locked (design D2). Verify with a console check: after the mark, no running message for that break in an unlocked session; a new break sends it again.
- [x] 2.3 In `CategoryBreakEnforcer.EnsureStarted`, pass "a `CategoryBreak` record exists" to `ServiceStart`; `MarkSuspended` calls `EnsureStarted` first (design D5). Verify with a console check: a stored running break with `SuspendedAny` and no record gives no end message; with a record it gives one.
- [x] 2.4 In `CategoryEnforcer.CheckResumeLocks`, compute the break end of each locked user, use it in the alert, and use it in `SendResumeLockMessage` (design D4). Verify: `dotnet build -p:EnableWindowsTargeting=true` passes and the console run passes.

## 3. Web admin

- [x] 3.1 Add `categoryBreakEnd` to `web/admin/src/i18n/de.ts` and use it in `CategoryBreaksSection` (design D6). Verify with a Vitest test that the visible texts of the two end buttons differ; `npm run lint`, `npm run typecheck` and `npm test` pass in `web/admin`.

## 4. Verification

- [x] 4.1 On the Mac: `dotnet build -p:EnableWindowsTargeting=true`, `dotnet test tests/ParentalControl.Domain.Tests`, `dotnet test tests/ParentalControl.Server.Tests` and `openspec validate --all --strict` pass.
  - Done 2026-12-03: Domain 2347 of 2347, Server 238 of 238, web admin 206 of 206 (lint and typecheck pass), 20 specs valid.
- [x] 4.2 Run `scripts/vm-test.sh` on VM 102. Expect: `ALL ASSERTIONS PASSED`.
  - Done 2026-12-03 on VM 102 (branch at bf1fa96): `ALL ASSERTIONS PASSED`, Domain tests 2350 of 2350.
- [x] 4.3 On VM 102 (snapshot `test-base-net10`, VM 103 stopped, `Kid` restricted and signed in on the Proxmox console, not RDP), with the build of this branch, a folder rule `C:\Games\` → Games and `TestGame.exe cpu=on` as `Kid`:
  1. 8.4 setup (Games Category Break Rule 10/10, three Child Resumes during the break). Expect: the parent alert line in the log says "bis zum Ende der Pause für Spiele um HH:MM Uhr gesperrt"; the message after an unlock during the Resume Lock says "bis zum Ende der Pause für Spiele um HH:MM Uhr gesperrt" (screenshot).
  2. 8.6 setup (`PARENTAL_CONTROL_TEST_SUSPEND_FAIL=TestGame.exe`, rule 10/5). Let the break start, unlock one time during the break, and unlock again after its end. Expect: the service log has no "Category Break message" line while the session is locked and none after the first fallback lock; after the unlock after the end, the child sees at most the start message from before the first lock and no running message (screenshots).
  3. Expect in all steps: no program of `Kid` closed by the service (service log).
  Record the run in `docs/test-runs/`. Roll back VM 102 to `test-base-net10` and stop it.
  - **Result 4.3 (VM 102, 2026-12-03, branch at bf1fa96): PASS.** Step 1: the alert and the message after an unlock said "bis zum Ende der Pause für Spiele um 15:27 Uhr gesperrt". Step 2: no message during the break while the session was locked or after the first fallback lock ("No Category Break message" lines); after the unlock after the end, only the start message from before the first lock showed (design D3, issue #152). No program closed by the service except the Blocked Start of Edge. VM 102 rolled back and stopped. Record: `docs/test-runs/2026-12-03-vm102-category-break-messages.md`.

## Workflow follow-up

- Open one PR against `main` of the fork with "Fixes #136". Merge it when CI is green.
- File a follow-up issue for the start message that Windows keeps over a lock (design D3). Done: #152.
- Archive the change in the same PR, after the VM check. Done.
