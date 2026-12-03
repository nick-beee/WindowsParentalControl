## Release notes: the Telegram bot on the Policy Server (change `server-telegram`)

This text is the draft for two releases that ship together: the server image `server-v0.2.0` and the next PC release. Copy the parts into the two GitHub releases.

**Kurz auf Deutsch:** Mit einem Server gibt es nur noch einen Telegram-Bot für alle PCs. Er läuft auf dem Server, und ein PC im Server-Modus spricht nicht mehr selbst mit Telegram. Aktualisieren Sie zuerst den Server, dann die PCs. Tragen Sie den Bot in der Web-Verwaltung des Servers ein (Karte „Telegram-Bot“) oder wählen Sie in „Parental Control Admin“ auf einem PC „Move bot to server“, und verbinden Sie dann Ihren Chat mit „Chat verbinden“. `/capture` und `/ask` gibt es für einen PC im Server-Modus noch nicht. Ein PC ohne Server (Local Mode) behält seinen Bot wie bisher.

### Order of the update

1. Update the server first (image `server-v0.2.0`). Its schema step 2 adds the tables of the bot. Keep a copy of the volume `/data` before the update: the image `0.1.0` cannot read the new schema.
2. Then update the PCs. At its first start in Server Mode a PC stops its own bot and sends its waiting notices to the server.
3. Set up the bot on the server: paste a token in the card **Telegram-Bot**, or select **Move bot to server** in the Admin app of a PC and then **Übernehmen** in the web admin. Then bind your chat with **Chat verbinden** (`/start <Code>`, 10 minutes, private chat only).

### Server image `server-v0.2.0`

- One Telegram bot for all paired PCs, with long polling (no webhook; the server needs no public address). The token is write-only: no page, log line or audit entry shows it.
- One Parent Chat, bound with a one-time code. Only this chat can use the bot.
- The notices and the requests of the PCs, with the name of the PC in each message. Approvals become Bonus Grants or schedule changes in the policy; each answer goes to the PC as a signed Request Decision, also when the PC is offline for up to 7 days.
- `/status` and `/break` from the data of the server, with a choice of the PC; the Break button ends only its Break; "Nicht ich — PC sperren" locks the PC at once.
- The route of the Device Policy Edits is gone (`/api/device/edits` answers 404).

### PC release

- In Server Mode the PC sends nothing to Telegram. It sends its notices and the requests of the child to the server, applies the answers of the parent one time, and shows the child the message in its Language Preset.
- The request page of the child in Server Mode needs a connection to the server in the last 2 minutes; without it the page shows the text for a missing internet connection.
- The Telegram fields of the Admin app are read-only in Server Mode. **Move bot to server** gives the local bot to the server. The unpair warns about a shared token.
- The administrator sign-in alert has one lock button in both modes: **🔒 Nicht ich — PC sperren**. The PC bot in Local Mode had "🔒 Nicht ich – PC sperren!". The text of the alert now names the button as it reads, without "!." (#144). The button of an older alert still works.

### Known limits and regressions

- **`/capture` and `/ask` are not available for a PC in Server Mode.** The bot answers that they come with a later version (change `server-live-actions`). In Local Mode they work as before.
- **Telegram error 409.** A PC that is older than the server, or a PC in Local Mode with the token of the server, polls the same bot. Then Telegram refuses both, and the card **Telegram-Bot** shows "Ein anderes Programm fragt diesen Bot ab (Telegram 409)". Update the PC, give it another token, or move its bot to the server.
- A Bonus Grant from the server web admin still shows no message to the child; an approval in Telegram shows it.
- The manual checks on the test VMs (tasks 8.5, 9.4 to 9.7, 10.2 to 10.4 and 11.3 to 11.5 of the change) are not done yet. Do not tag the releases before they pass.
