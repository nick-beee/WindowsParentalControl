# central-policy-server on VM 102 (2026-11-30)

This run checks the console tasks 5.3, 5.4, 6.4, 6.5, 7.2, 7.4 and 13.5 of the change `central-policy-server` on Windows 10. The task list of the change has a result line for each task (`openspec/changes/central-policy-server/tasks.md`).

Result: all seven checks pass. The run found one product bug in the Admin app (#96). It has no effect on the enforcement. The run found no violation of the hard rule: no program of `Kid` closed, except at the sign-out of 13.5. The service closed only Blocked Starts of Edge at the first sign-in of `Kid`.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 102 on pve2, Windows 10 22H2. The VM had files of earlier runs, so it was rolled back to `test-base-net10` first (13:33). |
| PC build | `main` at f2ffee3, installed with `scripts/vm/guest/deploy.ps1` (VmTest build, needed for the test switch of 6.5) |
| Policy Server | The image built from the same commit (`docker build -f deploy/server/Dockerfile`), run in Docker on the Mac with its own volume, port 8443, self-signed certificate. The VM reached the Mac on port 8443 (`Test-NetConnection`), so the server did not move to the VM or to pve2. The PC used the LAN address of the Mac. |
| Server setup | The Setup Token from `docker logs`, the TOTP setup and the sign-in through the API with a Python script (HMAC-SHA1). The Pairing Codes, the policy changes and the Server Commands also went through the admin API of the server. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`), folder rule `C:\Games\` → Games, set before the Pairing. Probe Locks off (Shadow Mode). |
| Test programs | `TestGame.exe` in `C:\Games\TestGame` and a copy of the Windows Notepad in `C:\Games\Notepad`. The Notepad below `C:\Windows` is a protected program and is never suspended, so the copy stands for "Notepad". |
| Console | `nick` and `Kid` signed in on the Proxmox console with temporary passwords (`net user`, kept only in the scratchpad). The rollback restores the passwords. |
| After the run | The container, its volume and the test image were removed (14:20). VM rolled back to `test-base-net10` at 14:21 and started again, because it ran at the start. |

## Results

| Task | Time | Result |
|---|---|---|
| 5.4 Cancel at the fingerprint | 13:40–13:41 | PASS. The TLS fingerprint (`WFBSTRFR …`) and the fingerprint of the Server Signing Key (`ZTX2H75K …`) in the dialogs were equal to the server log. Before "Nein" the server listed the device with `confirmed: false`, and the key existed. After "Nein" the dialog said "Abgebrochen. Der PC bleibt im lokalen Modus. Der Server hat das Gerät entfernt.": `server_link` had 0 rows, `CngKey.Exists` gave False, and the server listed the device as removed. |
| Pairing | 13:41–13:42 | PASS. A new code, both fingerprints confirmed. "Dieser PC ist jetzt mit dem Server … verbunden (Revision 1)." The server showed `confirmed: true`, applied revision 1, at 13:42:51. |
| 7.2 Admin app in Server Mode | 13:42–13:44 | PASS. The card "Policy-Server" showed the values of `server_link`: the address, the Device ID, the last contact, revision 1, "Letzter Fehler: keiner", the pin and the fingerprint. The banner "Dieser PC wird vom Server … verwaltet" was on the settings and on the user page. Read-only: the user limits, the 7-day schedule, the schedule exceptions, the Telegram notices, the warning intervals, the request limit, the messages and the Language Presets. Editable: the bot token, the chat ID, the Control Time Zone ("Save time zone"), the TOTP sign-in buttons and the Bonus buttons. The Admin app has no editor for the data folder in either mode, only a warning text, so Server Mode removes nothing there. |
| 5.3 Key and port 5050 as `Kid` | 13:48–13:49 | PASS. `CngKey.Open` of `ParentalControl-Device` (MachineKey) as `Kid` was refused with 0x80090016 ("Keyset does not exist"). A direct read of the key file gave "Access to the path … is denied". The DACL of the key file is `D:P(A;;FA;;;SY)(A;;FA;;;BA)`. On 5050, `/api/pair`, `/api/server/pair`, `/api/device/pair`, `/api/server/connect` and `DELETE /api/device` gave 404. Each `/api/admin/*` path, also the login, gave 403. The Agent Channel accepts only `status`, `promptAnswer`, `capture`, `sessionEnding` and `requestToken` (`AgentChannelCodec`, `AgentChannelHost`); none of them pairs. |
| 13.5 `lock` 15 s | 13:50:27–13:50:43 | PASS. The countdown dialog with the message of the server was on the screen at 13:50:29, 2 s after the send. The session locked at 13:50:43 (15.1 s). The command state was "done". `TestGame.exe` and the Notepad copy ran on. |
| 6.4 Limit change | 13:51:37–13:51:38 | PASS. Games 120 → 45 on the server. The PC had 45 one second later (revision 2). |
| 13.5 `end_break` | 13:59:01–13:59:52 | PASS. Break rule 10/5 from the server (revision 3). The Break started at 13:59:01 and locked the session until 14:04. `end_break` at 13:59:26 ended it at once ("Break of Kid ended (parent)", state "done"). `Kid` unlocked at 13:59:52 and the session stayed unlocked. Then the Break rule was turned off (revision 4). |
| 6.4 10 minutes offline | 14:00:41–14:10:53 | PASS. `qm set 102 --net0 …,link_down=1` on pve2, then the same line without `link_down`. Games usage set to 42 of 45 before. Offline: the warnings at 2 and 1 minute, then at 14:03:00 the service suspended `TestGame.exe` and the Notepad copy ("Limit"). The message said "Der Computer hat Spiele pausiert, nicht geschlossen." Both processes were alive at 14:10. The guest agent (`qm guest exec`) read the state while the network was down. |
| 13.5 `lock` while offline | 14:00:52–14:03:31 | PASS. The lock went out 11 s after the link went down. The PC never ran it: no log line, no row in `server_commands`. The server showed "expired" at 14:03:31. |
| 13.5 `sign_out` | 14:12:51–14:12:57 | PASS. The PC reconnected at 14:12:41. `sign_out` resumed `TestGame.exe` and the Notepad copy at 14:12:51 ("for the session end: Ok"), then the session ended at 14:12:57. State "done". |
| 6.5 Kill during an apply | 14:13–14:15 | PASS. `PARENTAL_CONTROL_TEST_APPLY_WAIT` set and the flag file made. A Bonus Grant of 30 minutes on the server (revision 5) started the apply; `BEGIN IMMEDIATE` from `VmTool` then gave "database is locked". `taskkill /f` at 14:14:25. With the service stopped: revision 4, bonus 0, no row in `bonus_grants`, Games limit 45. The restart action started the service at 14:14:36; the apply waited again, and the committed state was still revision 4 and bonus 0. After the delete of the flag: revision 5 and bonus 30 (one time, not 60). The switch was removed after the check. |
| 7.4 Removal on the server | 14:15:36–14:18 | PASS. `DELETE /api/admin/devices/{id}`. The PC logged "The server removed this Device (HTTP 410). The PC keeps the applied policy." The `server_link` row stayed, revision 5, Games limit 45. The Admin app showed "Der Server hat diesen PC entfernt. Der PC behält die zuletzt angewendete Richtlinie und bleibt im Server-Modus." `/api/admin/settings` on 5050 still gave 403 and `/admin` the view `managed`. |

## Findings

- **#96 (product bug, Admin app).** In Server Mode, the Admin app shows "Error loading users: An item with the same key has already been added" after an administrator signs in again. `SessionTracker` writes a `users` row for the administrator session. `RefreshUsers` skips the delete of administrator rows in Server Mode, so `ToDictionary` gets the SID two times. The dashboard then lists the administrator under "Standard Users" and under "Administrator Users". The enforcement did not change.
- **Stale poll.** The server answered the open poll of the PC with the offline lock, so the command list showed "zugestellt" for 2 minutes, although the PC never got it. The state then changed to "abgelaufen". This agrees with design D4 and D18, but the parent can read "zugestellt" as "the PC has it".
- **Reconnect time.** After the link came back, the PC needed about 2 minutes for its next contact (back-off after the 10 minutes offline). The design allows up to 5 minutes.
- **Key refusal code.** Windows refuses the key open of `Kid` with `NTE_BAD_KEYSET` (0x80090016), not with an "access denied" code: the key provider cannot read the file and reports the key as not present. The file read itself gives "access denied". The spec ("Windows refuses the access") holds.
- **Resume check.** At 14:06 the service found the suspended Notepad copy "looks resumed" with no CPU growth, and suspended it again. Nobody resumed it in this run. Nothing closed.

## Not run

- 8.2 (needs a Telegram test bot), 11.1, 12.1, 14.x (VM 103 and the LXC on pve2). The orchestrator excluded them from this run.
- The Notepad of Windows itself was not used for 13.5, because a program below `C:\Windows` is protected and is never suspended. The run used a copy below `C:\Games`.
