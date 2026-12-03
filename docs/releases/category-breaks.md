## Release notes: Category Breaks (change `category-breaks`)

This text is the draft for two releases that ship together: the next server image and the next PC release. Copy the parts into the two GitHub releases.

**Kurz auf Deutsch:** Neu sind Pausen pro Kategorie: nach N Minuten Spielzeit einer Kategorie (zum Beispiel Spiele) pausiert der PC nur die Programme dieser Kategorie für M Minuten. Die Programme bleiben offen, Hausaufgaben und andere Programme laufen weiter, und der PC wird nicht gesperrt. Nach dem Update sind die Pausen pro Kategorie aus; Sie schalten sie in der Karte „Pausen“ ein. Aktualisieren Sie zuerst den Server, dann die PCs. Ein PC braucht diese Version, bevor Sie für ihn eine Pause pro Kategorie einschalten können.

### Order of the update

1. Update the server first. Its schema step 3 adds the Category Break Rules, the policy features of each device, and the new command and ticket kinds. Keep a copy of the volume `/data` before the update: an older image cannot read the new schema.
2. Then update the PCs. At its first poll a PC of this version names the feature `category_breaks`. Only then can the parent turn on a Category Break Rule for it in the web admin of the server.
3. Category Breaks are **off** after the update, for each category of each child. Turn them on in the card **Pausen**, section **Pausen pro Kategorie**.

### PC release

- A Category Break Rule per child and App Category (not System): N minutes of play (10 to 240), then M minutes of break (5 to 120). The play time counts only the time of a program of the category in front (the same count as the Category Usage). M minutes without the category, for any reason, set the count to 0.
- At the start of a Category Break the PC suspends the programs of that category (`NtSuspendProcess`) and keeps them open. At the end it resumes them. The session stays unlocked, and the other categories keep working. A program that cannot be suspended locks the session until the end of the Category Break, as for a limit.
- Warnings 5 and 1 minutes before the Category Break. The session limits, the session Break and a Category Limit that ends first come before a Category Break. Bonus Minutes do not end a Category Break.
- The widget and the tray tooltip show "Spiele: Pause bis 15:15".
- The parent ends a Category Break in the web admin, in Telegram (`/break` and the notice at the start, setting `telegram_notify_break`), or from the server.
- In Server Mode the PC refuses a revision that needs a feature it does not know, keeps its last policy, and the Admin app says that this PC needs an update.
- The messages of a Category Break go only to an unlocked session. While a game that cannot be suspended keeps the session locked, the PC sends no more messages for that break, so the child does not get a stack of old messages after the unlock (#136).
- A Resume Lock during a Category Break says that the session stays locked until the end of the break ("bis zum Ende der Pause für Spiele um 14:05 Uhr"), not for the rest of the day, in the message to the child and in the parent alert (#136).
- After a service restart during a Category Break, the end message comes only if the PC suspended a program of the break again after the restart (#136).

### Server image

- The card **Pausen** of each PC has the section **Pausen pro Kategorie**. For a PC without the feature `category_breaks` it says "Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC." and does not let the parent turn a rule on.
- A revision with a Category Break Rule that is on carries the guard key `policy_requires = category_breaks`. A PC before this release refuses such a revision as a whole (fail closed); the device list shows a downgraded PC.
- The notice of a Category Break start names the PC, and its button ends that Category Break (Server Command `end_category_break`).
- The end button of a Category Break reads "Pause für Spiele beenden" (with the category), so it differs from the "Pause beenden" button of the session Break (#136).

### Known limits

- The server shows the rules only, not the live play time of a PC.
- The child texts of a Category Break are fixed texts of the Language Preset (de, en); the parent cannot edit them yet (ADR 0017, decision 5).
- Idle time in front of a game counts as play, as it counts for the Category Usage.
- A message that the PC sent before a lock stays on the screen of the session, and Windows shows it after the unlock, also when the break is over. This can be the start message of a Category Break when a game cannot be suspended.
