# server-settings-editor on VM 103 (2026-11-30)

This run checks task 4.4 of the change `server-settings-editor` on Windows 11 (German) in Server Mode. It also checks the fixes of #101, #102 and #103 (PR #106).

Result: all four checks pass. The run found one product bug outside this change (#107, a wrong banner in the Admin app). The run did not start a program for `Kid`, so it did not check the hard rule.

All times are local time (CET, UTC+1). The clock of the VM was about 1 s behind the clock of the Mac.

## Setup

| Item | Value |
|---|---|
| Policy Server | A throwaway server: the image built from `main` at eb0dd78 (`docker build -f deploy/server/Dockerfile`), run in Docker on the Mac with its own volume, port 8443, self-signed certificate. The PC used the LAN address of the Mac. The real Policy Server on the LXC was not used. |
| Server setup | The Setup Token from `docker logs`, the TOTP setup and the sign-in through the API with a Python script (HMAC-SHA1). The Pairing Code and the settings changes also went through the admin API of the server. |
| VM | VM 103 on pve2, Windows 11 (de-DE), rolled back to `w11-base` first. VM 102 was stopped for the run and started again after it. |
| PC build | `main` at eb0dd78, copied with `WINVM=winvm11 scripts/vm-test.sh` and installed with `scripts/vm/guest/deploy.ps1` (VmTest build). |
| Restricted User | `Kid` (`VmTool restrict Kid 300`), set before the Pairing. |
| Telegram | Not set up. The service sent no Telegram alert for the requests. |
| Console | `nick` and `Kid` signed in on the Proxmox console with temporary passwords (`net user`, kept only in the scratchpad). The rollback restores the passwords. |
| After the run | The container, its volume and the test image were removed (16:44). VM 103 rolled back to `w11-base` and stopped. VM 102 started again. |

## Results

| Check | Time | Result |
|---|---|---|
| Tests on VM 103 | 16:29–16:33 | PASS. `WINVM=winvm11 scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED`. The check of #101 found the group "Administratoren" and listed `nick` as an administrator and `Kid` as a standard user. The Domain tests passed 1981 of 1981. |
| 1. Pairing | 16:33–16:34 | PASS. Address and Pairing Code in "Mit Server verbinden". The TLS fingerprint (`LARVN6WL …`) and the fingerprint of the Server Signing Key (`CUXMMWW6 …`) in the dialogs were equal to the server log. "Dieser PC ist jetzt mit dem Server … verbunden (Revision 1)." The server showed `confirmed: true` and revision 1 applied. |
| 2. User list (#101) | 16:31–16:39 | PASS. The dashboard of the Admin app listed `Kid` under "Standard Users" and `nick` under "Administrator Users", with no error. The list was the same in Local Mode, in Server Mode, and after `nick` came back from a user switch. The run also added an Azure AD SID that Windows cannot resolve to "Administratoren", and the list stayed correct. The run did not confirm which path of `LocalUserDiscovery` ran, because `GetMembers()` in Windows PowerShell did not fail on that SID. |
| 3a. Request 1 at limit 1 | 16:37:06 | PASS. `Kid` sent a schedule-change request in the Request Window ("Plan für einen anderen Tag", 01.12., 120 minutes). The window showed "Dein Plan für den 01.12.2026 (120 Minuten) ist bei deinen Eltern." and the pending banner. No button stayed at "Plan wird gesendet". |
| 3b. Refusal at limit 1 | 16:37–16:38 | PASS. No Telegram bot was set up, so the run set request 1 to DECLINED with a database write (`VmTool sql`). The Request Window then said "Du hast heute schon 1 Anfrage gesendet. Mehr geht heute nicht". |
| 3c. Request limit 1 → 3 | 16:39:37 | PASS. The server made revision 2. The PC applied it at once and stored `max_daily_requests` 3. |
| 3d. Server card (#103) | 16:39:40 | PASS. `nick` had the settings view of the Admin app open and did not click refresh. The card showed "Angewendete Revision: 2" 3 s after the save. After the switch of the preset to "de" (revision 5), the card showed revision 5 6 s after the save. |
| 3e. Warning intervals | 16:40:07 | PASS. The save " 10, 5 ,2," made revision 3. The server and the PC stored "10,5,2". |
| 3f. Language Preset en → de | 16:40:13, 16:40:54 | PASS. "en" made revision 4: the PC stored the preset "en", and the unedited Break warning changed to the English text. "de" made revision 5: the preset and the Break warning were German again. |
| 3g. Request 2 at limit 3 | 16:42:57 | PASS. The Request Window said "Du hast heute 1 von 3 Anfragen benutzt". `Kid` sent a second schedule-change request. The PC accepted it (a new PENDING row). |
| 3h. Form after the send (#102) | 16:43 | PASS. The window showed the success text and the pending banner. The schedule form had its default values and an empty reason. Its button said "Plan an meine Eltern senden" and was disabled, because a request was pending. |
| 4. Bad values | 16:43 | PASS. The server answered 400 with a German error to each of: request limit 500 ("Die Zahl der Anfragen pro Tag muss eine ganze Zahl von 0 bis 100 sein."), preset "id" ("Die Sprache der Kindertexte muss \"de\" oder \"en\" sein."), warning intervals "10,0,5", and a body with a new Break text and request limit 500. The settings on the server stayed the same, the server made no new revision (5), and the PC kept revision 5 with its values. |

## Notes

- **Saves through the API.** The settings changes went through `POST /api/admin/devices/{id}/settings`, the route of the settings dialog of the web admin. The browser of the run refused the self-signed certificate, so the run did not use the dialog itself. The Vitest tests of task 3.1 cover the dialog.
- **Request 1 resolved in the database.** Without a Telegram bot, the parent cannot answer request 1. A pending request blocks a new request at each limit, so the run declined request 1 in the database before it raised the limit.
- **#107 (product bug, Admin app).** In Server Mode the dashboard still shows "The web admin is locked. Open Settings and select "Set up sign-in"". The local web admin is off in Server Mode, so the banner gives a wrong instruction. It is not part of this change, and the enforcement did not change.

## Not run

- The settings dialog of the web admin in a browser (see the notes).
- A test program for `Kid`. The run checked no limit and no suspension.
- The child's PC. VM 103 is not the child's PC.
