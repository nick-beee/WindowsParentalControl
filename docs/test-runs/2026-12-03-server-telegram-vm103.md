# server-telegram on VM 103 (2026-12-03)

This run checks the manual tasks of the change `server-telegram` with a test bot on a throwaway Policy Server. The tasks are 8.5, 9.4 to 9.7, 10.2 to 10.4 and 11.3 to 11.5 of `openspec/changes/server-telegram/tasks.md`. The run also checks the tasks 8.11 and 8.12 of `category-breaks` and the Telegram part of its task 8.8.

Result:

- All 11 tasks of `server-telegram` pass. Some pass with gaps; the section of each task names the gap.
- `category-breaks` 8.11 and 8.12 pass. The Telegram part of 8.8 passes. The web admin part of 8.8 is not part of this run.
- The run found one text defect (#144). See "Findings".

The run found no violation of the hard rule. The service closed or killed no program of `Kid`. A Category Break suspended `TestGame.exe` and resumed it with the same process ID. A session Break and a `security_lock` locked the session, and the programs stayed open. The operator ended programs two times with a sign-out (8.5 and 10.4). Windows ends the programs of a session at a sign-out.

All times are local time (CET, UTC+1). The server database and the server log use UTC. The clock of VM 103 was about 2 seconds behind the server.

## Deviations from the task list

- **VM 103 instead of VM 102 for 11.5 and 8.8.** The task text of 11.5 and of `category-breaks` 8.8 names VM 102. Only one test VM can run at a time, and this run used VM 103 for all other tasks. VM 103 showed the same 409 as the task expects.
- **The token went into the PC with `VmTool`.** In 11.3 and 11.5 the run wrote the bot token with `VmTool setting telegram_bot_token` through a pipe. This tool writes the same key as the button **Save All Settings** of the Admin app. The run did not type the token, so no screenshot shows it.
- **A throwaway server, not the server of the user.** LXC 221 also runs the real Policy Server of the user. The run did not change that container, its volume or its bot.
- **The decision by the orchestrator.** The run moved 8.8 and 11.5 to VM 103. This was decided by the orchestrator under the user's delegation, 2026-12-03.

## Setup

| Item | Value |
|---|---|
| VM | VM 103, Windows 11 Pro 26300 (`w11-base`). VM 102 was stopped. The run rolled back VM 103 at 10:16 (all tasks except 8.12) and at 12:52 (8.12). |
| Build | `main` at c9d51bb, copied with `tar` to `C:\dev\…` and installed with `scripts/vm/guest/deploy.ps1 -Source …` (VmTest). For 8.12 the older build e2e1df7. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`, Allowance Time 300 minutes, 00:00–23:59). |
| Rules | Folder rule `C:\Games\` → Games. `TestGame.exe` in `C:\Games\TestGame`. The rule cache took the new rule only after a service restart at 10:36. |
| Server | Container `pcs-test` in LXC 221, port 8444, volume `pcs-test-data`, image built in the LXC from `main` at c9d51bb. The real container `parental-control-server` on port 8443 stayed as it was. |
| Telegram | A test bot of the user. Before the Pairing the PC had the bot in Local Mode (token, chat ID, the notices of sign-in, Break and administrator sign-in on, 10 requests a day). The parent tapped the buttons in the test chat and sent the texts of the chat to the operator. |
| Console | `Kid` and the administrator account signed in on the Proxmox console with temporary passwords. The rollback restored the passwords. |
| Network | A link down of the network adapter in Proxmox (`qm set 103 --net0 …,link_down=1`) for the offline checks. |
| After the run | VM 103 rolled back to `w11-base` and stopped at 13:06. The container `pcs-test`, its volume and its image are removed. The real container still runs with the same ID, image, start time (2026-11-30 14:18:40 UTC) and 0 restarts. |

## Results

| Task | Time | Result |
|---|---|---|
| `category-breaks` 8.8, Telegram part (Local Mode) | 10:39–10:46 | PASS. See "8.8 (Telegram part)". |
| 11.3 Move the bot to the server | 10:50–10:54 | PASS. See "11.3". |
| 8.5 Sign-in notice, no Telegram traffic from the PC | 10:55–11:12 | PASS. See "8.5". |
| 9.4 "+30" from the chat | 10:57–11:58 | PASS with a gap: nobody saw the bonus message. See "9.4". |
| 9.5 Schedule change for one day | 12:00–12:01 | PASS with a gap: the run did not see the enforcement on 04.12. See "9.5". |
| 9.6 Decline in the Language Preset "en" | 12:03–12:14 | PASS. See "9.6". |
| 10.2 "Nicht ich — PC sperren" | 12:05–12:09 | PASS. See "10.2". |
| 10.4 Lock command to an offline PC | 12:11–12:18 | PASS. See "10.4". |
| 9.7 Approval for an offline PC | 12:15–12:30 | PASS in the third try. See "9.7". |
| `category-breaks` 8.11 Server bot ends a Category Break | 12:31–12:39 | PASS. See "8.11". |
| 10.3 Old and current Break button | 12:31–12:40 | PASS. See "10.3". |
| 11.4 Unpair after the move | 12:42–12:46 | PASS. See "11.4". |
| 11.5 Telegram 409 | 12:47–12:51 | PASS. See "11.5". |
| `category-breaks` 8.12 Older PC build with this server | 12:52–13:06 | PASS. See "8.12". |

### 8.8 (Telegram part)

The PC was in Local Mode with the test bot. The Games Category Break Rule was on, 10/30. The session Break Rule was off.

1. Break 1 started at 10:39:16. The run ended it at 10:39:38 with the end route of the local web admin, so that its notice was old.
2. Break 2 started at 10:42:16. `TestGame.exe` (pid 10932) was suspended at 10:42:27.
3. The parent tapped the button of the notice of break 1. PC log 10:46:09.118: the end by the parent gave `OtherBreak`. The bot answered "ℹ️ Diese Pause ist schon vorbei."
4. The parent tapped the button of the notice of break 2. PC log 10:46:10.201: the Category Break ended (`Ended`). 10:46:10.214: `TestGame.exe` (pid 10932) resumed. The bot answered "✅ Die Pause für Spiele von Kid ist beendet. Die Programme laufen weiter."

The game resumed 13 ms after the end. The task expects 60 seconds or less. The task 8.8 stays open: its web admin part needs VM 102.

### 11.3

1. The administrator account signed in on the console. The Admin app paired the PC at 10:50:15–10:50:38 with a Pairing Code. The TLS fingerprint and the fingerprint of the Server Signing Key were equal to the web admin. The PC applied revision 1. The server listed the device with `policyFeatures` `[category_breaks]`.
2. The Telegram section of the Admin app was read-only and offered **Move bot to server** (first image).
3. 10:51:12 **Move bot to server**. The Admin app said "The server took the bot token. Confirm it in the web admin of the server ("Übernehmen"), then bind the Parent Chat there. This PC has no local bot token now." The local token had the length 0 (second image).
4. The card **Telegram-Bot** of the server web admin showed "Ein PC bietet seinen Bot an" with the PC name, the bot and the time limit (third image). 10:52:22 **Übernehmen**. The card then showed the bot and "Es ist noch kein Chat verbunden."
5. 10:52:46 **Chat verbinden** showed `/start <Code>` and **In Telegram öffnen**.
6. 10:54:32 the parent sent the command. The bot answered "Dieser Chat ist jetzt mit dem Parental-Control-Server verbunden."
7. 10:54:43 `/status` answered "🖥 WIN11-VM / 🟢 Online / Richtlinie: angewendet 1, neueste 1 / • Kid: 16 Min. von 5 Std. 0 Min. / Offene Anfragen: 0".

![The Telegram section in Server Mode](img/2026-12-03-server-telegram-vm103-move-button.png)

![The Admin app after the move](img/2026-12-03-server-telegram-vm103-after-move.png)

![The offer in the server web admin](img/2026-12-03-server-telegram-vm103-server-offer.png)

### 8.5

1. 10:55:38 `Kid` signed out. This ended `TestGame.exe`, as each sign-out in Windows does. The parent got the sign-out notice at 10:55:46.
2. 10:56:22.93 `Kid` signed in on the console. The server got the alert at 10:56:28.68 and sent it at 10:56:30.71.
3. The parent saw it at 10:56:31: "🖥 WIN11-VM / 👤 Anmeldung / Benutzer: Kid / Computer: WIN11-VM / Zeit: 10:56:22 / Bildschirmzeit übrig: 4 Std. 44 Min. / Computerzeit: 00:00 – 23:59 Uhr". That is 9 seconds after the sign-in.
4. `netstat -n` on VM 103 every 5 seconds from 10:57 to 11:12: 180 samples, 0 connections to the Telegram networks 149.154.x.x and 91.108.x.x. The DNS cache had no Telegram name. The service log had no Telegram line except "Telegram bot worker started".

### 9.4

1. 10:57:58 `Kid` asked for 30 minutes in the Request Window. The card came at 10:58:01: "🖥 WIN11-VM / 🎮 Anfrage: mehr Bildschirmzeit / Benutzer: Kid / Gewünscht: 30 Minuten / …".
2. The parent tapped **✅ +30 Min. erlauben** at 11:57:09.
3. PC log 11:57:07.584 "Policy Revision 2 applied (1 new Bonus Grants …)". 11:57:07.609 the Request Decision (`approved_minutes`) applied to request 1.
4. The usage row showed 30 bonus minutes. At 11:58 the widget showed 4:13:12 with 76 minutes used: 300 + 30 − 76 = 254 minutes. `TestGame.exe` (pid 9208) still ran.

Gaps:

- Nobody saw the bonus message. The message box closes after 20 seconds, and the operator looked at 11:58. Task 9.7 shows the same message after the same kind of approval: see "9.7".
- The parent did not report the text of the card after the tap. The server and PC logs show the decision.

### 9.5

1. 12:00:15 `Kid` asked for a schedule change for 04.12.2026: 120 minutes, 08:00–21:00.
2. The parent tapped **✅ Nur für diesen Tag erlauben** at 12:01:20. The card then read "✅ Erlaubt nur für den 04.12.2026 (beantwortet um 12:01:20)".
3. PC log 12:01:19.231 revision 3 applied. 12:01:19.237 the decision `approved_exception` applied to request 2. The local table `schedule_exceptions` had the row for 2026-12-04.
4. `Kid` saw the message box "Parental Control — Neuer Zeitplan: Deine Eltern haben für den 04.12.2026 einen besonderen Zeitplan erlaubt: 120 Minuten, von 08:00 bis 21:00 Uhr." (first image).
5. The schedule dialog of the server web admin listed "Kommende Ausnahmen: 2026-12-04, 120 Min., 08:00 – 21:00" (second image).

Gap: the date is the next day, so the run did not see the PC enforce the exception. The PC has the row that the limit check reads.

![The message for the child](img/2026-12-03-server-telegram-vm103-exception-message.png)

![The exception in the server web admin](img/2026-12-03-server-telegram-vm103-server-exception.png)

### 9.6

1. 12:03:22 the server settings set the Language Preset to "en" (revision 4). The widget and the Request Window changed to English.
2. 12:09:27 the parent declined request 3 with **📚 Erst Hausaufgaben**. PC log 12:09:25.434: the decision `declined` applied to request 3. The local row had the reason "Finish your homework first.". The request page showed "You used 3 of 10 requests today (Last status: Declined)". The administrator account was on the console at that time, so nobody saw the message for `Kid`.
3. The run repeated the check with request 4. The parent declined it at 12:14:23.
4. Screenshot at 12:14:27: the message box "Your request was declined: "Finish your homework first."", the widget message "Request Declined", and on the page "Decline Note from Your Parent".

![The English decline](img/2026-12-03-server-telegram-vm103-decline-en.png)

### 10.2

1. 12:05:31 the administrator account signed in on the console. Notepad ran in its session. The server sent the alert at 12:05:35.
2. The parent tapped **🔒 Nicht ich — PC sperren** at 12:09:35. The server made the command `security_lock`, and the PC confirmed it within 0.1 seconds.
3. PC log 12:09:31.255: the security lock from the Policy Server for session 4 and the console session.
4. The console showed the lock screen at 12:09:34, without a countdown. Event `SECURITY_ALERT`: "Workstation locked by Policy Server: unauthorized admin login alert on session 4".
5. Notepad (pid 6088) still ran after the lock. The card read "🔒 Der PC ist gesperrt (um 12:09:35)."

### 10.4

1. 12:11:39 the administrator account signed in again. The alert went out at 12:11:40.
2. 12:15:39 link down.
3. The parent tapped **🔒 Nicht ich — PC sperren** at 12:15:47. The command expired at 12:17:47. The card then read "Der PC war nicht erreichbar. Es ist nichts passiert."
4. 12:18:14 link up. The PC got no new command and wrote no new `SECURITY_ALERT`. The session did not lock.

### 9.7

The card shows the offline line only if the server had no contact with the PC for 2 minutes (`GraceAnswers.OnlineWindow`).

- Try 1: the parent tapped at 12:15:41, 9 seconds after the last contact. Try 2: the parent tapped at 12:22:05, 58 seconds after the link down. In both tries the server still counted the PC as online, so the card had no offline line. This is the timing of the test, not a fault. After the link up both bonuses applied, and try 1 showed the bonus message at 12:19:01.
- Try 3:
  1. 12:24:00 request 7. 12:24:02 link down.
  2. 12:26:40 the server showed the last contact as 160 seconds old. Then the parent tapped.
  3. The tap came at 12:27:38. The card read "✅ Erlaubt: +30 Min. (beantwortet um 12:27:38) / Der PC ist gerade offline. Die Änderung gilt, sobald er sich meldet."
  4. While offline, the PC added no bonus: the used minutes went from 94 to 99, and the bonus stayed at 90.
  5. 12:28:44 link up. PC log 12:30:19.027: revision 7 (1 Bonus Grant) and the decision applied. The bonus went to 120.
  6. Screenshot at 12:30:28: "Extra Time Approved! Good news! Your parent approved +30 minutes of screen time for today." The widget showed 5:18:52.

The apply came 95 seconds after the link up, because of the retry delay of the sync. See "Findings".

![The bonus message after the offline approval](img/2026-12-03-server-telegram-vm103-bonus-after-offline.png)

### 8.11

1. 12:31:12 the server web admin set the Games rule to N 12, M 30. The PC applied it at 12:31:18 (image below).
2. 12:34:18 the Category Break started, until 13:04. 12:34:29 `TestGame.exe` (pid 9208) was suspended.
3. The server bot sent "🖥 WIN11-VM / ⏸️ Pause gestartet / Pause für Spiele von Kid bis 13:04 Uhr." with **▶️ Pause beenden**.
4. The parent tapped the button. The server made `end_category_break`, and the PC confirmed it.
5. PC log 12:39:50.161: the Category Break ended (`Ended`). 12:39:50.169: `TestGame.exe` (pid 9208) resumed. The bot answered "✅ Die Pause für Spiele von Kid ist beendet. Die Programme laufen weiter."

![Breaks in the server web admin](img/2026-12-03-server-telegram-vm103-server-breaks.png)

### 10.3

1. 12:31:15 the server web admin set the session Break Rule of `Kid` to 10/30.
2. Break 1 started at 12:35:18. **Pause beenden** in the server web admin ended it at 12:35:56, after the question "Die Pause von Kid jetzt beenden? Der PC bleibt gesperrt, bis Kid ihn entsperrt.". `Kid` unlocked at 12:36:26.
3. Break 2 started at 12:38:23, until 13:08.
4. The parent tapped **▶️ Pause von Kid beenden** of the notice of break 1. The server sent `end_break` with the start of break 1, and the PC answered `no_break`. PC log 12:39:55.946: `OtherBreak`. The bot answered "ℹ️ Diese Pause ist schon vorbei." Break 2 continued.
5. The parent tapped the button of the notice of break 2. PC log 12:39:59.758: the Break ended (`Ended`). The bot answered "✅ Die Pause von Kid ist beendet. Das Kind kann den Computer jetzt entsperren."
6. `Kid` unlocked at 12:40:44, and the session stayed unlocked. `TestGame.exe` still ran.

### 11.4

1. **Disconnect from server** in the Admin app showed the warning "After the unpair this PC uses its local Telegram bot again. Do not use the bot token of the server, or both get Telegram error 409." (first image).
2. 12:42:50 **Ja**. The Admin app showed "Disconnected. The PC is in Local Mode and keeps the last policy." (second image). The table `server_link` had no row. The local token was empty, and the chat ID stayed. The server showed the device as removed.
3. `netstat -n` for 4 minutes (48 samples): 0 connections to Telegram. The service log had no Telegram line.

![The unpair warning](img/2026-12-03-server-telegram-vm103-unpair-warning.png)

![The Admin app after the unpair](img/2026-12-03-server-telegram-vm103-after-unpair.png)

### 11.5

The PC was in Local Mode after 11.4. Before the check, the server bot had the chat (bound at 09:54:31 UTC), 9 revisions, 45 audit rows and 0 binding codes.

1. 12:47:28 the run wrote the token of the server bot into the PC.
2. The server recorded the error `conflict` at 12:47:37.90, 9 seconds later. The next try was 1 minute later. A second `conflict` at 12:48:42.99 set the next try 2 minutes later.
3. The card **Telegram-Bot** at 12:47:58 showed "Letzter Fehler: Ein anderes Programm fragt diesen Bot ab (Telegram 409). Ein PC im Local Mode oder ein zweiter Server nutzt vermutlich denselben Token. (03.12.2026, 12:47)". The run took no screenshot, because the card shows the name of the chat.
4. At 12:50:02 the chat was still bound with the same time. The server still had 9 revisions and 0 binding codes. The audit log had one new row: the web admin sign-in of the operator at 12:47:55.
5. 12:50:15 the run cleared the token on the PC. At 12:51:33 the server bot polled again without an error.

The run did not compare the Telegram update offset of the server before and after the check.

### 8.12

The earlier run (`2026-12-02-category-breaks-vm103.md`) did not check how the old PC shows the error. This run did all steps again with the same build.

1. Build e2e1df7, installed at 12:52–12:54 on the rolled-back VM.
2. The server settings apply to all PCs (#137). The run copied the 20 settings of the server to the PC before the Pairing, for example the Language Preset "en" and `telegram_notify_break`.
3. 12:56:42 Pairing with a small test program that calls `ServerPairing`, the same steps as the Admin app: "paired, revision 1". The server showed `policyFeatures` `[]`.
4. 12:57:24 `PUT …/category-breaks/2/Games` with on, 10/5: 409 "Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC." The table `category_break_rules` had no row for this PC.
5. 12:57:37 a normal change, the category limit Video 90/120. PC log 12:57:36.339 "Policy Revision 2 applied". `VmTool limits`: "Video: 90/120".
6. 12:58:43 `Kid` signed in. `TestGame.exe` (pid 9496) and Notepad ran from 12:59.
7. The run stopped the container, added the row (user 2, Games, on, 10/5) to `category_break_rules` and started the container again.
8. 13:04:36 one more change, the category limit Social 60/90. Revision 3 has `policy_requires`.
9. PC log 13:04:35.184 "Server sync failure SettingNotAllowed: The settings key 'policy_requires' is not in the allowlist. … The PC keeps the applied policy."
10. `server_link` of the PC: applied revision 2, `last_error` "SettingNotAllowed: The settings key 'policy_requires' is not in the allowlist.". The error was still there at 13:06:06. The Admin app shows this column as "Last error" (`ServerLinkStatus`). The run did not open the Admin app.
11. `VmTool limits` still showed "Social: 120/180". The server showed applied revision 2 and newest revision 3, and the warning "Dieser PC kennt seine Kategorie-Pausen nicht. …".
12. At 13:06:06 `TestGame.exe` and Notepad still ran. The service log has no close or kill line.

## Findings

- **#144: the administrator alert has "!." and another dash.** The alert text ends with "tippe sofort auf Nicht ich – PC sperren!." with an en dash. The button of the server is "🔒 Nicht ich — PC sperren" with an em dash.
- **The Request Window shows an old state.** After an answer, the window still showed "wartet" until it opened again. It also refuses a second request while one is open. This is similar to #102.
- **The sync after a link up took up to 95 seconds (9.7).** The retry delay of the sync grows while the server is not reachable. So the approval applied 95 seconds after the link up.
- **The unpair log has a race and a double sentence (11.4).** At 12:42:48.878 the sync got HTTP 410 before the unpair ended. The warning ends with "The PC keeps the applied policy." two times.
- **The Admin app showed "The server does not know category breaks" for a moment after the Pairing (11.3).** The line went away after a refresh.
- **The dashboard of the Admin app does not count the bonus.** It showed "3h 13min remaining" while the widget showed 5:12.
- **Windows 11 resumed a suspended game (8.8).** At 10:45:16 and 10:45:27 the log has "No Child Resume … NoGrowth; suspended again". The service did not count it as a Child Resume. This is the same Windows behaviour as in the run of 2026-12-02.
- **Known: an error at the first service start.** "Could not write the Control Time Zone … The data folder step of the service has not finished."

## Not run

- `category-breaks` 8.8, web admin part (VM 102).
- The step **Testnachricht senden** of `docs/server.md`.
- The enforcement of the schedule exception on 04.12.2026 (9.5).

## Verify of `server-telegram`

`/opsx:verify` on 2026-12-03, after this run:

| Dimension | Status |
|---|---|
| Completeness | 52 of 52 tasks. 33 ADDED or MODIFIED requirements, 2 REMOVED requirements. |
| Correctness | 33 of 33 requirements have code and tests: the server tests (`Telegram*Tests`, `PollAndCommandTests`), `ServerTelegramChecks` on Windows and the xUnit tests of `RequestDecisionCheck`. This run covers the manual scenarios. 2 removals confirmed: `/api/device/edits` answers 404 (`EndToEndTests`, `DeviceDataTests`), and the PC sends no Device Policy Edit. |
| Coherence | The design decisions D1 to D14 are followed. The tests on `main` at c9d51bb passed: CI, and `scripts/vm-test.sh` on VM 103 ("ALL ASSERTIONS PASSED", 2331 xUnit tests). |

- Warning: #144. The text of the administrator alert names "Nicht ich – PC sperren!" with an en dash. The spec and the button of the server have "Nicht ich — PC sperren".
- Suggestion: the comment of `ChangeScope.Device` in `src/ParentalControl.Server/Policy/PolicyService.cs:16` still names the Device Policy Edit.

No critical issues. The change can be archived. The archive waits for the archive of `remove-indonesian-texts` (see "Workflow follow-up" in `tasks.md`). Its task 3.5 needs the child's PC after the next release.
