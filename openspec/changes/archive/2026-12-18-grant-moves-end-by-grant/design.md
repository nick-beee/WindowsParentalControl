# Design

## Context

See proposal.md for the decision of the user and the spec delta for the required behaviour.

The current code (change `bonus-moves-today-end`) has these properties:

- `TodayEnd.FittingEnd(now, start, end, remainingAfterGrant, effectiveRule)` (Domain) gives the later of now and today's start, plus `remainingAfterGrant`, plus the Breaks of the Break Plan of that time and one more Break, rounded up to 5 minutes, at most 23:59. It gives null if the time fits before today's end, if `remainingAfterGrant` is null or 0 or less, or if today's end is 23:59.
- PC: `TodayCommands.FitEnd(userId, date, minutes)` reads the stored Bonus Minutes and the used Allowance Time and adds `minutes`. It gives null if `BreakPacing.AllowanceCap` is null (no daily allowance below 1440 minutes).
- Server: `ServerToday.FitEnd(db, deviceId, user, today, now, minutes)` does the same with today's Bonus Grants and the last usage day of the PC.
- Each grant path, each button preview and the web admin request list call one of these two `FitEnd` methods.

So the end moves to the end of all the remaining Allowance Time. With unused time of the day, a grant of +30 at 19:30 moves an end of 20:00 to 22:00 if 120 minutes are left.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-18.

## Decisions

### D1. The Fitting End is the earlier of two ends

For a grant of N minutes:

- A, the end of the time (unchanged): the later of now and today's start, plus R + N, plus the Break padding of R + N. R is the remaining Allowance Time before the grant (0 or more).
- B, the end of the grant (new): the later of now and today's end, plus N, plus the Break padding of N.

The Fitting End is min(A, B), rounded up to 5 minutes, at most 23:59. The service moves the end only if the Fitting End is later than today's end (unchanged).

The Break padding of T minutes is `((BreakPacing.Plan(rule.UseMinutes, rule.BreakMinutes, T, null)?.Breaks ?? 0) + 1) × rule.BreakMinutes` if the effective Break Rule is on, else 0. This is the padding of `bonus-moves-today-end` D9.

Why min(A, B):

- B gives the decision of the user: the end moves by the granted time only.
- A keeps the old result if the time of the child ends before B. Example: 19:25, end 20:00, 20 minutes left, +30. A is 20:15 and B is 20:30. The child can use only 50 minutes, so 20:15 is enough. The end must not move by more than the child can use.
- "The later of now and today's end" in B covers a grant after the end: the child is locked, so the N minutes count from now (D2 of `bonus-moves-today-end`).

Hand checks (Break Rule off unless stated):

| Now | End | Left before | Grant | Rule | A | B | Fitting End |
|---|---|---|---|---|---|---|---|
| 19:30 | 20:00 | 120 | 30 | off | 22:00 | 20:30 | 20:30 (before: 22:00) |
| 20:10 | 20:00 | 120 | 30 | off | 22:40 | 20:40 | 20:40 |
| 19:25 | 20:00 | 20 | 30 | off | 20:15 | 20:30 | 20:15 |
| 18:00 | 19:00 | 0 | 60 | 45/10 | 19:20 | 20:20 | 19:20 |
| 10:14 | 10:20 | 1 | 15 | 45/10 | 10:40 | 10:45 | 10:40 |
| 19:30 | 20:00 | 30 | 30 | off | 20:30 | 20:30 | 20:30 |
| 19:45 | 20:00 | 0 | 30 | off | 20:15 | 20:30 | 20:15 |
| 19:30 | 20:00 | 90 | 30 | 45/10 | 22:00 | 20:40 | 20:40 (before: 22:00) |

### D2. The Break padding stays in the end of the grant

"Only by the added time" means: the child can use the N granted minutes after today's end. D9 of `bonus-moves-today-end` showed on VM 102 that without the padding a Break comes inside the moved time and takes granted minutes. So B adds the Breaks of the plan of N and one more Break for the running cycle.

With the Break Rule 45/10 on, +30 at 19:30 with an end of 20:00 gives 20:40: 30 minutes and room for one Break. The answer names the end, so the parent sees it.

Rejected: B without padding (20:30 in that example). A Break from 20:05 to 20:15 then leaves the child 20 of the 30 minutes.

### D3. A grant without a daily allowance moves the end by the grant

Without a daily allowance below 1440 minutes, R is null, and the Fitting End is B alone. Before this change there was no Fitting End, so a grant moved no end, and the Bonus Minutes had no effect: only the Schedule Window limits such a day.

`TodayEnd.FittingEnd` takes `remainingBeforeGrant` as `int?` (null = no daily allowance) and the minutes of the grant as a separate `int grantMinutes`. The old argument `remainingAfterGrant` goes away; no argument keeps its name with a new meaning. A grant of 0 minutes or less gives null.

`TodayCommands.FitEnd` and `ServerToday.FitEnd` no longer return null for a null `BreakPacing.AllowanceCap`. They give R = null and still return null for another day, for no schedule, and for 0 minutes or less.

### D4. One rule for both hosts

The PC and the Policy Server call the same `TodayEnd.FittingEnd`, as in `bonus-moves-today-end` D9. The button previews (PC bot, server bot, PC web admin) and the tap use it. The Server Mode guard of `TodayCommands.GrantToday` stays: in Server Mode the PC moves no local end.

No Policy Feature and no new decision kind: the server sends the moved end as the existing schedule exception of today.

### D5. This supersedes a risk note of `bonus-moves-today-end`

The design of `bonus-moves-today-end` (archive 2026-12-10, "Risks and trade-offs") says: "A grant can move the end by more than its minutes. … This is the rule the parent asked for." On 2026-12-18 the user decided the opposite: a grant moves the end only by the added time, not by all the remaining Allowance Time. D1 to D3 replace that note. The rest of that design (the order of the Fitting End before the bonus, the computation at the tap, the card, the messages) stays.

## WinAPI

No new WinAPI call. The change is pure arithmetic in `ParentalControl.Domain`. The PC and the server only pass values to it.

## New tables and columns

None.

## Risks and trade-offs

- With the Break Rule on, the end can move by more than N: by the Breaks of N and one more Break (D2). The answer names the end.
- A grant in the morning before today's start: B counts from today's end and A from the start. The smaller of the two applies, so the end moves only if the time does not fit.
- A grant on a day without a daily allowance now writes a schedule exception of today (D3). It keeps the minutes and the start of today's limit, as each other moved end.

## Migration

None. No data moves. An existing exception of today stays.
