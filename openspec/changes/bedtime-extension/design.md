# Design

## Context

See proposal.md for the real case and the spec deltas for the required behaviour.

The current code has these properties:

- A schedule exception is one row per user and day with the daily minutes, the start and the end (PC: `schedule_exceptions`, `ScheduleExceptionRepository.Upsert`; server: `schedule_exceptions`, `PolicyRepository.UpsertScheduleException`). `ScheduleRepository.GetEffectiveLimit` (PC) and `TodayBreakPlans.TodayLimit` (server) give the limit of a day: the exception, else the day schedule, else the base limit.
- An approval of minutes adds Bonus Minutes: PC bot `approve:` and web admin `resolve-request` call `UsageRepository.AddBonusMinutes`; the server bot (`GraceAnswers.ApproveMinutes`) inserts a Bonus Grant, builds a revision and a Request Decision `approved_minutes` in one savepoint (`Commit`).
- A request for a schedule change (`schedule_change`) from the request page is approved as an exception or a weekly day (`ScheduleChangeApproval`, `GraceAnswers.ApproveSchedule`). This change reuses the exception model, not this request path.
- A Break Rule and the Category Break Rules come from `BreakRepository.GetRule` and `CategoryBreakRepository` in the enforcers. `BreakPlanner.ChangeRule(old, new)` with a rule that is off ends a running Break (reason RuleOff) and resets the cycle; `CategoryBreakPlanner.ChangeRule` does the same for a category, and the enforcer resumes its Suspended Apps.
- `PolicyJson` does not refuse unknown properties, so a PC of an older version ignores a new optional field of a user.
- The web admin of the Policy Server has no Grace Request list and no route to answer one.
- The exception list of the page "Zeiten" saves each exception at once (no draft), so a command that writes today's exception does not race with a draft.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-08.

## Terms (new entries in `GLOSSARY.md`)

- **Bedtime Extension**: a parent command that moves today's Schedule Window end of one Restricted User later (+30, +60, or 23:59), stored as the schedule exception of today.
- **Breaks Off Today**: the state of one Restricted User on one day in which the Break Rule and the Category Break Rules do not apply. It is stored as a date.
- **Fitting End**: the earliest end of today at which the remaining Allowance Time after an approval, with its Breaks, fits.

## Decisions

### D1. Pure logic in the Domain

New folder `src/ParentalControl.Domain/Schedule/`:

- `TodayEnd.Extend(TimeOnly currentEnd, int addMinutes)` and `TodayEnd.NoEnd` (23:59). Result at most 23:59; null if `currentEnd` is already 23:59 (refuse).
- `TodayEnd.FittingEnd(TimeOnly now, TimeOnly start, TimeOnly end, int? remainingAfterGrant, BreakRule? effectiveRule)` → `TimeOnly?`:
  - null if `remainingAfterGrant` is null (no daily allowance below 1440) or ≤ 0, or if `end` ≥ 23:59.
  - from = max(now, start); breaks = `BreakPacing.Plan(N, M, remaining, null)?.Breaks` if the rule is on, else 0.
  - needed = from + remaining + breaks × M, rounded up to the next multiple of 5 minutes; above 23:59 (also over midnight) gives 23:59.
  - null if needed ≤ end.
- `TodayEnd.ExceptionFor(today limit, existing exception?, newEnd)`: the exception of today with only the end changed (D3).
- `TodayEndNotice`: the pure state of D7 (`Observe(user, day, end)` and `Take(user, day, end)`).

xUnit tests cover the examples of the spec, the rounding, the cap, midnight and the Breaks.

Rejected: a Fitting End without the Breaks. Since `even-break-pacing` a Break uses window time; without it, a child with the rule 45/10 loses 10 minutes of the bonus.

### D2. One extra button, for the requested minutes only

The Grace Request card has one button per minute option (`ApproveMinuteOptions`, for example 60/30/15). The extra choice exists only for the requested minutes, as its own row "⏰ +30 Min. und bis 20:15 Uhr". Rejected: an extra button for each option; the card gets too long and a parent who gives less does not need a later end.

The end is computed when the card is made and is written into the button (PC bot: callback `apx:<request>:<minutes>:<HHmm>`; server: ticket option `x<HHmm>` for the requested minutes, in the allowed options of the ticket, and the marker `e<HHmm>` with today's end for the card line, which is not a button (a callback option of the server bot has at most 8 letters and digits; found in the apply); PC web admin: `fitEnd` of the request item). A late tap applies the time of the label, not a new computation. If today's end is already the same or later at the tap, only the bonus applies (never an earlier end). A request of a past day gets no extra choice; at the tap a request whose day is no longer today in the Control Time Zone answers "Der Tag ist schon vorbei" for the extra choice.

The card line (one line, German, only with the extra choice): "⏰ Heute ist um 20:00 Uhr Schluss. Damit die Zeit reicht, braucht es bis 20:15 Uhr." Decided: yes, tell the parent; this was the real case. The line is part of the card, so the edit after an answer keeps it.

Remaining Allowance Time for the computation: PC = `DailyMinutes + BonusMinutes − AllowanceUsed` (with the Pending Usage, as `BreakEnforcer.PlanInputs`) + the requested minutes. Server = today's daily minutes of the policy + `TodayBreakPlans.TodayBonus` − `minutesUsed` of the last usage day of the PC + the requested minutes. The server value is a little old (the PC sends usage every few minutes); the parent sees the time on the button.

### D3. A Bedtime Extension writes the exception of today

`TodayEnd.ExceptionFor`: an existing exception of today keeps its minutes and start; else the minutes and the start of today's limit (day schedule, else the base limit; on the server with the defaults of `TodayLimit`). The end is the new end. A new end that is not after the start is refused (cannot happen with +30/+60/23:59 and a valid limit).

- PC: `TodayCommands.Bedtime(userId, addMinutes | noEnd)` in `ParentalControl.Core` writes through `ScheduleExceptionRepository.Upsert`. Used by the routes, the PC bot and the approvals.
- Server: `TodayCommandsServer.Bedtime(db, key, device, user, …)` upserts the exception and calls `RevisionBuilder.BuildAndStore` in a savepoint, as `GraceAnswers.Commit`; `PolicyRefusedException` rolls back. Used by the routes, the bot and `GraceAnswers`.
- No limit on the PC (`GetEffectiveLimit` null): refuse with 409 "Für diesen Benutzer gibt es heute keinen Zeitplan."

### D4. Breaks Off Today is a stored date, also in the policy

- PC: new table `today_overrides (user_id INTEGER PRIMARY KEY REFERENCES users(id) ON DELETE CASCADE, breaks_off_date TEXT NULL)`, created with `CREATE TABLE IF NOT EXISTS` in `DatabaseManager`. `TodayOverrideRepository.GetBreaksOffDate(userId)` and `SetBreaksOffDate(userId, date?)`.
- Server: new column `policy_users.breaks_off_date TEXT NULL` (a migration step of `ServerSchema`, `ALTER TABLE … ADD COLUMN`).
- Policy Revision: `PolicyUser.BreaksOffDate` (`breaksOffDate`, "yyyy-MM-dd", `WhenWritingNull`). `PolicyContentValidator` checks the format; `PolicyContentComparer` compares it; `PolicyContentReader` reads it on the PC (first revision of a Pairing); `PolicyRevisionStore` writes it (null clears); `RevisionBuilder` and `PairingService` on the server.
- The day off applies when the stored date equals today of the Control Time Zone (PC: `ControlTime.Current.Today`). So the day change ends it with no job, and a restart keeps it. A date of an earlier day does nothing; the server and the PC clear nothing.
- Policy Feature `breaks_off_today` joins `PolicyFeatures.Known`. It is not in `PolicyFeatures.Required`: the field only relaxes, and an older PC that ignores it restricts more (not fail open, ADR 0017 decision 1). The server refuses `off:true` for a device without the feature (409, and no button in the web admin and in `/heute`), so the parent never sees "aus" while an old PC still has the Breaks.

Rejected: a Server Command `breaks_off`. It expires after 2 minutes, an offline PC never gets it, it does not survive a reinstall of the policy, and the server cannot show the state. A Policy Revision is durable, reaches an offline PC later, and is the path of each other policy edit.

### D5. The enforcers use the effective rule

`BreakEnforcer` and `CategoryBreakEnforcer` get one read of the effective rule: the stored rule, or the same rule with `Enabled = false` if the user has Breaks Off Today. Each read that decides a count, a warning, a Break, `MinutesUntilNextBreak` or the plan uses it (grep of `BreakRepository.GetRule` and the category rule reads). The stored rule is never written from it; `_seenRules` and `RecheckStoredRules` keep the stored rule, so no false rule change comes.

Each enforcer keeps the last seen off state per user in memory. At a tick, at a command and after a revision apply, a change runs:

- off starts: `BreakPlanner.ChangeRule(stored, off)` (ends a running Break, resets the cycle) and for each category with a rule `CategoryBreakPlanner.ChangeRule(stored, off)` (ends a running Category Break; the enforcer resumes its Suspended Apps). The child gets the message of D8, not the end message of a Break.
- off ends (next day or the parent): `ChangeRule(off, stored)`, so the cycle starts at 0.
- first observation after a service start: no transition; but if the day is off and a Break still runs, the enforcer ends it (state based, so a crash between the write and the end cannot leave a Break).

A Break that ends leaves the session locked; the child unlocks it (hard rule). No program closes or is killed.

### D6. Routes and UI

- PC (`WebServerHost`): `GET /api/admin/today`, `POST /api/admin/today/{userId}/bedtime`, `POST /api/admin/today/{userId}/breaks`. Items: `{ userId, username, date, scheduleStart, scheduleEnd, normalEnd, extended, breaksOff, breaksFeature }`; `normalEnd` is the end of the day schedule or the base limit without the exception; `extended` is true if today's end is later than `normalEnd`; `breaksFeature` is always true on the PC. Errors 400/404/409 with a German `error`.
- `resolve-request` accepts `extendEnd`; the dashboard request items get `fitEnd` ("HH:mm" or null) for a pending request for minutes of today.
- Breaks routes: `offToday` in each item.
- Server (`AdminPolicyApi`, group of the device): the same three routes and `offToday` in the breaks routes.
- `web/admin`: a component `TodayControls` (block "Heute") on `ChildTile` (both hosts) and on the page "Zeiten" per child. It loads `today` with the page data. Buttons are commands (ADR 0018 decision 8: not fields of the save bar). Texts in `i18n/de.ts`; lucide icons `Moon` and `Coffee`. `RequestsCard` of the PC shows the extra button when `fitEnd` is set.

### D7. The child message of a later end

`TodayEndNotice` keeps per user the last seen end of today in memory (a singleton in the service, with a lock). `Observe` returns the new end only if the day is the same and the end is later; the first end of a day (also after a restart) is only stored. `Take` does the same for a path that shows its own message, so the end change is shown once:

- The tick of `UsageMonitorWorker` calls `Observe` for each Restricted User and shows "Heute darfst du länger: bis {end} Uhr." (new keys `bedtime_title`, `bedtime_body`).
- An approval of minutes (PC bot, web admin, Server Mode decision `approved_minutes`) calls `Take` first: with a later end it shows one message `bonus_until_body` ("+{minutes} Minuten, und heute darfst du bis {end} Uhr."); else the plain bonus message.
- An approved schedule exception (`exception_body` names the end) calls `Take` and drops the value.
- In Server Mode the decisions of a poll round apply right after its revision, before the next tick in most cases. If the tick wins, the child gets two messages (end, then bonus). Accepted.

Rejected: a new Request Decision kind for minutes with an end. An older PC refuses an unknown kind (`ShapeError`), so the request stays open for 7 days. The policy change and the existing `approved_minutes` decision give the same result.

### D8. The child message of Breaks Off Today

The enforcer of D5 that sees the parent's change shows `breaks_off_title` with `breaks_off_body` ("Deine Eltern haben die Pausen für heute ausgeschaltet. Morgen gelten sie wieder.") or `breaks_on_body` ("Die Pausen gelten heute wieder."). Only `BreakEnforcer` sends it, one time per change, also if the user has only Category Break Rules. The day change sends nothing. The messages are fixed `SessionTexts` rows with German and English (preset "en"). If a Break ran, the session stays locked after its end, and Windows does not show a session message in a locked session (found in the VM check 6.3: the message was lost with a timeout of 20 seconds and also with no timeout). So the message then waits in the enforcer and shows in the first tick with an unlocked session of the user, if the day off still applies (a message at the moment of the unlock did not show either).

### D9. No "Pausen heute aus" on the approval card

The card stays: approvals, the extra choice of D2, decline. "Pausen heute aus" is in `/heute` and in the web admin, one tap away. A combination would double the buttons, and more time and no Breaks are different wishes. Recorded as decided.

### D10. Telegram `/heute`

A new command, not buttons in `/status`: `/status` is a text report and is sent for all devices at once.

- Server: `TelegramBot` dispatches `/heute` through `DeviceCommand` (device selection as `/status`). `TelegramViews.Today` sends one message per Restricted User with a ticket (`TicketToday`, ref = SID, options `b30`, `b60`, `bx`, `p1`, `p0`). A tap runs D3/D4 and edits the message; an offline device gets the line of the existing offline text. `/help` lists it.
- PC (Local Mode): `TelegramBotService` answers `/heute` with buttons `tday:<userId>:b30|b60|bx|p1|p0`. The callback branches before the generic request lookup.

### D11. The Break Plan finding (`playMinutes` 180)

By design D8 of `even-break-pacing`, `todayPlan` is the plan of the whole day: daily minutes plus today's Bonus Minutes, not the remaining time. 180 = 150 + 30 fits the exception that the parent added by hand (daily minutes 150 = 120 + the bonus) plus the Bonus Grant of 30. The apply checks it on a local server container (120 minutes, a Bonus Grant of 30, no exception: expect 150; with an exception of 150: expect 180). If the server double counts, the fix goes into this change; else the test record names the cause. The real server (LXC 221) is not touched. With this change the parent no longer needs to put the bonus into the exception minutes.

Result of the apply: the server xUnit test `TodayServerTests.The_plan_of_today_counts_the_daily_minutes_and_the_bonus_once` runs the server on a TestServer (the code of the container image) and gives 150 without the exception and 180 with the exception of 150. The server counts each value once.

Correction of the cause (orchestrator, 2026-12-08): the real values were a daily allowance of 120 and 60 Bonus Minutes (30 through Telegram, 2 × 15 through the web admin), not a hand-made exception. 180 = 120 + 60, the allowance of the whole day. D8 of `even-break-pacing` defines `todayPlan` as the plan of the whole day (daily allowance plus today's Bonus Minutes; the used minutes are not subtracted), and the scenarios "Plan of today" and "Plan on the server" of `usage-breaks` agree. The shown plan does not contradict the spec. No defect, no fix.

## WinAPI

No new WinAPI call. The messages use the existing `NotificationManager.SendMessage`; the end of a Category Break uses the existing resume path of `CategoryBreakEnforcer`.

## New tables and columns

- PC: table `today_overrides (user_id, breaks_off_date)`.
- Server: column `policy_users.breaks_off_date`.
- No other table or column changes. A Bedtime Extension uses the existing `schedule_exceptions`.

## Risks and trade-offs

- The server computes the Fitting End from the last usage day of the PC, which can be some minutes old. The parent sees the time on the button and can add +30 later.
- The Fitting End uses `BreakPacing.Plan` of the remaining time without the Continuous Use of the cycle; the real Break Point can differ by a few minutes. The rounding to 5 minutes covers most of it.
- A Bedtime Extension on a day without an exception freezes today's minutes and start in a new exception. A later edit of the day schedule for today's weekday does not change today. Accepted: the exception list shows it, and it ends with the day.
- In-memory notice state: after a service restart, a later end that came during the downtime gives no message. Accepted.

## Migration

`today_overrides` is created at the service start. The server adds `breaks_off_date` with its schema migration. No data moves.
