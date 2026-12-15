## Release notes: Category Modes and Rule Exceptions (change `category-allow-deny`)

Draft. The version number comes with the release.

**Kurz auf Deutsch:** Jede App-Kategorie hat jetzt einen Modus: „Erlaubt“ oder „Gesperrt“. In einer gesperrten Kategorie startet kein Programm. Ein Programm, das schon läuft, wird nur pausiert und bleibt offen. Neu ist die Kategorie „Browser“. Sie enthält die 15 Standard-Browser und ist gesperrt, so wie die Browser es bisher schon waren. Du kannst sie auf „Erlaubt“ stellen und ihr ein Zeitlimit geben, zum Beispiel 30 Minuten pro Tag. Jede App-Regel hat dazu eine Ausnahme: „Wie Kategorie“, „Immer erlauben“ oder „Immer sperren“. So kannst du einen einzelnen Browser erlauben oder ein einzelnes Spiel sperren. Auch Store-Apps kann man jetzt sperren. „System“ und „Unbekannt“ sind immer erlaubt.

**Nach dem Update ändert sich für das Kind nichts.** Gesperrte Programme bleiben gesperrt, erlaubte bleiben erlaubt, und jedes Limit bleibt gleich. Ein Browser, den du schon erlaubt hast, bleibt in „Unbekannt“ und nutzt die Zeit von dort.

### Order of the update

- **Without a Policy Server (Local Mode):** install this release.
- **With a Policy Server:** update the server first, then the PCs. Make a copy of `/data` before the update: the older image does not start with the new database. A server before this change refuses the Pairing of a PC with this version.
- **PCs before this version keep working.** The server sends them each policy in the old form, and they enforce the same blocks and limits.
- **The server can refuse a change (409).** An older PC cannot enforce an allowed browser, a blocked Store app, or a Category Break Rule for Browser. While such a PC is paired, the server does not store this change. The message names the PC: "Diese Einstellung kennen diese PCs noch nicht: … Aktualisiere zuerst Parental Control auf diesen PCs." Update the PC, or remove it from the device list.

### New

- **Category Mode.** The page "Kategorien & Apps" has the column "Modus". Blocked categories close a program only at its start. A running program is suspended and continues when the parent allows the category again.
- **Category Browser.** It has the 15 default browser rules, the mode "Gesperrt" and no limit. It can have a Category Limit and a Category Break Rule as each other category.
- **Rule Exception.** The column "Ausnahme" replaces the block switch. The badge "gesperrt" shows the effect of the rule and its category.
- **Block for Store apps.** A Package Rule can have "Immer sperren", and a blocked category blocks its Store apps too.

### Changed

- The migration runs one time at the first start. A default browser rule that the parent did not change moves to Browser. Each other rule keeps its category, its limit and its block.
- An open web admin page of the old version gets "Bitte lade die Seite neu." when it saves a rule.

### Back to the version before

Install the previous version on the PC. It blocks the same programs as before the rollback. It does not know the category Browser, so it counts an allowed browser in "Unbekannt". Update again later: the modes and the exceptions are still there.

### Known problems

- An older PC that was downgraded while the browsers are allowed keeps its last policy and takes no new one. The device list shows a warning.
- After a rollback and a new update, a rule that the parent unblocked in the older version is "Wie Kategorie". If its category is blocked, set "Immer erlauben".
