## Release notes: Bedtime Extension and Breaks Off Today (change `bedtime-extension`)

This text is the draft for two releases that ship together: the next server image and the next PC release. Copy the parts into the two GitHub releases.

**Kurz auf Deutsch:** Neu sind drei Befehle für heute. „Schlafenszeit heute“ verschiebt nur das heutige Ende des Zeitfensters (+30 Min., +60 Min. oder „Kein Ende heute“ bis 23:59). „Pausen heute aus“ schaltet die Pausen und die Pausen pro Kategorie nur für heute aus; eine laufende Pause endet sofort, und morgen gelten die Pausen wieder. Wenn die erlaubte Zeit einer Anfrage nicht mehr vor das heutige Ende passt, bietet die Antwort zusätzlich „+30 Min. und bis 20:15 Uhr“ an: ein Tipp gibt die Minuten und verschiebt das Ende. Die Befehle gibt es in der Weboberfläche (Übersicht und „Zeiten“) und in Telegram mit `/heute`. Aktualisieren Sie zuerst den Server, dann die PCs.

### Order of the update

1. Update the server first. Its schema step 4 adds the column `policy_users.breaks_off_date` and the Telegram ticket kind `today`. Keep a copy of the volume `/data` before the update: an older image cannot read the new schema.
2. Then update the PCs. At its first poll a PC of this version names the feature `breaks_off_today`. Only then can the parent turn the breaks off for today for it from the server. A Bedtime Extension works for each PC, also an older one: it is a normal schedule exception.

### PC release

- **Schlafenszeit heute (Bedtime Extension).** The block "Heute" on each child tile of the overview and the card "Nur für heute" on the page "Zeiten" show today's end and the buttons "+30 Min.", "+60 Min." and "Kein Ende heute". A button acts at once; it is not part of the save bar. It writes the schedule exception of today and changes only its end.
- **Pausen heute aus (Breaks Off Today).** The button "Pausen heute aus" / "Pausen wieder an" turns the Break Rule and the Category Break Rules off for today only. A running Break ends at once (the session stays locked until the child unlocks it); a running Category Break ends and its programs resume. No program closes. The day survives a service restart and ends at the day change of the Control Time Zone. The cards "Pausen" mark the rules with "Heute aus".
- **Approval with a later end.** A pending request for minutes of today shows "+N Min. und bis HH:MM Uhr" when the time does not fit before today's end. The time includes the Breaks of the Break Plan and is rounded up to 5 minutes. The plain approval stays.
- **Telegram in Local Mode.** The new command `/heute` shows each child with the same buttons. A Grace Request card near the end gets the row "⏰ +30 Min. und bis 20:15 Uhr" and the line "⏰ Heute ist um 20:00 Uhr Schluss. Damit die Zeit reicht, braucht es bis 20:15 Uhr."
- **Child messages** (German, and English for the preset "en"): "Heute darfst du länger: bis 20:30 Uhr.", "Deine Eltern haben die Pausen für heute ausgeschaltet. Morgen gelten sie wieder." and "Die Pausen gelten heute wieder." An approval with a later end gives one message with the minutes and the end.
- In Server Mode the PC reads the day off from the field `breaksOffDate` of the Policy Revision and names the feature `breaks_off_today` in its poll.

### Server image

- The routes `GET /api/admin/devices/{id}/today`, `POST …/today/{userId}/bedtime` and `POST …/today/{userId}/breaks` (the same shapes as on the PC). Each command makes a new Policy Revision. "Pausen heute aus" needs a PC with the feature `breaks_off_today` (409 and a German hint else); "Pausen wieder an" always works.
- The web admin of the server shows the block "Heute" on each child tile and the card "Nur für heute" on the page "Zeiten". For a PC without the feature it hides "Pausen heute aus" and says that the PC needs an update.
- The Telegram bot of the server: `/heute` (with the PC choice for more than one PC) and the extra choice on the Grace Request card. A tap on the extra choice gives the Bonus Grant, the schedule exception and the Request Decision in one revision.
- The break routes have the field `offToday`.

### Known limits

- No earlier end and no undo in one tap. The parent can delete or edit the exception of today on the page "Zeiten".
- No Schedule Window over midnight: the latest end is 23:59. The last minute (23:59) is outside the window, so "Kein Ende heute" locks the session at 23:59.
- If "Pausen heute aus" ends a running Break, the session stays locked. The message for the child comes in the first minute after the unlock (Windows shows no message in a locked session).
- The Fitting End on the server uses the last usage that the PC sent (every few minutes), so it can be a few minutes off. The parent sees the time on the button.
- The web admin of the server has no request list; in Server Mode the parent answers Grace Requests in Telegram.
- `todayPlan` of the break routes is the plan of the whole day (daily minutes plus today's Bonus Minutes). The used minutes are not subtracted. The case of 2026-12-08 (180 = 120 + 60 Bonus Minutes) is correct.
