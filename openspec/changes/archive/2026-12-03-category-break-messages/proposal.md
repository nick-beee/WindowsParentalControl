# Proposal

## Why

The checks of `category-breaks` on VM 102 and VM 103 (2026-12-02 and 2026-12-03) found four defects in the messages and texts of a Category Break (issue #136):

1. The message during a Category Break goes to a locked session. During the fallback lock of 8.6, the service sent it one time per minute. Windows keeps each session message of a locked session and shows it after the unlock. So after the unlock, after the end of the break, the child saw the start message and two running messages with an old end time (record `docs/test-runs/2026-12-03-vm102-gate-9.2-category-breaks-69.md`). The design of `category-breaks` says that the messages go to the unlocked sessions of the user only, but the spec does not say it.
2. During a Category Break, the Resume Lock message and the parent alert say that the session stays locked for the rest of the day and that Bonus Minutes end the lock. But a Resume Lock of a Category Break ends at the end of the break (requirement "End of a Resume Lock" of `category-limits`).
3. After a service restart during a Category Break, the end message goes out because the stored state says that the break suspended a process. The stop of the service resumed that process, and the service did not suspend a process after the start. PR #139 (#133) suspends a game again after the start if it was in front today, but it does not change the stored flag.
4. The device page of the server web admin has two buttons "▶️ Pause beenden": one for the session Break and one for a Category Break.

## What Changes

- The service sends each session message of a Category Break only to an unlocked session of the user. It does not keep a message for a locked session and does not send it later (fix of point 1).
- While the fallback lock of a Category Break runs for a user and a category, the service sends no message during the break for that category until the break ends. Else, after each unlock the next Pending Suspension sends a message, the fallback locks again 10 seconds later, and that message shows again after the next unlock.
- If each exe of a Resume Lock that still has a reason has only a Category Break as its reason, the message to the child and the parent alert say that the session stays locked until the end of that Category Break, with the category and the end time. Else they keep the text "for the rest of the day". The alert still says that Bonus Minutes end the lock. New session text `resume_lock_break_body` in "de" and "en".
- At the service start, a running Category Break counts as "suspended a process" only if a suspension record of that break is still there. A normal stop resumes each process and deletes its record; a crash leaves the record and the suspended process. A new suspension after the start sets the flag again.
- The web admin names the end button of a Category Break "Pause für {Kategorie} beenden" (for example "Pause für Spiele beenden"). The end button of the session Break stays "Pause beenden".
- Decided by the orchestrator under the user's delegation, 2026-12-03: no message to a locked session and no message sent later; no message during the break while its fallback lock runs; the break text of the Resume Lock only if a Category Break is the only reason. See design.md.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `category-breaks`: new requirement "Category Break messages go to unlocked sessions only"; the requirement "Message at the end of a Category Break" gets the rule for a service restart.
- `category-limits`: new requirement "The Resume Lock texts name the end of a Category Break" (beside "Messages, event and alert of a Resume Lock", which does not change). It was a MODIFIED delta first; the archive split it out, because `openspec validate --strict` refuses a requirement text over 500 characters.

## Out of scope

- A message that the service sent to an unlocked session before a lock. Windows keeps it on the desktop of the session and shows it after the unlock, also if the break ended. There is no call that takes back a session message (`WTSSendMessageW`). In the fallback case this is the start message, 10 seconds before the lock. Issue #152 covers it (for example, the Session Agent shows the messages of a Category Break and closes them at a lock).
- The other session messages of the service. The session Break, the limits and the Resume Lock already send only to unlocked sessions and wait for the message before the lock. The messages after a parent action (Bonus Minutes, a parent message, a declined request) go to the session also while it is locked; the child sees them after the unlock, and they stay true. No change.
- The parent alert of the fallback lock, its daily limit and #147 (a second Resume Lock alert after a restart).
- The Telegram texts of a Category Break.
- Each lock, suspension, close or block rule. The change does not lock a session, suspend a process or close a program in a new case.
- A release.

## Impact

- `src/ParentalControl.Service/CategoryBreakEnforcer.cs`: the lock check of the running message, the stop of the running message during a fallback lock, the start step with the suspension records.
- `src/ParentalControl.Service/CategoryEnforcer.cs`: the fallback marks the stop of the running message; the Resume Lock text and alert from the new Domain helper.
- `src/ParentalControl.Domain/Breaks/CategoryBreakPlanner.cs`: `ServiceStart` takes "a suspension record of the break exists".
- `src/ParentalControl.Domain/Categories/ResumeLockTexts.cs` (new, pure) and `src/ParentalControl.Domain/Messages/SessionTexts.cs` (key `resume_lock_break_body`), with xUnit tests.
- `web/admin/src/i18n/de.ts` and `web/admin/src/views/CategoryBreaksSection.tsx`, with a Vitest test.
- No new table or column. No change of the Agent Channel, the Policy Server or the Admin app.
