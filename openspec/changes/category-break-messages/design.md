# Design

## Context

See proposal.md for the four defects of issue #136 and the spec deltas for the required behaviour.

The current code has these properties:

- `CategoryBreakEnforcer.RunActions` sends the warning, the start and the end only to `UnlockedSessions(user)`: the sessions of the user in `SessionTracker.ActiveSessions` with `IsLocked == false`.
- `CategoryBreakEnforcer.SendRunningMessage(sessionId, userId, category)` sends the message during the break to the session of the process. `CategoryEnforcer` calls it at each start of a Pending Suspension of a process that is not recorded, with the reason `CategoryBreak`. It does not check the lock. During the fallback lock the suspension fails each time, so the process never gets a record, and each new Pending Suspension (about one time in 10 seconds) calls it. The 60-second slot of `TryTakeRunningMessage` lets one message through each minute.
- All messages use `WTSSendMessageW` with `bWait = false` and a timeout of 30 seconds (`NotificationManager.SendMessage`). The 8.6 run shows that Windows keeps a message of a locked session and shows it after the unlock, and that the timeout does not end it while the session is locked. There is no call that closes a sent message.
- `CategoryEnforcer.CheckResumeLocks` has the verdict of each exe (`ExeVerdict`: `IsExhausted`, `IsBlocked`, `IsInBreak`). It sends the parent alert at the start of a Resume Lock with a fixed text. `LockForResumeLock` runs after the tick, outside the gate, and `SendResumeLockMessage` sends `resume_lock_body`.
- `CategoryBreakState.SuspendedAny` is stored. `CategoryBreakPlanner.ServiceStart` keeps it. `CategoryEnforcer.ResumeAll` (service stop) resumes each recorded process and deletes its record. `CategoryEnforcer.Suspend` calls `CategoryBreaks.MarkSuspended` after a suspension with the reason `CategoryBreak`. `MarkSuspended` does not wait for the start step of the enforcer.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-03.

## Decisions

### D1. No message to a locked session, and no message later

`SendRunningMessage` checks the session in `SessionTracker.ActiveSessions` before it takes the 60-second slot. A session that is locked or not tracked gets no message, and the slot stays free. So a locked minute does not use the slot, and the first Pending Suspension after the unlock can send one current message with the current remaining minutes, if the break still runs.

The service does not keep a message to send later. A message for a locked session is old when the session unlocks: the break can be over, or the remaining minutes are different.

Rejected:

- Keep the last message and send it at the unlock. The next Pending Suspension after the unlock sends a current message anyway (except in the fallback case, D2), and a kept message needs its own state and its own clean-up.
- A message with `bWait = true` on a thread. It tells when the message closes, but it cannot close it at a lock.

### D2. No message during the break while its fallback lock runs

In the fallback case, each unlock gives a new Pending Suspension and so a new message. The fallback locks the session again 10 seconds later, before the timeout of 30 seconds. Windows then keeps that message and shows it after the next unlock, also after the end of the break. So D1 alone still gives one old message per unlock.

`CategoryEnforcer.Fallback` calls the new `CategoryBreakEnforcer.MarkFallbackLock(userId, category)` when the action has the reason `CategoryBreak` and the session is locked (by this fallback or before). The enforcer stores the start of the running Category Break of that user and category in a dictionary in memory. `SendRunningMessage` sends nothing while the stored start equals the start of the running break. A new Category Break has a new start, so the mark does not apply to it. A service restart clears the mark; the first fallback after the start sets it again.

The child still sees the fallback lock, the lock screen and, after the unlock, the lock again within about 10 seconds, as before. The parent alert is not changed.

### D3. The message that went out before the first lock

The start message goes out at the start of the break, while the session is unlocked. The fallback locks the session about 10 seconds later. Windows keeps that start message and shows it after the unlock. This change cannot take it back (no call for it). The start message names the end time of the break, so it is correct while the break runs; after the end it is old. A follow-up issue covers a fix through the Session Agent (it can close its own window at a lock). The VM check accepts this one message and no other.

### D4. The Resume Lock text names the end of the Category Break

New pure helper `ResumeLockTexts` in `src/ParentalControl.Domain/Categories/`:

- `ResumeLockExeReason(bool NoTimeLeftOrBlocked, AppCategory? BreakCategory, DateTime? BreakEndsUtc)`: the reasons of one exe of the Resume Lock. `BreakCategory` is set if the exe is in a running Category Break.
- `BreakEnd(IEnumerable<ResumeLockExeReason>)` returns `ResumeLockBreakEnd(AppCategory Category, DateTime EndsUtc)` or null. It ignores an exe without a reason. If an exe has no time left or is a Blocked Program, it returns null. If no exe has a reason, it returns null. Else it returns the latest end and its category.
- `ChildBody(string? preset, ResumeLockBreakEnd? end, TimeZoneInfo zone)`: `resume_lock_body`, or the new key `resume_lock_break_body` with `{name}` and `{break_end}`.
- `ParentAlert(string username, string machine, string exes, ResumeLockBreakEnd? end, TimeZoneInfo zone)`: the German alert (parent texts are German for each preset). With an end: "… Die Sitzung bleibt bis zum Ende der Pause für Spiele um 14:05 Uhr gesperrt. Bonusminuten beenden die Sperre früher." Without: the text of today.

`CheckResumeLocks` computes the reasons for each locked user with the same verdict and the same protected-program check as the `Release` call, and the break ends from `CategoryBreaks.RunningBreaks(userId)`. It stores the result per user in a `ConcurrentDictionary<int, ResumeLockBreakEnd?>`, because `SendResumeLockMessage` runs outside the gate. The alert at the start uses the same result. The tick computes the text again at each tick, so a Category Limit that ends during the break changes the next message (spec scenario "Limit ends during the Category Break").

The new session text:

- de: "Du hast pausierte Programme immer wieder fortgesetzt. Darum bleibt der Computer bis zum Ende der Pause für {name} um {break_end} Uhr gesperrt."
- en: "You resumed paused programs again and again. So the computer stays locked until the break for {name} ends at {break_end}."

Rejected: the break text if one of the exes is in a break. Then a game over its limit and a second game in a break would tell the child that the lock ends at the end of the break, but the lock stays.

### D5. The end message after a service start

`CategoryBreakPlanner.ServiceStart` gets the new argument `bool hasSuspensionRecord`. Before `Settle`, it sets `SuspendedAny = state.SuspendedAny && hasSuspensionRecord`. So:

- A normal stop resumed each process and deleted its record: the flag is false. A new suspension after the start sets it again through `MarkSuspended` (with #139 the game is a suspend candidate again if it was in front today).
- A crash left the record, and the process is still suspended: the flag stays true, and the end resumes the process and sends the message.
- A break whose end passed while the service did not run: the same rule applies to its end message at the start.

`CategoryBreakEnforcer.EnsureStarted` reads `SuspensionRepository.GetAll()` one time and passes true for a user and category with a record of the reason `CategoryBreak`. `MarkSuspended` calls `EnsureStarted` first, so a suspension in the first category tick is not reset by a later start step.

### D6. The end button in the web admin

New i18n key `categoryBreakEnd: (category) => \`Pause für ${category} beenden\``. `CategoryBreaksSection` uses it for the visible text. `BreaksCard` keeps `breakEnd` ("Pause beenden"). The accessible names do not change. "Pause für {name}" fits each German category name ("Spiele", "Videos", "Soziale Medien", "Lernen", "Kreativ", "Sonstiges"); "Sonstiges-Pause" would not.

## WinAPI, tables and columns

- No new WinAPI call. The message path keeps `WTSSendMessageW`.
- No new table or column. `SuspensionRepository.GetAll()` reads the existing table `suspended_processes`.

## Risks

- The lock state of `SessionTracker` comes from the session events of Windows. A message right at an unlock can see the old state. Then the first Pending Suspension after the unlock sends the message 10 seconds later. That is acceptable.
- D2 also stops the message for a process of the same category in another unlocked session of the same user while the fallback runs. A child has one session in practice.
