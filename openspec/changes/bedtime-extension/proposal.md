# Proposal

## Why

A real case on 2026-12-08: at about 19:25 the child asked for 30 more minutes. The parent approved it in Telegram (a Bonus Grant through the bot of the Policy Server). The Schedule Window of the day ended at 20:00, so the PC locked the session at 20:00 and the child could not use the bonus. The parent had to add a schedule exception for the day by hand through the server API.

The parent needs two simple tools for the evening:

1. An approval of more time that also moves today's end, in one tap, when the granted time does not fit before the end.
2. A command "Schlafenszeit heute" that moves only today's end (+30 min, +60 min, or no end today), and a command "Pausen heute aus" that turns the Breaks off for today only (user request of 2026-12-08, added to this change).

## What Changes

- **Approval with a later end.** When the parent answers a Grace Request for minutes of today and the granted time does not fit before today's Schedule Window end, the answer gets an extra choice "+N Min. und bis HH:MM Uhr". One tap gives the Bonus Minutes and moves today's end to HH:MM. The Fitting End is now + the remaining Allowance Time with the bonus + the Breaks of the Break Plan in that time, rounded up to 5 minutes, at most 23:59. The plain approval stays (bonus only). The card says in one line that the time ends earlier without the extension. This applies to the Telegram bot of the Policy Server, the Telegram bot of the PC in Local Mode and the web admin of the PC.
- **Schlafenszeit heute (Bedtime Extension).** A parent command for one Restricted User: move today's Schedule Window end by +30 or +60 minutes, or to 23:59 ("Kein Ende heute"). It is a schedule exception for today. If today has an exception, only its end changes. Else the new exception copies today's minutes and start from the day schedule or the base limit. It never changes the minutes or another day.
- **Pausen heute aus (Breaks Off Today).** A parent command for one Restricted User: the Break Rule and the Category Break Rules do not apply today. A running Break or Category Break ends at once (the suspended programs resume, nothing closes). The parent can turn the Breaks on again for today. On the next day of the Control Time Zone the rules apply again with no parent action. The state is stored, so a service restart keeps it.
- **Places.** The web admin of the PC and of the Policy Server: on the child tile of the overview and on the page "Zeiten". Telegram: a new command `/heute` in the bot of the Policy Server (with the PC choice, as `/status`) and in the bot of the PC in Local Mode. The commands act at once; they are not draft fields of a save bar.
- **Server Mode.** Both commands change the policy and make a Policy Revision, as each other policy edit. The day off is a new optional field `breaksOffDate` of a user in the Policy Revision, with the new Policy Feature `breaks_off_today`. The server refuses "Pausen heute aus" for a PC without the feature.
- **Child messages (German, and English for the preset "en").** The child gets a message when today's end moves later ("Heute darfst du länger: bis 20:30 Uhr.") and when the Breaks go off or on for today. An approval with a later end gives one message with both values.
- **Finding of 2026-12-08.** The server showed the Break Plan `{blocks 5, blockMinutes 36, playMinutes 180}` for a child with 120 minutes, a Bonus Grant of 30 minutes and 80 used minutes. The change checks it on a local server container and fixes a defect in this change or records the cause.
- Decided by the orchestrator under the user's delegation, 2026-12-08: the Fitting End rule with the Breaks and the 5-minute rounding, one extra button for the requested minutes only, the card line, the Policy Revision for the day off (not a Server Command), the Policy Feature without a guard key, the undo of the day off, the Telegram command `/heute`, no "Pausen heute aus" choice on the approval card, and the PC-side detection of a later end for the child message. See design.md.

## Capabilities

### New Capabilities

- `today-overrides`: the parent commands for today only (Bedtime Extension, Breaks Off Today), the approval with a later end, the Fitting End, the child messages, the admin API and the admin UI on the PC, and `/heute` of the PC bot.

### Modified Capabilities

- `usage-breaks`: the Break Rule does not apply on a day with Breaks Off Today.
- `category-breaks`: the Category Break Rules do not apply on a day with Breaks Off Today.
- `server-telegram`: the extra choice on the Grace Request card and the command `/heute` of the server bot.
- `server-mode`: the field `breaksOffDate` in a Policy Revision, the feature `breaks_off_today`, the child message after a revision with a later end.
- `policy-server`: the admin routes for today on the server, the field in the revision, no day off for a PC without the feature.

## Out of scope

- An earlier end for today, or an undo of a Bedtime Extension in one tap. The parent can still delete or edit the exception on the page "Zeiten".
- A change of the start of the Schedule Window, of the daily minutes or of another day.
- A Schedule Window over midnight. The latest end stays 23:59.
- An approval of Grace Requests in the web admin of the Policy Server. It has no request list today; Telegram is the answer path of Server Mode.
- A "Pausen heute aus" choice on the Grace Request card (design D9).
- A change of the child request page, of the Request Window or of the request for a schedule change. That request path stays as it is.
- The Admin app (WPF). It shows the exception as before and has no new command.
- Each lock, suspension, close or block rule. A Bedtime Extension and Breaks Off Today only relax limits; a Break that ends leaves the session locked until the child unlocks it, and a Category Break that ends resumes its programs.
- A release, a tag or a version change.

## Impact

- `src/ParentalControl.Domain`: new pure `Schedule/TodayEnd` (Fitting End, Bedtime Extension end, rounding) and `Schedule/TodayEndNotice`; `PolicyUser.BreaksOffDate`, validator, comparer, `PolicyFeatures.BreaksOffToday`; new texts in `SessionTexts` and `ParentTelegramTexts`. xUnit tests.
- `src/ParentalControl.Core`: new table `today_overrides`; `TodayOverrideRepository`; `TodayCommands` (shared by the web admin and the PC bot); `PolicyContentReader` and `PolicyRevisionStore` for the new field; the PC bot (`/heute`, the extra approval button).
- `src/ParentalControl.Service`: `BreakEnforcer` and `CategoryBreakEnforcer` read the effective rule; a notice service for the later end and the day off; the routes `/api/admin/today`; the approval with an end in `resolve-request`; the decision path of Server Mode.
- `src/ParentalControl.Server`: new column `policy_users.breaks_off_date`; `RevisionBuilder`, `PairingService`; the routes `/api/admin/devices/{id}/today`; `GraceAnswers` (extra option); `TelegramViews` (`/heute`).
- `web/admin`: a "Heute" block on the child tile and on the page "Zeiten" on both hosts; the extra button in the request list of the PC; texts in `i18n/de.ts`; Vitest tests.
- `GLOSSARY.md`: new terms Bedtime Extension, Breaks Off Today, Fitting End.
- No new WinAPI call. No change of the Agent Channel, the Server Commands or the Request Decision format.
