# Tasks

## 1. Domain (pure, xUnit on the Mac)

- [x] 1.1 `Schedule/TodayEnd`: `Extend`, `NoEnd`, `FittingEnd` (with the Breaks of `BreakPacing.Plan`, 5-minute rounding, cap 23:59, midnight) and `ExceptionFor` (design D1, D3). xUnit tests with the examples of the spec.
- [x] 1.2 `Schedule/TodayEndNotice`: `Observe` and `Take` per user and day (design D7). xUnit tests: first end silent, later end once, earlier end silent, new day silent, `Take` before `Observe`.
- [x] 1.3 `PolicyUser.BreaksOffDate` (`breaksOffDate`, `WhenWritingNull`), the validator (date format), the comparer, `PolicyFeatures.BreaksOffToday` in `Known` and not in `Required` (design D4). xUnit tests: round trip, a document without the field parses, a bad date is refused, `Required` stays empty.
- [x] 1.4 Texts: `SessionTexts` rows `bedtime_title`, `bedtime_body`, `bonus_until_body`, `breaks_off_title`, `breaks_off_body`, `breaks_on_body` (German and English); `ParentTelegramTexts` for the extra button, the card line, `/heute` and its results. xUnit tests of the German texts.

## 2. PC (Core and Service)

- [x] 2.1 Table `today_overrides` in `DatabaseManager`; `TodayOverrideRepository`; `PolicyContentReader` and `PolicyRevisionStore` read and write `breaksOffDate`.
- [x] 2.2 `TodayCommands` in Core: `Bedtime(userId, addMinutes|noEnd)`, `SetBreaksOff(userId, off)`, `Today(userId)` item, `FitEnd(request)` (design D2, D3).
- [x] 2.3 `BreakEnforcer` and `CategoryBreakEnforcer`: the effective rule in each deciding read, the transitions of design D5 at the tick, at the command and after a revision apply; `offToday` in the status. The breaks-off messages (design D8).
- [x] 2.4 `TodayEndNotice` service: `Observe` in the tick of `UsageMonitorWorker`; `Take` in the approvals (PC bot `approve` and `apx`, web admin `resolve-request`, `ServerTelegramSync.Apply` for `approved_minutes` and `approved_exception`, PC bot `app_exc`).
- [x] 2.5 Routes `GET /api/admin/today`, `POST /api/admin/today/{userId}/bedtime`, `POST /api/admin/today/{userId}/breaks`; `extendEnd` in `resolve-request`; `fitEnd` in the dashboard request items; `offToday` in the breaks routes.
- [x] 2.6 PC bot (Local Mode): the extra row `apx:` on the Grace Request card with the card line; `/heute` and the `tday:` callbacks before the generic request lookup; `/help` text.
- [x] 2.7 Windows tests in `tests/ParentalControl.Tests`: the migration creates `today_overrides`; a revision with `breaksOffDate` stores it and a revision without it clears it; `TodayCommands.Bedtime` keeps the minutes and the start of an existing exception and copies the day schedule without one.

## 3. Policy Server

- [x] 3.1 Column `policy_users.breaks_off_date` (schema migration); `PolicyRepository` read and write; `RevisionBuilder` and `PairingService` with the field.
- [x] 3.2 Server `TodayCommands`: bedtime and breaks off in a savepoint with a revision; 409 for `off:true` without the feature; routes below the device group; `offToday` in the breaks routes.
- [x] 3.3 `GraceAnswers`: the option `x<HHmm>` and the marker `e<HHmm>` for a request for minutes of today with a Fitting End, the card line, the tap in one `Commit` (grant, exception, revision, `approved_minutes`).
- [x] 3.4 `/heute` in `TelegramBot` and `TelegramViews` with the ticket kind of design D10; `/help`.
- [x] 3.5 xUnit tests in `tests/ParentalControl.Server.Tests`: routes (bedtime, no end, already 23:59, feature missing, revision content), Telegram (card with and without the extra option, tap of the extra option, `/heute` taps, offline line), revision and Pairing with the field.
- [x] 3.6 The finding of design D11 on a local server container (120 minutes, Bonus Grant 30, with and without an exception of 150); fix or record the cause.

## 4. Web admin

- [x] 4.1 API client and types: `today`, `bedtime`, `breaksOff` for both hosts; `fitEnd` and `extendEnd`; `offToday`.
- [x] 4.2 `TodayControls` on `ChildTile` (PC and server overview) and on the page "Zeiten"; "Heute aus" on the breaks cards; the extra button in `RequestsCard`. Texts in `i18n/de.ts`.
- [x] 4.3 Vitest tests: the buttons send the commands, show the result, add no unsaved change, hide the breaks button without the feature; the extra approval button. `npm run lint`, `npm run typecheck`, `npm test`, `npm run build`.

## 5. Docs

- [x] 5.1 `GLOSSARY.md`: Bedtime Extension, Breaks Off Today, Fitting End.
- [x] 5.2 Release-note draft `docs/releases/bedtime-extension.md`.
- [x] 5.3 `docs/ROADMAP.md`: the change and its PRs.

## 6. Checks on the test VM 102 (snapshot `test-base-net10`)

- [x] 6.1 `scripts/vm-test.sh` prints `ALL ASSERTIONS PASSED`. Expected: green.
- [x] 6.2 Install the build as a service, `Kid` signed in on the Proxmox console. Set today's end to a time a few minutes ahead, then post bedtime +30 in the local web admin. Expected: the end moves by 30 minutes, the message "Heute darfst du länger: bis HH:MM Uhr." shows in the session of `Kid`, and the session does not lock at the old end.
- [x] 6.3 Break Rule 10/5 for `Kid`, wait for a running Break, post "Pausen heute aus". Expected: the Break ends at once, the breaks-off message shows after the unlock or in the session, no program closes, no next Break comes after 10 minutes of use.
- [x] 6.4 Category Break Rule of a test game category, wait for a running Category Break with a suspended test program, post "Pausen heute aus". Expected: the program resumes (it runs again, it was not closed).
- [x] 6.5 Restart the service with Breaks Off Today. Expected: no Break after the restart; `GET /api/admin/breaks` shows `offToday` true.
- [x] 6.6 Day change: set the admin-only `ControlTimeZone` value to a zone in which the day changes in a few minutes, restart the service, wait for the day change. Expected: `offToday` false and the Break Rule applies again from 0. Set the value back.
- [x] 6.7 Approval with a later end in the local web admin: a Grace Request of `Kid` for 30 minutes near the end. Expected: the extra button with the Fitting End, one tap gives +30 and the new end, one message to the child.
- [x] 6.8 Write the run record `docs/test-runs/2026-12-0X-bedtime-extension-vm102.md`.
