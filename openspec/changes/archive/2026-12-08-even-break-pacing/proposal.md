# Proposal

## Why

The parent asked on 2026-12-08: "breaks should be evenly paced, so that it's not like 15 minutes of play are left after 2 pauses".

Today a Break starts after each N minutes of Continuous Use. With an Allowance Time of 120 minutes and the Break Rule 45/10, the child gets 45 minutes, a Break, 45 minutes, a Break, and then only 30 minutes. The last block is short, and the child gets a full Break for it. The parent wants blocks of the same length: 120 minutes become 3 blocks of 40 minutes with 2 Breaks, and 180 minutes become 4 blocks of 45 minutes with 3 Breaks.

## What Changes

- N of a Break Rule becomes the maximum length of a block. The service divides the remaining Allowance Time of the day into the smallest number of blocks of at most N minutes, all of the same length (at most 1 minute of difference). A Break comes between two blocks. The last block ends with the Allowance Time, so no Break comes after it (this rule exists already).
- The Allowance Time of the plan is the daily allowance of today (from the weekday schedule or a schedule exception), plus the Bonus Minutes of today (the local ones, the Bonus Grants and the minutes of approved Grace Requests), minus the used minutes. Without a daily allowance, or with a daily allowance of 1440 minutes, there is no plan: a Break comes after each N minutes, as today.
- If the Schedule Window of today ends before the plan can end, the plan uses the time to the Schedule Window end, minus the Breaks in it. A Break uses no Allowance Time, but it uses time of the Schedule Window.
- The plan of a block stays fixed. The service computes it again only when the allowance of the day, the Bonus Minutes or the Schedule Window end changes, or when the Break Rule changes. A new plan never moves a Break for which a warning went out, and it never puts the next Break less than 5 minutes ahead.
- No Break starts when the Allowance Time or the Schedule Window ends 5 minutes or less after the Break point. Then the child uses the rest of the day without a Break.
- The 5-minute and the 1-minute warnings stay. They count to the Break point of the plan.
- A Category Break Rule of a category with a Category Limit today uses the same rule against the remaining Category Limit. A category without a limit keeps a Category Break after each N minutes.
- The web admin of the PC and of the Policy Server shows the plan of today for each Restricted User and for each category with a limit, for example "Heute: 3 × 40 Min., 2 Pausen".
- No new policy field, no new Policy Feature and no new child text. The existing Break Rule gets the new behaviour. A PC with an older version keeps a Break after each N minutes, which gives the same number of Breaks and no block longer than N.
- Decided by the orchestrator under the user's delegation, 2026-12-08: the details of the rule, the Schedule Window cap, the fixed plan of a block, the 5-minute margin at the end of the day, the Category Breaks, the display and the sync. See design.md.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `usage-breaks`: new requirements for the Break Plan, the Schedule Window cap, the fixed plan of a block and the end of the day. Changed requirements: warnings, start of a Break, Bonus Minutes, change of the Break Rule, the admin API and the admin page.
- `category-breaks`: new requirement for the Break Plan of a category with a Category Limit. Changed requirements: warnings, start of a Category Break, Bonus Minutes and Grace Requests, change of the rule, the admin card on the PC and on the Policy Server.

## Out of scope

- A new range of N or M. The minimum Break stays 5 minutes and the minimum N stays 10 minutes.
- A new child text or a new placeholder in the break texts. A new editable text would be a new settings key, which ADR 0017 decision 5 does not permit yet.
- A plan against the Schedule Window alone, without a daily allowance. The Schedule Window only caps a plan of the Allowance Time.
- A plan of a Category Break against the Allowance Time or the Schedule Window of the session. The session limits still come first, as today.
- The Telegram texts other than the Continuous Use line of `/break`, the widget, the request page and the Admin app.
- Each lock, suspension, close or block rule. A Break still locks the session and keeps each program open; a Category Break still suspends its programs and resumes them later.
- A release or a version change.

## Impact

- `src/ParentalControl.Domain/Breaks/`: new pure `BreakPacing`; `BreakPlanner`, `BreakState`, `CategoryBreakPlanner`, `CategoryBreakState` and `BreakTelegramTexts` use the plan. xUnit tests in `tests/ParentalControl.Domain.Tests`.
- `src/ParentalControl.Core/Data/`: new columns in `break_state` and `category_break_state`; `BreakRepository` and `CategoryBreakRepository` read and write them.
- `src/ParentalControl.Service/`: `BreakEnforcer` and `CategoryBreakEnforcer` give the remaining allowance, the Schedule Window end and the basis of the plan to the planners; `WebServerHost` adds `todayPlan` to the break routes.
- `src/ParentalControl.Server/Web/AdminPolicyApi.cs`: `todayPlan` from the policy of the device and the usage of today.
- `web/admin/src/`: the plan line in `BreaksCard` and `CategoryBreaksSection`, texts in `i18n/de.ts`, Vitest tests.
- `GLOSSARY.md`: new terms Break Plan and Break Point.
- No change of the Agent Channel, the Policy Revision format, the Server Commands or the Admin app.
