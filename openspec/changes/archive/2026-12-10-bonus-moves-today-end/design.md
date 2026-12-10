# Design

## Context

See proposal.md for the request of the parent and the spec deltas for the required behaviour.

The current code (change `bedtime-extension`) has these properties:

- `TodayEnd.FittingEnd` (Domain) gives the Fitting End, or null if the time fits, if there is no daily allowance below 1440 minutes, or if today's end is 23:59.
- PC: `TodayCommands.FitEnd(userId, date, minutes)` reads the stored Bonus Minutes and the used Allowance Time, and adds `minutes`. `TodayCommands.ExtendTo(userId, end)` writes the exception of today only if `end` is later than today's end.
- Server: `ServerToday.FitEnd(db, deviceId, user, today, now, minutes)` reads today's Bonus Grants (`TodayBreakPlans.TodayBonus`) and the last usage day of the PC, and adds `minutes`. It returns null for `minutes <= 0`. `ServerToday.ExtendTo` writes the exception only for a later end.
- The grant paths add the bonus in different places: PC `UsageRepository.AddBonusMinutes` (PC bot `approve:` and `apx:`, the hook `OnGrantBonusMinutesRequested` for the Parent Menu and the Session Prompt answer, `/api/admin/grant`, `resolve-request`, the Admin app); server `PolicyRepository.InsertGrant` (`GraceAnswers.ApproveMinutes`, `MenuAnswers.Change`, `AdminPolicyApi.GrantAsync`).
- Only the extra row (`apx:` on the PC, the ticket option `x<HHmm>` on the server, `extendEnd` in the PC web admin) moves the end.
- `TodayNotices.Take` gives the later end once, for a path that shows its own message; the tick (`Observe`) shows the message of a later end for each other change.
- `ServerTelegramSync.Apply` (PC in Server Mode) already shows `bonus_until_body` for a decision `approved_minutes` when the revision moved the end.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-09.

## Decisions

### D1. One grant helper per host; the Fitting End before the bonus

Each grant of Bonus Minutes goes through one helper:

- PC: `TodayCommands.GrantToday(int userId, DateOnly date, int minutes)` → `TimeOnly?` (the moved end, or null). If `date` is today of the Control Time Zone, it computes `FitEnd(userId, date, minutes)` first, then calls `UsageRepository.AddBonusMinutes`, then `ExtendTo(userId, fit)`. Else it only adds the bonus.
- Server: `ServerToday.Grant(DbSession db, DeviceRow device, PolicyUserRow user, DateOnly date, int minutes, DateTimeOffset nowUtc)` → `(string GrantId, TimeOnly? MovedEnd)`. The same order: `FitEnd` (with the local time of the device), then `PolicyRepository.InsertGrant`, then `ExtendTo`. The caller keeps its savepoint or its `PolicyService.Change` work, so the grant, the exception and the revision commit together.

The order is important. `FitEnd` reads the stored bonus and adds `minutes`. A call after the insert counts the grant two times, and on the server a call with 0 minutes returns null. A test proves it (30 minutes left, +30 at 19:30, the end becomes 20:30, not 21:00).

Rejected: a computation in each call site. Six PC paths and three server paths would each need the order right.

### D2. The Fitting End is computed at the grant, not when the card came

The tap computes the Fitting End again with the time and the used minutes of the moment of the tap. The button label shows the end at the time of the card, as a preview. This replaces the rule of `bedtime-extension` D2 ("a late tap applies the time of the label").

Why: the common case is a child whose time is over. The session is locked, so the used minutes do not grow, and the time of day does. An end from the card time then gives the child less than the granted minutes. The parent asked that the time is always usable. A late tap with a child that used the PC in the meantime gives the same end, because now and the used minutes grow together.

Consequences:

- The callback data stays as it is: `approve:<id>:<minutes>` on the PC, the option `m<minutes>` on the server. No time goes into a callback, so the limit of 8 letters and digits of a server option is no problem.
- `ExtendTo` still never moves the end earlier. An end that is already later stays.
- The answer and the edited card show the real end after the grant, which can be later than the label.

### D3. The card has no extra row

- PC bot and server bot: each approval option gets the label `ParentTelegramTexts.ApproveMinutesButton(m)` ("✅ +30 Min. erlauben") if its time fits, else `TodayTelegramTexts.ApproveButton(m, end)` ("✅ +30 Min. (bis 20:35)"). With at least one label with an end, each approval button is its own row and "❌ Ablehnen" is the last row (a long label in a row of three gets cut on a phone). Else the layout stays.
- The card line (only if at least one option moves the end): `TodayTelegramTexts.CardLine(todayEnd)` = "⏰ Heute ist um 20:00 Uhr Schluss. Eine Zustimmung verschiebt das Ende, damit die Zeit reicht."
- Server: the ticket keeps the marker `e<HHmm>` with today's end, so each edit of the card keeps its line. The ticket has no `x` option for a new card.
- After a tap: the answer is `ApprovedUntilShort(m, end)` and the edit line is `ApprovedUntil(m, end, time)` if the end moved, else the plain texts. The card line stays in the edit.
- PC web admin: the request item keeps `fitEnd` (the Fitting End of the requested minutes). `RequestsCard` shows one approve button. With `fitEnd` its label is "Annehmen (bis 20:15)" with the hint "Das Ende von heute geht auf 20:15 Uhr, damit die Zeit reicht.". `resolve-request` moves the end for each approval of a request of today. It ignores the field `extendEnd` (the SPA is part of the same build, so no old client sends it; an unknown field is ignored like each other one).

Rejected: keep the extra row and make the plain button also move the end. Two buttons would then do the same thing.

### D4. Old cards keep working

A Grace Request stays open for up to 7 days, so cards from before the update can still get a tap.

- Server: a tap on an old option `x<HHmm>` is an approval of the requested minutes (`ApproveMinutes(request.Minutes)`) with the rule of D2. `IsAllowed` still refuses the marker `e<HHmm>` as a button. `ExtraOf` reads only the marker now.
- PC bot: a tap on an old `apx:<id>:<minutes>:<HHmm>` is the same as `approve:<id>:<minutes>`. The time in it is ignored.

### D5. Child messages

- A path that shows a bonus message gets `endBefore = TodayNotices.EndToday(userId)` before the grant and `TodayNotices.Take(userId, endBefore)` after it. With a later end it shows `bonus_until_body` ("+30 Minuten, und heute darfst du bis 20:35 Uhr."), else the plain bonus message. These paths are: the PC bot approval, `resolve-request`, `/api/admin/grant` of the PC, and the decision `approved_minutes` in Server Mode (`ServerTelegramSync`, no change).
- A path that shows no bonus message (the Parent Menu of both bots, the Session Prompt grant of the PC bot, the server web admin, the Admin app) shows none. The next tick of `UsageMonitorWorker` sees the later end (`TodayNotices.Observe`) and shows "Heute darfst du länger: bis 20:35 Uhr.". So the child always learns of the new end, and gets one message.
- The PC in Server Mode gets the moved end in the same revision as the Bonus Grant. A grant of the server web admin or the Parent Menu has no decision, so the tick shows the message of the later end.

### D6. Results name the new end

- Telegram Parent Menu (both bots): `MenuTexts.Granted(minutes, movedEnd)` = "✅ +30 Min. für heute gegeben." and, with a moved end, " Heute bis 20:35 Uhr.".
- Session Prompt grant of the PC bot: the line names the end too.
- `POST /api/admin/grant` (PC) and `POST /api/admin/devices/{id}/grant` (server) answer the field `todayEnd` ("HH:mm") when the end moved, else no field. The SPA shows "… Heute bis 20:35 Uhr." in the result note and loads the block "Heute" again.
- Admin app: the message box names the new end.

### D7. The Admin app is in scope

The task lists the Parent Menu, the web admin of both hosts and the PC bot. The Admin app (WPF) also has bonus buttons (+15, +30, +60) for today. The rule "each grant of today" covers it, and the change is one call of `TodayCommands.GrantToday` in `UserDetailViewModel.GrantBonus`. The Admin app runs in another process, so the service shows the message of the later end at its next tick (D5). Its texts stay English. In Server Mode the schedule belongs to the Policy Server, so `GrantToday` then only adds the local bonus, as before (found in the apply: the PC must not write a local exception in Server Mode). The admin routes of the PC answer 403 and the PC bot does not poll in Server Mode, so only the Admin app reaches this case; the guard is in `GrantToday` so that each PC path has it.

### D8. No change of the Server Mode protocol

The server writes the exception into the same Policy Revision as the Bonus Grant and sends the existing Request Decision `approved_minutes`. A PC of an older version applies the exception as each other exception. No new decision kind (an older PC refuses an unknown kind with `ShapeError`, `bedtime-extension` D7), and no new Policy Feature.
### D9. The Fitting End adds one more Break (after the VM 102 check)

The check 6.3 on VM 102 (2026-12-10, `docs/test-runs/2026-12-10-bonus-moves-today-end-vm102.md`) found a gap: the Fitting End planned the Breaks of the remaining minutes only, without the Continuous Use of the running cycle. A grant of +15 at 10:14 with 16 minutes left and 39 minutes of Continuous Use (rule 45/10) gave the end 10:35 with no Break in it. A Break then ran from 10:20 to 10:29, and the end locked the session with 7 granted minutes unused.

Decision (by the orchestrator under the user's delegation, 2026-12-10): when the Break Rule is on, the Fitting End adds one more Break to the Breaks of the plan. Within one cycle the Continuous Use brings at most one Break more than the plan of the remaining time, so the time is usable again.

Why not the exact next Break Point: the server computes the Fitting End in Server Mode and has no Break state of the PC. One rule for both hosts keeps the PC and the server equal. A later end costs no time: the Allowance Time still ends the use, and the Compact Counter shows the remaining time.

Trade-off: the end can be up to one Break later than needed. The answer names the end, so the parent sees it.

## WinAPI

No new WinAPI call. The messages use the existing `NotificationManager.SendMessage` path of `TodayNotices` and the bonus message.

## New tables and columns

None. A moved end is the existing schedule exception of today (PC `schedule_exceptions`, server `schedule_exceptions`).

## Risks and trade-offs

- A grant can move the end by more than its minutes. Example: the time of the child is over at 19:30, the end is 20:00, and the parent gives +15 at 19:50. The Fitting End is 20:05, so the end moves by 5 minutes. And with the Break Rule on, the end also includes the Breaks of the time. This is the rule the parent asked for. Each result names the new end, so the parent sees it.
- The server computes the Fitting End from the last usage day of the PC, which can be some minutes old. The rounding to 5 minutes covers most of it.
- A grant on a day without an exception freezes today's minutes and start in a new exception (`bedtime-extension` risk, unchanged).
- The label of a button is a preview. A late tap can give a later end than the label (D2). The answer names the real end.
- The Admin app, the Parent Menu and the server web admin show the new end to the child through the tick, so the message comes up to one tick (about one minute) later.

## Migration

None. No data moves. Old cards keep working (D4).
