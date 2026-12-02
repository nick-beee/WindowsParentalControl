# Design

## Context

See proposal.md for the motivation and `specs/category-breaks/spec.md` for the required behavior. The current state that shapes the approach:

- **Session Break.** `BreakEnforcer` (Service) and `BreakPlanner` (`src/ParentalControl.Domain/Breaks`) give the session Break of `usage-breaks`. `UsageMonitorWorker.ProcessTick` runs, in this order: the session count, the Allowance Time and the Schedule Window (`CheckLimits`), `BreakEnforcer.Tick`, then `CategoryEnforcer.Tick`. An error in `CategoryEnforcer.Tick` fails the tick (Storage Lockdown count).
- **Category Usage.** `SessionProbeHost` turns the Session Probe samples into whole minutes and calls `UsageLedger.AddCategory`. This is the only call of `AddCategory`. No penalty, no sync and no data of the Session Agent goes through it.
- **Suspension.** `SuspensionPlanner` plans each tick from `ExeVerdict(Category, IsExhausted, IsBlocked)`, `WasForeground`, the records, the holds and the guards. It returns `ToSuspend`, `ToResume`, `ToDrop` and `ToRelabel`. `SuspensionReason` has `Limit` and `Blocked`; the table `suspended_processes` stores the reason as text (`'limit'`, `'blocked'`), and an unknown text reads as `Limit`. `PendingSuspensions`, `SessionEndHolds`, `SessionEndGuards`, `ResumeEvidence` and `ResumeLocks` are in `Domain/Categories`. `CategoryEnforcer` suspends with `NtSuspendProcess` and resumes with `NtResumeProcess`.
- **Policy sync.** `PolicyJson` ignores an unknown property, so a new field of a Policy Revision is silently dropped by an older PC. `PolicyRevisionCheck` refuses the whole revision for a settings key outside `PolicySettings.AllowedKeys`, and `ServerCommandCheck` refuses an unknown command kind. The settings of the Policy Server are global: each revision of each device carries all stored keys. The server reports its features to the PC (`features`, header `X-PC-Server-Features`, change `server-telegram` D14), but the PC reports nothing to the server.
- **Telegram.** The change `server-telegram` (code merged, not archived) moved the bot to the server in Server Mode. A Parent Alert is typed data with a kind from `ParentAlertKinds`; the server refuses an unknown kind.
- **Child texts.** `SessionTexts` holds the fixed session texts of the presets "de" and "en"; `ChildMessageKeys.All` holds the editable `msg_*` keys, which are also policy settings keys.

## Goals / Non-Goals

**Goals:**
- The logic of the Category Play Time, the Category Rest and the Category Break in pure code in `ParentalControl.Domain`, tested on the Mac.
- One source of minutes for the Category Usage and the Category Play Time.
- The Category Break reuses the suspension path of the Category Limits, so that each existing protection (Pending Suspension, Session End Hold, Session End Guard, Child Resume, Resume Lock, fallback lock, Lock Deferral) applies without a second implementation.
- An older PC never enforces a revision without the Category Break that the parent set (fail closed).

**Non-Goals:**
- A change of the session Break or of `BreakPlanner`.
- Per-device settings on the Policy Server. ADR 0017 names them as the way for a later change that needs a new settings key.

## Decisions

Each decision below was decided by the orchestrator under the user's delegation (2026-12-01). The user delegated the decisions of the open questions with the recommended option.

### D1. One Category Break Rule per Restricted User and App Category, off by default
The rule has `enabled`, N (10 to 240) and M (5 to 120), the ranges of the session Break Rule. Each App Category except System can have one. Without a row, the category has no Category Break.
- *Rejected:* a default rule (for example Games 60/15) after the update. The session Break is already on by default (usage-breaks D2), and a second automatic stop after an update surprises the child and the parent. The parent turns it on in the card.
- *Rejected:* a rule per App Rule (per game). The roadmap asks for categories; a rule per exe needs a second count and a second editor. It can come later.
- *Rejected:* a rule for System. System is never counted and never suspended.

### D2. The Category Play Time counts the Category Usage minutes, not the running time
`SessionProbeHost` calls `CategoryBreakEnforcer.AddPlay(userId, category, minutes, sampleUtc)` next to `UsageLedger.AddCategory`, with the same whole minutes. So a minute of play is a minute of Category Usage: the Counted Process rules (Foreground Window, focus window, windows below the Foreground Window, the window below the cursor with `noActivate`, the WebView2 rule, the Agent Window Budget) decide both.
- *Rejected:* the time that a process of the category runs. A launcher (Steam, Epic) and tray helpers run all day in Games; the child would get a Games break while it does homework. A minimized game would count.
- *Rejected:* a second seconds counter in the probe host. Two counters drift, and the child sees two numbers.
- *Rejected:* data of the Session Agent (security rule of `CLAUDE.md`).
- The service has no trusted idle signal: the agent is untrusted, and the probe reads no input. So idle time in front of a game counts as play, as it counts for the Category Limit. A real stop is a lock, a sign-out or another program.

### D3. The Category Rest: M minutes without play of that category
The state stores `last_play_utc` per user and category: the time of the last sample that added play time. `AddPlay` and each tick compare `now − last_play_utc` with M of the rule: at M or more, the Category Play Time becomes 0 before the new minutes add.
- So each reason for no play is a Category Rest: another program, a lock, a sign-out, sleep, the PC off. No session event is needed, and the session Break resets the count only if it is at least M long.
- No reset at midnight, as in usage-breaks D5. A Schedule Window end stops the play anyway.
- Service start (as usage-breaks D5): if a session of the user is unlocked at the start and the PC did not restart after `last_play_utc` (boot time = now − system uptime), `last_play_utc` becomes the start time, so the down time counts neither as play nor as a Category Rest. Else the time from `last_play_utc` counts toward a Category Rest.
- `last_play_utc` is stored with each counted minute and at each tick, so it is at most one minute old after a crash.
- *Rejected:* a reset at a sign-out. A sign-out of 2 minutes would give a free reset.
- *Rejected:* the session Rest of `usage-breaks` for the category. Then 20 minutes of homework in an unlocked session would not reset the Games count, but homework is a rest from games.

### D4. A Category Break is a third suspension reason in the existing planner
- `SuspensionReason` gets `CategoryBreak` (table value `'category_break'`). `ExeVerdict` gets `IsInBreak`. `CategoryEnforcer` builds the verdict with `IsInBreak = CategoryBreakEnforcer.IsRunning(userId, category)`.
- `SuspensionPlanner` suspends a candidate if `IsBlocked || IsExhausted || IsInBreak`, with the same candidate rule (`WasForeground` today) and the same Pending Suspension, holds and guards. The record keeps the first reason of the order block, limit, Category Break; `ToRelabel` changes it when a reason ends or a stronger one starts. A record resumes only when no reason applies.
- `PendingSuspensions` drops a Pending Suspension only if the exe has time left and is not in a Category Break (the block rule stays).
- `ResumeEvidence` and `ResumeLocks` use the same predicate "still has a reason", so a Child Resume during a Category Break counts, and a Resume Lock ends when no counted exe has a reason any more (the end of the Category Break is enough).
- The fallback lock (`SessionManager.LockSession`, `WTSDisconnectSession`) and its alert apply unchanged; the unlock check tries again while the reason holds. The Lock Deferral of `session-lock` delays it, as for each fallback lock.
- The never-suspended rule (`ProbeCategoryTime`, Probe Lock in Shadow Mode) treats a category in a Category Break as exhausted.
- WinAPI: no new call. `NtSuspendProcess` and `NtResumeProcess` (ntdll) through the existing `CategoryEnforcer` path, `WTSSendMessageW` through `NotificationManager.SendMessage` without wait for the messages, `WTSDisconnectSession` for the fallback lock.
- *Rejected:* a second enforcer that suspends on its own. It would need its own records, holds, guards and restart recovery, and two enforcers could resume each other's processes.
- *Rejected:* lock the session for a Category Break. The roadmap wants the other categories to keep working.

### D5. Order in the tick and with the other limits
`UsageMonitorWorker.ProcessTick`: count → `CheckLimits` (Allowance Time, Schedule Window) → `BreakEnforcer.Tick` (session Break) → `CategoryBreakEnforcer.Tick` → `CategoryEnforcer.Tick`. The Category Break check runs before the suspension plan, so a Category Break that starts in a tick suspends in the same tick.
- `CategoryBreakPlanner` gets the flags "a session limit or the session Break locks in this tick or runs", the time to the end of the Allowance Time and the Schedule Window, the time to the next session Break, and for each category the time to the end of its Category Limit (without App Limits). It starts no Category Break and sends no warning if one of them comes at the same time or before (spec "The session limits and the session Break come first", "A Category Limit comes first").
- An App Limit of one exe does not stop the Category Break of its category: the Category Break is about the category.
- The end of a Category Break is the earlier of `start + M` and today's Schedule Window end (`ScheduleRepository.GetEffectiveLimit`), as usage-breaks D8.
- A running Category Break continues while the session is locked; its end resumes the processes in the locked session. This keeps one clock per break and needs no special case.
- An error in `CategoryBreakEnforcer.Tick` fails the tick like an error of the category check, because it is a limit check (fail closed into the Storage Lockdown count).

### D6. Messages to the child
Fixed session texts in `SessionTexts` (title `break_title`), sent with `NotificationManager.SendMessage` without wait. `{name}` is `CategoryNames.For(category, preset)`.

| Key | "de" | "en" |
|---|---|---|
| `cbreak_warn` | In {minutes} {minutes\|Minute\|Minuten} beginnt die Pause für {name}. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen. | The break for {name} starts in {minutes} {minutes\|minute\|minutes}. Please save your work. Your programs stay open. |
| `cbreak_start` | Pause für {name}! Der Computer pausiert {name} jetzt für {minutes} {minutes\|Minute\|Minuten}, bis {break_end} Uhr. Nichts wird geschlossen. Andere Programme kannst du weiter benutzen. | Break for {name}! The {name} programs pause now for {minutes} {minutes\|minute\|minutes}, until {break_end}. Nothing closes. You can use your other programs. |
| `cbreak_running` | Die Pause für {name} dauert noch bis {break_end} Uhr ({minutes} {minutes\|Minute\|Minuten}). Das Programm bleibt offen und läuft danach weiter. | The break for {name} lasts until {break_end} ({minutes} {minutes\|minute\|minutes} left). The program stays open and continues after the break. |
| `cbreak_end` | Die Pause für {name} ist vorbei. Deine Programme laufen weiter. | The break for {name} is over. Your programs continue. |

- `cbreak_running` goes out at most one time in 60 seconds per user and category, before the suspension of a process that a new start or a new Foreground Window brought. `cbreak_end` goes out only if the break suspended at least one process (`suspended_any`), so homework is not interrupted by a message about games.
- *Rejected:* editable `msg_cbreak_*` keys. They would join `ChildMessageKeys.All` and so the settings allowlist. The server settings are global, so the first save of the settings dialog or a preset switch on the server would put them into each revision of each device, and each PC before this change would refuse each revision (D10). A later change can make them editable with per-device settings (ADR 0017).

### D7. The widget and the tray tooltip
`AgentStatus` gets `categoryBreaks: [{ category, endsUtc }]`, at most 6 entries (one per category except System), so the frame cap of `AgentStatusLimits` holds. The agent shows one line per entry, "Spiele: Pause bis 15:15" ("de") or "Games: break until 15:15" ("en"), below the remaining time, and the same lines in the tray tooltip. The service decides the list from its own state; the agent only shows it. The Lock Reason does not change. The agent ships with the service, so an older agent does not meet a newer service.

### D8. The parent ends a Category Break
- Web admin: `POST /api/admin/category-breaks/{userId}/{category}/end`.
- Telegram in Local Mode: `/break` lists the session Break and each running Category Break with a button. The `callback_data` is `cbk_end:<userId>:<categoryIndex>:<breakStartUnixSeconds>` (at most 40 bytes, the limit is 64), checked against the configured chat. The service ends the break only if its stored start equals the start in the button.
- Server Mode: the new Server Command `end_category_break` with `sid`, `category` and an optional `breakStartedUtc` (only from a Telegram button). The checks and the result values are those of `end_break`.
- The end sets the Category Play Time to 0 and writes `CATEGORY_BREAK_ENDED` with the reason "parent". The resume runs in the same tick through the planner.
- *Rejected:* an optional `category` field on `end_break`. A PC before this change ignores the unknown field and ends the session Break instead: a wrong action without an error. A new kind is refused by an older PC (`UnknownKind`), so the web admin shows "failed".
- *Rejected:* a request of the child to end a Category Break. The Grace Request is for minutes and schedules; a break request would undo the purpose.

### D9. Telegram notice
The notice at a Category Break start uses the existing setting `telegram_notify_break` (off by default) and the German parent texts.
- Local Mode: the bot of the PC sends "Pause für Spiele von Kid bis 15:15 Uhr." with the button "Pause beenden" (D8).
- Server Mode: the PC sends the Parent Alert kind `category_break_started` with `sid`, `category`, `breakStartedUtc` and `breakEndsUtc`, only if the server reports `category_breaks`. The server checks the fields, sends the text with the device name, and its button makes `end_category_break` with the start. The button uses a server ticket (server-telegram D5, ADR 0016 decision 4) of the new kind `category_break`, which holds the device, the SID, the category and the start; the callback data is `t:<ticketId>:<option>` and has no value from the device. The `/break` of the server stays as it is: the server has no live state of a Category Break.
- *Rejected:* a setting `telegram_notify_category_break`. A new settings key has the problem of D6. The parent who wants break notices wants both kinds.

### D10. Policy sync and version compatibility (ADR 0017)
The rule: a new policy item that restricts the child must never be silently dropped by an older PC. Five parts:
1. **Field.** `PolicyUser` gets `categoryBreakRules` (`[{ category, enabled, useMinutes, breakMinutes }]`), nullable and with the constructor default `= null`, as `Removed = false` has. `PolicyJson` sets `RespectRequiredConstructorParameters`, so a parameter without a default is required: without the default, the new PC would refuse each revision of an older server, and the new server would refuse the pairing request of an older PC. The new optional fields of the Parent Alert and `breakStartedUtc` of `end_category_break` get a default for the same reason. The new server always sends it, also as `[]`. The new PC replaces the rows of that user from a list and keeps them for `null` (an older server, which does not know the field). `PolicyContentValidator` refuses System, an unknown category, a category two times for one user, and a value out of range.
2. **Guard key.** If a revision has at least one Category Break Rule that is on, the revision builder adds the settings key `policy_requires` = `category_breaks`. It is never stored in the server table `settings`, and the settings route refuses it. A PC before this change refuses the whole revision, because the key is not in its allowlist: it keeps its last policy and its last error shows the refusal. The new PC knows the key, checks each name against `PolicyFeatures.Known` (`category_breaks`), refuses the revision for an unknown name (a later feature), and does not store the key. The comparer that checks an applied revision ignores the key.
3. **PC features.** The PC adds `&features=category_breaks` to each poll target. The query is part of the signed canonical string, so the server can trust it as the statement of that device. The server stores it in `devices.policy_features` at each valid poll. An older server ignores the parameter: the poll route of `server-v0.1.0` and of `main` reads only `after`, and the signature check uses the raw request target (`IHttpRequestFeature.RawTarget`), so the signed target with the new parameter passes.
4. **Server checks.** The server refuses `PUT .../category-breaks/...` with `enabled: true` for a device without `category_breaks` (409, German text) and offers `end_category_break` only to such a device. So the guard key reaches an older PC only after a downgrade or a race; then that PC refuses the revisions and the device list shows it (`revisionBehind` and the missing feature).
5. **Server feature.** The server adds `category_breaks` to its features. The PC sends the Parent Alert `category_break_started` only to such a server, and it shows in the Admin app when the server does not know category breaks.
- *Rejected:* only the new field. An older PC drops it without an error: fail open.
- *Rejected:* a format version number in the revision. A PC before this change does not check it.
- *Rejected:* rules in `settings` (one JSON key). The settings are global, not per user, and the key goes to each PC.
- Cost: a PC that refuses revisions also gets no new Bonus Grants and no other change until it updates or the parent turns the rule off. The server check of part 4 makes this rare, and the device list shows it.

### D11. Admin routes and the card
- `GET /api/admin/category-breaks` → `200 [{ "userId": 3, "username": "Kid", "categories": [{ "category": "Games", "enabled": true, "useMinutes": 60, "breakMinutes": 15, "playMinutes": 22, "breakEndsAt": null }, …] }]`. Each App Category except System is in the list; a category without a row has `enabled: false` and the form values 45 and 10. `breakEndsAt` is ISO 8601 UTC or null. On the server `playMinutes` is 0 and `breakEndsAt` null, and each user item has `deviceSupported` (the feature of D10.3); on the PC it is always true.
- `PUT /api/admin/category-breaks/{userId}/{category}` with `{ "enabled", "useMinutes", "breakMinutes" }` → `200` with the item; `400` for a range, System or an unknown category; `404` for a user that is not restricted; `409` on the server for a device without the feature.
- `POST /api/admin/category-breaks/{userId}/{category}/end` → `200 { "ended": true }`; `409` if no Category Break runs (on the PC). On the server the route sends `end_category_break` and answers as the `end_break` route of the server does.
- The deny-by-default gate of `AdminRoutePolicy` covers the routes; in Server Mode the PC answers 403 as for each admin route.
- Card "Pausen" (`web/admin/src/views/BreaksCard.tsx`): below the session rule of each user, a table "Pausen pro Kategorie" with a row per category: switch, N, M, state ("12 / 60 Min. genutzt", "Pause bis 15:15 Uhr"), save and end button. The range check runs before the `PUT`. On the server the switch is off and disabled with the text of the spec when `deviceSupported` is false. New strings in `web/admin/src/i18n/de.ts`, for example `categoryBreaksTitle: 'Pausen pro Kategorie'`, `categoryBreakRunning: (time) => \`Pause bis ${time} Uhr\``, `categoryBreakPlay: (used, total) => \`${used} / ${total} Min. genutzt\``, `categoryBreakUnsupported: 'Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC.'`.
- *Rejected:* a separate card. The parent finds all breaks in one place.

### D12. Data
On the PC (`DatabaseManager` schema block, `CREATE TABLE IF NOT EXISTS`):
- `category_break_rules (user_id INTEGER NOT NULL REFERENCES users(id), category TEXT NOT NULL, enabled INTEGER NOT NULL, use_minutes INTEGER NOT NULL, break_minutes INTEGER NOT NULL, updated_at TEXT NOT NULL, PRIMARY KEY (user_id, category))`.
- `category_break_state (user_id INTEGER NOT NULL REFERENCES users(id), category TEXT NOT NULL, play_minutes INTEGER NOT NULL DEFAULT 0, last_play_utc TEXT NULL, break_started_utc TEXT NULL, break_ends_utc TEXT NULL, suspended_any INTEGER NOT NULL DEFAULT 0, warned_5 INTEGER NOT NULL DEFAULT 0, warned_1 INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (user_id, category))`.
- `suspended_processes.reason` gets the value `'category_break'`; no schema change.
- `EventType` gets `CATEGORY_BREAK_STARTED` and `CATEGORY_BREAK_ENDED` (detail: category, reason "elapsed", "schedule end", "parent" or "rule off"). A refused revision because of `policy_requires` uses the existing `SERVER_SYNC` event with the missing feature in the detail.
- The policy apply (central-policy-server D8, step 3) also replaces `category_break_rules` of each user with a non-null list.

On the server (`server.db`, one new schema step):
- `category_break_rules (user_id INTEGER NOT NULL REFERENCES policy_users(id) ON DELETE CASCADE, category TEXT NOT NULL, enabled INTEGER NOT NULL, use_minutes INTEGER NOT NULL, break_minutes INTEGER NOT NULL, PRIMARY KEY (user_id, category))`.
- `devices.policy_features TEXT NULL`.
- The step rebuilds `commands` for the kind `end_category_break` in its `CHECK`, as the step of `server-telegram` did.

### D13. Pure logic in `ParentalControl.Domain`
- `Breaks/CategoryBreakRule` (record, range check, `IsAllowedCategory`), `Breaks/CategoryBreakState`, `Breaks/CategoryBreakPlanner`: pure functions over one user and category. Inputs: the rule, the state, the time, one event (play minutes with the sample time, tick, service start with or without an unlocked session and the boot time, rule change, end by the parent) and the order flags of D5. Output: the new state and actions (warn 5, warn 1, start with the end time, end with a reason).
- `Breaks/CategoryBreakTexts` and the rows of `SessionTexts` (D6), `Breaks/CategoryBreakCallback` (D8).
- `PolicySync/PolicyFeatures` (the known names, the parse of `policy_requires` and of the poll query), the changes of `PolicyRevisionDocument`, `PolicyContentValidator`, `PolicySettings`, `ServerCommand` and `TelegramProtocol`.
- `CategoryBreakEnforcer` (Service) reads and writes through a new `CategoryBreakRepository` (Core), calls the planner under one lock, and sends the messages after the lock. It does not depend on `CategoryEnforcer`; `CategoryEnforcer` reads `IsRunning` from it.

### D14. ADR 0017
The compatibility rule of D10 binds each later change of the policy format and the PCs already in the field. It is hard to reverse, so it gets ADR 0017 "Policy features between the PC and the Policy Server". `CLAUDE.md` then names 0018 as the next number.

## Risks / Trade-offs

- [Anti-cheat software refuses `NtSuspendProcess` for a game.] → The fallback lock locks the whole session for the rest of the Category Break, and the parent gets an alert with the exe. The hard rule holds. The parent can turn the rule off for that category. A VM check simulates the refusal.
- [An online game loses its connection during a Category Break of 15 minutes.] → Accepted, as for a Category Limit. The program stays open.
- [Windows ends a suspended Store app (lifecycle management of packaged apps).] → `NtSuspendProcess` is not a lifecycle suspension, but Windows 11 can behave differently. A check on VM 103 confirms that a Store game survives a Category Break.
- [Idle time in front of a game counts as play.] → The same as for the Category Limit. Documented in the proposal.
- [The Category Play Time has a precision of about 1 minute.] → Whole minutes, as the Category Usage. The 5-minute warning absorbs it.
- [A downgraded PC refuses each revision while a rule is on (D10).] → The device list shows it; the server refuses new rules for it; the parent updates the PC or turns the rule off.
- [Two messages at once: a Category Break start and a Category Limit warning.] → D5 sends no break warning or start if a limit comes first; a limit warning of another category can still come in the same tick.
- [The Session Agent is in Unknown. An Unknown Category Break could see the agent as a never-suspended program.] → The Agent Window Budget exempts the agent's own time, as for an exhausted Unknown.

## Migration Plan

1. Release a server image with this change first. It reports `category_breaks`, accepts the new routes and the Parent Alert kind, and sends `categoryBreakRules` (empty for each user until the parent sets a rule). PCs before this change ignore the field and see no guard key, so they keep working.
2. Release the PC version. At its first poll it reports `category_breaks`; then the parent can turn on Category Break Rules for it.
3. Release notes: Category Breaks are off after the update; update the Policy Server before the PCs; a PC needs this version before a Category Break Rule can be turned on for it.
4. Rollback of a PC: install the previous version. The service stop resumes all Suspended Apps; the older version ignores the new tables and reads a left `'category_break'` record as a limit record, which resumes when the exe has time left. In Server Mode with a rule on, the older PC refuses the revisions (fail closed) until the parent turns the rules off. Rollback of the server: the older image refuses the newer schema (existing check); keep a copy of `/data` before the update.
5. Archive order: archive `server-telegram` before this change, because the Telegram parts of this change build on its Parent Alerts and Parent Chat.

## Notes from the build

- **"A Category Limit comes first" and "Game with a longer App Limit".** The two scenarios conflict if "or ended before" means each tick after the limit end. The build reads it so: a Category Limit that ends in the same tick as the Category Break would start, or before the Category Break would start (within the minutes that remain), comes first and stops the warnings and the start. A Category Limit that ended in an earlier tick does not stop a Category Break: then only an exe with a longer App Limit can still add Category Play Time, and its Category Break applies. The service passes `MinutesUntilCategoryLimit = 0` from the tick in which the limit is reached until the Category Play Time grows after that tick (only an exe with a longer App Limit can add play then), and null after that (`CategoryBreakEnforcer`).
- **The margin of the session end.** No Category Break starts while the Allowance Time or the Schedule Window ends in 1 minute or less (`MinutesUntilSessionEnd <= 1`), or ended.
- **Category Rest in the tick.** `last_play_utc` is stored with each counted minute only. The tick compares it with M (design D3); it does not move it, else no Category Rest could be found.
- **Recorded suspensions without a Foreground Window.** A record with the reason limit or Category Break keeps both reasons without a new Foreground Window (before #133 a restart emptied the Foreground history). A record with the reason block needs a Foreground Window today for a limit or a Category Break, as before.
- **The Foreground history is stored (#133, VM check 8.9).** The service stop resumes all Suspended Apps and deletes their records. Before this note the Foreground history was in memory only, so after a start a minimized game was no suspend candidate and ran during the break. Now `SessionProbeHost` stores each path that is new for the user and day (`ForegroundRecord.Added`) in `foreground_history`, after the probe locks of the sample (D14). The first `CategoryEnforcer` tick of a day restores the rows of that day and deletes the rows of the older days. A failed write keeps the path in memory only; a failed read tries again at the next tick. The cap of 60,000 paths and the full-set lock stay. The other fix idea of #133 (each running process of the category is a candidate after a start) breaks the scenario of the tray helper, so it is not used. Decided by the orchestrator under the user's delegation, 2026-12-02.
- **The widget time.** `AgentStatus.categoryBreaks` has `endsLocal` ("HH:mm" in the Control Time Zone) next to `endsUtc`, so the time zone of the session of the child does not change the line. The line text is in `AgentTexts` (`category_break_line`), not in `SessionTexts`.
- **`categoryBreakRules` is not written when it is null**, so a revision or a Pairing request without rules has the same bytes as before.
- **`policy_requires` is not in `PolicySettings.AllowedKeys`.** `PolicySettings.RequiresKey` is checked in `PolicyRevisionCheck` only. So the server settings table, the server settings route and the apply of the PC refuse or skip it without a special case. `PolicyFeatures.WithGuard` adds or removes the key; the server builds each revision through it.
- **`PolicyFeatures.Known` stays empty until the PC applies and enforces the rules** (the Service PR). Until then a revision with the guard key is refused also by a PC of this build.
- **The end reason of a Category Break.** The event text "schedule end" or "elapsed" compares the stored end with the start plus the M of the current rule. If the parent changed M during the break, the text can be wrong; the end time itself is right.
- **The Category Break enforcer finds a rule change by itself.** `CategoryBreakEnforcer` keeps the rule of each user and category from its last step. A stored rule that differs (a Policy Revision, the Admin app at a Pairing) runs the change step of the planner first. So the apply of a revision needs no extra call, and a rule that went away ends its Category Break with "rule off".
- **No Category Usage during a Category Break.** The probe host adds no Category Usage and no Category Play Time for a category in a running Category Break, also for a process that is not suspended yet (the 10 seconds of the Pending Suspension).
- **A locked session blocks the start.** `CategoryBreakTick.SessionBlocked` is true while a session Break runs or no session of the user is unlocked. A Category Break that is due then starts at the first tick with an unlocked session, unless a Category Rest came first.
- **The messages go to the unlocked sessions of the user.** The end message after a suspension too; a locked session gets none.
- **The bot decision of a Category Break button is pure.** `CategoryBreakButton.Handle` (Domain) decides the chat check, the parse and the end, so the tests of task 4.6 run without the Bot API. The bot of the PC only sends the answers.
- **The notice in Server Mode needs a server contact.** The PC reads the features of the server from its last answer (`ServerContact`). Right after a service start, before the first answer, it sends no Category Break notice.
- **The Admin app shows the feature warnings above the server status**: a revision refused with `UnknownFeature`, and a server without `category_breaks` while this PC has a Category Break Rule that is on.
- **The server rebuilds `telegram_tickets` too** (schema step 3) for the ticket kind `category_break`, and keeps its AUTOINCREMENT counter, so an old button never reaches a new ticket. Its `ref_id` is "category|start|end"; a tap after the end answers that the break is over and sends nothing.
- **The device list** has `policyFeatures` and `categoryBreaksWarning` (a device without `category_breaks` that has a rule that is on). The web admin shows the warning next to the device.
- **The server end route answers 409 for a device without the feature**, as the PUT of a rule that is on; the PC route answers 409 when no Category Break runs.
- **The web admin** shows the Category Break section inside the card "Pausen" (`CategoryBreaksSection.tsx`). On the server it shows an end button for each rule that is on (the server has no live state), and the result comes as a Server Command.
