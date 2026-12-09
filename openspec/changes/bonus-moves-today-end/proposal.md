# Proposal

## Why

The parent wrote on 2026-12-09: "When the child asks for more time and I give it, this added time should go beyond the allowed times."

Today (change `bedtime-extension`) a Grace Request card has plain approval buttons ("✅ +30 Min. erlauben") and one extra row "⏰ +30 Min. und bis 20:15 Uhr". Only the extra row moves today's end to the Fitting End. A parent who taps the plain button gives Bonus Minutes that the Schedule Window end cuts off: the PC locks at the old end and the child cannot use the time. A direct grant (the Parent Menu "➕ Zeit geben", the web admin of the PC or of the Policy Server) has the same problem and has no extra choice at all.

The parent wants each approval of time to be usable.

## What Changes

- **Each grant of Bonus Minutes for today moves today's end when the time does not fit.** This applies to an approved Grace Request (each minute option) and to a direct grant: the Parent Menu of the server bot and of the PC bot, the grant route of the server web admin, the grant route of the PC web admin, the grant of a Session Prompt answer in the PC bot, and the bonus buttons of the Admin app. If the Fitting End of the grant is later than today's end, the service moves today's end to the Fitting End, as a Bedtime Extension (the schedule exception of today). It never moves the end earlier. The cap stays 23:59. A day without an end (23:59) does not change. A grant for another day does not move an end.
- **The Fitting End is computed at the grant.** It uses the time and the remaining Allowance Time at the moment of the grant, not the time when the card came. So a late tap still gives usable time.
- **No extra row on the card.** The row "⏰ +N Min. und bis HH:MM Uhr" goes away. Each approval button that moves the end shows the end, for example "✅ +30 Min. (bis 20:35)". The card line changes to "⏰ Heute ist um 20:00 Uhr Schluss. Eine Zustimmung verschiebt das Ende, damit die Zeit reicht." The web admin of the PC shows the end on its approve button and has no extra button.
- **Child messages.** A path that already shows the bonus message (an approval, the grant route of the PC web admin, a Request Decision `approved_minutes` in Server Mode) shows one message with both values (`bonus_until_body`) when the end moves, else the plain bonus message. A path that shows no bonus message (the Parent Menu, the server web admin, the Admin app) shows none; the tick shows the existing message of a later end ("Heute darfst du länger: bis 20:35 Uhr.").
- **Results name the new end.** The Telegram answer, the menu result, and the answer of the grant routes name the new end when it moved. The web admin shows it and loads the block "Heute" again.
- **Older cards and PCs.** A card from before the update with the extra row still works: its tap is an approval of the requested minutes with the new rule. The PC in Server Mode needs no change: the server writes the exception into the Policy Revision and sends the existing decision `approved_minutes`. No new Request Decision kind, no new Policy Feature.
- Decided by the orchestrator under the user's delegation, 2026-12-09. See design.md.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `today-overrides`: the approval with a later end becomes the rule of each grant; the card line, the button labels, the web admin approval, the child message.
- `server-telegram`: the server card and the approval of minutes on the server.
- `telegram-menu`: the grant of the Parent Menu moves today's end and names it.
- `policy-server`: the grant route of the server web admin moves today's end in the same revision.

## Out of scope

- An approved request for a schedule change ("Nur für diesen Tag", "Für jede Woche"). It stays as it is.
- The explicit Bedtime Extension ("🌙 +30 Min.", "Schlafenszeit +30"), "Kein Ende heute" and Breaks Off Today. They stay as they are.
- An earlier end, or an undo of the moved end in one tap. The parent can still edit or delete the exception on the page "Zeiten".
- A grant for a day that is not today, for example the approval of a request of yesterday.
- A change of the daily minutes, of the start of the Schedule Window, or of another day.
- A Schedule Window over midnight. The latest end stays 23:59.
- A change of a lock, a suspension, a close or a block rule. The change only relaxes a limit.
- A new Request Decision kind, a new Policy Feature, or a change of the PC in Server Mode.
- A release, a tag or a version change.

## Impact

- `src/ParentalControl.Domain`: `TodayTelegramTexts` (button label with the end, new card line, the menu result with the end). xUnit tests.
- `src/ParentalControl.Core`: `TodayCommands.GrantToday` (the Fitting End before the bonus, the bonus, the end); the PC bot card and its `approve:` and old `apx:` taps; the Admin app grant uses it.
- `src/ParentalControl.Service`: `WebServerHost` (the grant hook of the PC bot, `/api/admin/grant`, `resolve-request`, the request items).
- `src/ParentalControl.Server`: `ServerToday.Grant`; `GraceAnswers` (cards, taps, old `x` options), `MenuAnswers`, `AdminPolicyApi.GrantAsync`. xUnit tests.
- `src/ParentalControl.Admin`: `UserDetailViewModel.GrantBonus` uses `TodayCommands.GrantToday`.
- `web/admin`: `RequestsCard` (one approve button with the end), the grant results on both hosts, texts in `i18n/de.ts`. Vitest tests.
- `GLOSSARY.md`: the entry Fitting End.
- No new WinAPI call. No new table or column.
