# Proposal

## Why

A grant of Bonus Minutes for today moves today's Schedule Window end to the Fitting End (change `bonus-moves-today-end`). The Fitting End counts all the remaining Allowance Time after the grant. If the child did not use the time of the day, a small grant moves the end by hours.

Example: it is 19:30, today's end is 20:00, 120 minutes of Allowance Time are left, and the parent gives +30. The Fitting End is 19:30 + 150 = 22:00. The parent wanted 30 minutes more, and expected the end 20:30.

The user decided on 2026-12-18: a grant moves the end only by the added time, not by all the remaining Allowance Time.

## What Changes

- **The Fitting End has a second bound.** The Fitting End of a grant of N minutes is the earlier of two ends:
  - the end of the time (as today): the later of now and today's start, plus the remaining Allowance Time with the N minutes, plus the Break padding of that time;
  - the end of the grant (new): the later of now and today's end, plus N, plus the Break padding of N.
  The result is rounded up to 5 minutes, at most 23:59, and moves the end only if it is later than today's end (as today).
- **The Break padding stays.** The Break padding is the Breaks of the Break Plan of the time and one more Break (design D9 of `bonus-moves-today-end`). "Only by the added time" means N usable minutes. Without the padding a Break takes granted minutes.
- **A grant without a daily allowance moves the end.** Today, without a daily allowance below 1440 minutes, there is no Fitting End, so a grant moves no end. Now the end of the grant applies alone: the end moves by N and the padding.
- The PC (Local Mode) and the Policy Server use the same rule. The end on a Grace Request button, the web admin button and the result of each grant path follow it.
- Decided by the orchestrator under the user's delegation, 2026-12-18: the second bound with the padding, the case without a daily allowance, and the late tap after today's end. See design.md.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `today-overrides`: the requirements "The Fitting End of an approval" and "The inputs of the Fitting End" get the end of the grant, the minutes of the grant as an input, and the case without a daily allowance.

## Impact

- Domain: `TodayEnd.FittingEnd` takes the remaining Allowance Time before the grant and the minutes of the grant.
- PC: `TodayCommands.FitEnd`. Server: `ServerToday.FitEnd`. The Telegram cards, the web admin and the menus use these.
- Tests: `TodayEndTests`, `TodayServerTests`, `TelegramMenuTests`, `TodayChecks` (VM).

## Out of scope

- A change of the Bedtime Extension, of Breaks Off Today or of the Grace Request card text.
- A change of how the service locks the session at the end. The change moves only the end. It does not lock a session, suspend a process or close a program.
- A new setting or a new Policy Feature. An older PC applies the schedule exception of the server as each other exception.
