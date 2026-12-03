# Proposal

## Why

The roadmap (stage 2) asks for "N minutes → break of M minutes" per kind of program: after 45 minutes of games, games stop for 15 minutes, but homework and music continue. The session Break of `usage-breaks` locks the whole session, so today the parent cannot give a games break without a stop of the homework too. Time Boss closes the programs for a break; this product must pause them and keep them open (the hard rule).

## What Changes

- New Category Break Rule per Restricted User and App Category (not System): on or off, N minutes of play (10 to 240), M minutes of break (5 to 120). Off by default for each category, also after an update.
- New Category Play Time: the minutes of Category Usage of one category since the last Category Rest or Category Break. It uses the same Session Probe samples as the Category Usage (counted, foreground time), never running time and never data of the Session Agent. A Category Rest is M minutes without Category Usage of that category, for any reason (another program, a lock, a sign-out, the PC off). There is no reset at midnight and no idle detection.
- New Category Break: when the Category Play Time reaches N, the service sends a message, then suspends (`NtSuspendProcess`) the processes of the exes of that category that were a Foreground Window today, with the existing Pending Suspension, mute, Session End Hold and Session End Guard. It resumes them at the end of the break if no limit or block keeps them suspended. It never closes or kills a program. The session stays unlocked; the other categories keep working.
- Warnings 5 and 1 minutes before a Category Break. A Category Break ends at the latest at the Schedule Window end.
- Order: the Allowance Time, the Schedule Window and the session Break come first. A Category Limit or an App Limit that ends at or before the Category Break start comes first too. Bonus Minutes and approved Grace Requests do not end or move a Category Break.
- A Child Resume of a process that a Category Break suspended counts toward the Resume Lock. A Resume Lock also ends when the Category Breaks of the counted exes end. If a process cannot be suspended (for example anti-cheat), the existing fallback lock applies, with the Lock Deferral.
- The parent ends a running Category Break in the web admin, in Telegram (`/break` and an optional notice at the start, switched by the existing `telegram_notify_break`), and from the Policy Server with the new Server Command `end_category_break`.
- The Session Agent widget and the tray tooltip show a running Category Break. The child texts are fixed German and English session texts of the Language Preset.
- Web admin: the card "Pausen" gets the Category Break Rules of each user, with the state and an end button. New admin routes below `/api/admin/category-breaks`, the same on the PC and on the Policy Server.
- Policy Server: the Policy Revision carries the Category Break Rules of each user. A PC reports its policy features in each signed poll, and the server refuses a Category Break Rule for a PC that does not know it. A revision with a Category Break Rule that is on also carries the guard key `policy_requires`, so that an older PC refuses the whole revision and keeps its last policy (fail closed) instead of a silent drop of the new field. ADR 0017 records this rule for later changes.

Out of scope:
- A break rule per App Rule (per game). The rule is per App Category only.
- A break for System. System is never counted and never suspended.
- Idle detection. The service has no trusted input signal; idle time in front of a game counts as play, as it counts for the Category Limit.
- A Grace Request of the child to end a Category Break.
- Editable child texts for the Category Break. A new `msg_*` key would go into the global settings of the Policy Server and make each older PC refuse each revision (design D10). A later change can add them after each PC reports its features.
- A Telegram setting of its own for Category Break notices. A new settings key has the same problem.
- The live Category Play Time on the Policy Server. The server card shows the rule only, as the Break card does.
- A change of the session Break (`usage-breaks`).

## Capabilities

### New Capabilities
- `category-breaks`: the Category Break Rule, the count of the Category Play Time, the Category Rest, the start, the warnings, the suspension and the end of a Category Break, the order with the other limits, the parent end, the child texts, the widget, the Telegram notice, the admin routes and the card.

### Modified Capabilities
- `category-limits`: a Category Break is a third reason for a suspension. The Child Resume, its count between two checks, the end of a Resume Lock and the restart recovery of the suspension records take the Category Break into account.
- `server-mode`: the sync writes the Category Break Rules; the PC refuses a revision that needs a feature that it does not know; the PC reports its policy features; the new Server Command `end_category_break`; the PC keeps its rules with an older server.
- `policy-server`: the revision carries the Category Break Rules and the guard key; the server stores the features of each device and refuses a Category Break Rule for a device without the feature; the server reports the feature `category_breaks`; the web admin sends `end_category_break`.

## Impact

- Domain (`src/ParentalControl.Domain`): new `Breaks/CategoryBreakRule`, `CategoryBreakState`, `CategoryBreakPlanner`, texts; `SuspensionReason.CategoryBreak` and `ExeVerdict.IsInBreak`; `ResumeLocks`; `PolicyRevisionDocument` (`categoryBreakRules`), `PolicySettings` (`policy_requires`), `PolicyFeatures`, `PolicyContentValidator`, `ServerCommand` (`end_category_break`), `AgentStatus` (`categoryBreaks`).
- Core: new tables `category_break_rules` and `category_break_state`, `CategoryBreakRepository`, new `EventType` values.
- Service: new `CategoryBreakEnforcer`; hooks in `SessionProbeHost` (the one call of `UsageLedger.AddCategory`), `CategoryEnforcer`, `UsageMonitorWorker`, the Telegram bot (`/break`, the notice), the Server Command runner, the poll query, the Parent Alert of Server Mode.
- Agent: one line in the widget and the tray tooltip.
- Server: column `devices.policy_features`, table `category_break_rules` (one new schema step), the revision builder, the admin routes, the Parent Alert kind `category_break_started` and its button.
- Web admin: `BreaksCard.tsx`, the typed client, `de.ts`.
- No new WinAPI call. The suspension uses the existing `NtSuspendProcess` and `NtResumeProcess` path.
- Release notes: Category Breaks are off after the update. Update the Policy Server before the PCs; a PC with a Category Break Rule needs this version.
