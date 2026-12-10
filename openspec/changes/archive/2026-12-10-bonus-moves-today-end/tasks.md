# Tasks

## 1. Domain (pure, xUnit on the Mac)

- [x] 1.1 `TodayTelegramTexts`: `ApproveButton(minutes, end)` ("✅ +30 Min. (bis 20:30)") and `CardRows`, the new `CardLine(todayEnd)`; remove `ExtendButton`. `MenuTexts.Granted(minutes, movedEnd)`. xUnit tests of the German texts (design D3, D6).
- [x] 1.2 xUnit tests of `TodayEnd.FittingEnd` for the cases of this change: a grant that does not fit, a grant that fits, no end today, a tap after today's end.

## 2. PC (Core, Service, Admin app)

- [x] 2.1 `TodayCommands.GrantToday(userId, date, minutes)`: the Fitting End before the bonus, the bonus, `ExtendTo` (design D1).
- [x] 2.2 PC bot card: one label per option with the end when it moves, one row per approval then, the new card line, no `apx:` row; the tap of `approve:` and of an old `apx:` uses `GrantToday` and shows the message of design D5; the answer names the real end (design D3, D4).
- [x] 2.3 `WebServerHost`: the hook `OnGrantBonusMinutesRequested` (Parent Menu, Session Prompt grant), `/api/admin/grant` (answer `todayEnd`, one child message), `resolve-request` (each approval, `extendEnd` ignored) use `GrantToday` (design D1, D5, D6). The PC bot menu result names the end.
- [x] 2.4 Admin app: `UserDetailViewModel.GrantBonus` uses `GrantToday`; the message box names the new end (design D7). `GrantToday` moves no end in Server Mode.
- [x] 2.5 Windows test in `tests/ParentalControl.Tests`: `TodayCommands.GrantToday` with a grant that does not fit writes the exception of today with the Fitting End and the bonus once; a grant that fits writes no exception; a grant for yesterday moves no end; a grant in Server Mode moves no end.

## 3. Policy Server

- [x] 3.1 `ServerToday.Grant(db, device, user, date, minutes, now)`: the Fitting End before the Bonus Grant, the grant, `ExtendTo` (design D1).
- [x] 3.2 `GraceAnswers`: the cards with the end on each button that moves it, the marker `e<HHmm>`, the new card line, no `x` option; each `m<N>` tap and an old `x` tap use `ServerToday.Grant` (design D3, D4).
- [x] 3.3 `MenuAnswers.Change` and `AdminPolicyApi.GrantAsync` use `ServerToday.Grant`; the menu result and the route answer `todayEnd` name the end (design D6).
- [x] 3.4 xUnit tests in `tests/ParentalControl.Server.Tests`: a plain approval that does not fit writes the exception and one revision; a plain approval that fits writes no exception; no end today changes nothing; the grant counts once; a late tap uses the time of the tap; an old `x` tap; the menu grant and the web admin grant move the end in the same revision and name it.

## 4. Web admin

- [x] 4.1 `RequestsCard`: one approve button, with the end in its label when `fitEnd` is set; no `extendEnd` in the client (design D3).
- [x] 4.2 The grant result names `todayEnd` on both hosts and loads the block "Heute" again (design D6). Texts in `i18n/de.ts`.
- [x] 4.3 Vitest tests; `npm run lint`, `npm run typecheck`, `npm test`, `npm run build`.

## 5. Docs

- [x] 5.1 `GLOSSARY.md`: the entry Fitting End (each grant of today), the entry Bonus Grant (the message of a later end).
- [x] 5.2 `docs/ROADMAP.md`: the change and its PR.

## 6. Checks

- [x] 6.1 `dotnet build -p:EnableWindowsTargeting=true`, `dotnet test tests/ParentalControl.Domain.Tests`, `dotnet test tests/ParentalControl.Server.Tests`. Expected: green.
- [x] 6.2 `scripts/vm-test.sh` on VM 102 (snapshot `test-base-net10`). Expected: `ALL ASSERTIONS PASSED`. Done on VM 103 (Windows 11, `VM_DIR=C:\dev\pc-bonus-end`) on 2026-12-09, because VM 102 was stopped and only one test VM may run: `ALL ASSERTIONS PASSED`, `TodayChecks.CheckGrant` ran (not skipped), Domain tests 2583 passed. An earlier run stopped once in `CategoryBreakChecks.CheckUpgrade`; `main` and the next runs passed it, so it is flaky on the VM and not part of this change.
- [x] 6.3 Manual check on VM 102 with the service installed and `Kid` signed in on the Proxmox console: set today's end a few minutes ahead with no time left, send a Grace Request for 30 minutes and approve it with the approve button of the local web admin. Expected: today's end moves to the Fitting End, the child sees one message "+30 Minuten, und heute darfst du bis HH:MM Uhr.", the session does not lock at the old end, and no program closes. Then give +15 in the web admin grant buttons near the new end. Expected: the end moves again and the answer names it. (Owner: the orchestrator after the merge, or the next VM run.)
  Done on VM 102 on 2026-12-10 (`docs/test-runs/2026-12-10-bonus-moves-today-end-vm102.md`): the approval moved the end from 09:49 to 10:20 with one message, no lock at 09:49, +15 moved it to 10:35 and the answer named it, a second `resolve-request` gave 409. Finding: the Fitting End does not count a Break of the running cycle (7 minutes lost).
