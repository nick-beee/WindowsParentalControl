## Release notes: Parent Menu in Telegram (change `telegram-menu`)

This text is the draft for two releases that ship together: the next server image and the next PC release. Copy the parts into the two GitHub releases.

**Kurz auf Deutsch:** Der Telegram-Bot hat jetzt ein Menü. `/menu` (oder `/start`) zeigt Knöpfe: „📊 Status“, „➕ Zeit geben“, „🌙 Schlafenszeit“, „⏸ Pausen heute aus“ und „🔒 PC sperren“, während einer Pause auch „⏹ Pause beenden“. Der Bot ändert dieselbe Nachricht und bietet „⬅️ Zurück“ an. Sperren und „Kein Ende heute“ fragen einmal nach. Die Befehle stehen auch in der Befehlsliste von Telegram (Knopf „Menü“ neben dem Eingabefeld). Ein altes Menü (älter als 1 Stunde) tut nichts und zeigt ein neues Menü.

### Order of the update

1. Update the server first. Its schema step 5 adds the Telegram ticket kind `menu`. Keep a copy of the volume `/data` before the update: an older image cannot read the new schema.
2. Then update the PCs. The PC bot works only in Local Mode; a PC in Server Mode needs no update for the menu of the server bot.

### Both bots

- **Command list.** At the start, and after each new binding, the bot sets its command list for the Parent Chat only (`setMyCommands` with the chat scope) and the menu button of that chat. Commands: `/menu`, `/status`, `/zeit`, `/schlafenszeit`, `/pausen`, `/sperren`, `/break`, `/help` (the PC bot also `/ask` and `/capture`). The old commands (`/heute`, `/break`, `/status`) keep working. If Telegram refuses the list, the bot tries again after 10 minutes and works as before.
- **Parent Menu.** `/menu` and `/start` (when the chat is bound) show the main menu. `/zeit`, `/schlafenszeit`, `/pausen` and `/sperren` open the sub-menu at once.
  - „➕ Zeit geben“: +15, +30 or +60 minutes for today (a Bonus Grant). The child gets no extra message.
  - „🌙 Schlafenszeit“: +30, +60 or „Kein Ende heute“ (with a confirmation).
  - „⏸ Pausen heute aus“: Breaks Off Today on or off. On the server it needs a PC with the feature `breaks_off_today`.
  - „🔒 PC sperren“: asks once, then locks the session with the countdown of 15 seconds (the Lock Deferral). No program closes.
  - „⏹ Pause beenden“: the end buttons of `/break`.
- **Choice.** With more than one PC (server) the menu asks for the PC first; with more than one child it asks for the child.
- **Security.** Only the bound Parent Chat can use the menu. A tap from another chat, a tap on a menu of more than 1 hour, or a second tap on the same step does nothing. The button data has no names and fits the limit of 64 bytes.

### Known limits

- The command list has German descriptions only.
- „Zurück“ always goes to the main menu.
- The end-break screen of the server bot shows the Breaks of the session, not the Category Breaks.
