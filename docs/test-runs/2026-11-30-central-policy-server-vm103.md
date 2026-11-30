# central-policy-server on VM 103 (2026-11-30)

This run checks the last open tasks of the change `central-policy-server`: the first image release (12.1), the Telegram schedule changes (8.2), the integration run on Windows 11 (14.1) and the tests (14.2). The task list of the change has a result line for each task (`openspec/changes/central-policy-server/tasks.md`).

Result: all checks pass. The run found four product bugs (#100, #101, #102, #103). None of them changes the enforcement. The run found no violation of the hard rule: no program of `Kid` closed.

All times are local time (CET, UTC+1). The Mac, the server and the VM had a clock difference of about 1 s.

## Setup

| Item | Value |
|---|---|
| Image | The tag `server-v0.1.0` on `main` (9dd1813) built and pushed `ghcr.io/nick-beee/parental-control-server` with the tags `0.1.0` and `latest` (14:52–14:54). The package is public. |
| Policy Server | A new unprivileged LXC with Docker on pve2, made with the playbook `deploy-app-container.yml` of the infrastructure repository. Compose file with the image `0.1.0`, port 8443, a named volume for `/data`, self-signed certificate. The LXC pulled the image without `docker login`. The PC used direct HTTPS on the LAN. Tailscale was not set up. |
| Server setup | The Setup Token from `docker compose logs`, the TOTP setup and the sign-in through the API with a Python script (HMAC-SHA1). The policy changes, the Pairing Code and the Server Commands also went through the admin API of the server. |
| VM | VM 103 on pve2, Windows 11 (de-DE), rolled back to `w11-base` first. VM 102 was stopped for the run and started again after it. |
| PC build | `main` at 9dd1813, copied with `WINVM=winvm11 scripts/vm-test.sh` and installed with `scripts/vm/guest/deploy.ps1` (VmTest build). |
| Restricted User | `Kid` (`VmTool restrict Kid 300`), folder rule `C:\Games\` → Games, set before the Pairing. Probe Locks off (Shadow Mode). |
| Test programs | `TestGame.exe` in `C:\Games\TestGame` and its copy `Other.exe` in `C:\Games\Other`, started as `Kid` with `kid-run.sh kidstart.ps1`. |
| Telegram | A test bot. The parent sent `/start` to it, and the run read the chat ID with `getUpdates`. The bot token went into the Admin app through the clipboard of the console session. The chat ID was typed. |
| Console | `nick` and `Kid` signed in on the Proxmox console with temporary passwords (`net user`, kept only in the scratchpad). The rollback restores the passwords. |
| After the run | VM 103 rolled back to `w11-base` and stopped (15:54). This also removed the bot token and the passwords. The server runs on. `pcserver reset-admin` deleted the test TOTP secret, so the parent sets up the sign-in again. |

## Results

| Task | Time | Result |
|---|---|---|
| 14.2 Tests | 14:57–15:02 | PASS. `WINVM=winvm11 scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED`. The Domain tests passed 1892 of 1892 on the VM and on the Mac. |
| Pairing | 15:07:28–15:07:44 | PASS. Address and Pairing Code in "Mit Server verbinden". The TLS fingerprint (`Z73LB3QH …`) and the fingerprint of the Server Signing Key (`KMV6XT7Y …`) in the dialogs were equal to the server log. "Dieser PC ist jetzt mit dem Server … verbunden (Revision 1)." The server showed `confirmed: true` and revision 1 applied. The card "Policy-Server" showed the values of the link. |
| Telegram setup | 15:08–15:09 | PASS. Bot token and chat ID saved in the Admin app in Server Mode ("Gespeichert: Telegram-Bot-Token und Chat-ID."). |
| Limit change | 15:10:09 | PASS. Games limit 45 (weekday and weekend) on the server. The PC applied revision 2 within 1 s. |
| Bonus Grant | 15:10:27 | PASS. 30 minutes on the server (revision 3). The PC had one row in `bonus_grants` and bonus 30. The widget of `Kid` showed 5:29 (300 + 30 minutes). |
| 8.2 Approval, server up | 15:14:03–15:14:06 | PASS. `Kid` sent a schedule-change request in the Request Window ("Plan für einen anderen Tag", 01.12., 120 minutes, 08:00–21:00). The parent selected "Setujui (1 Hari Saja)" in Telegram (the Indonesian label at 9dd1813; #99 changed the Telegram texts to German). The PC sent a Device Policy Edit, the server made revision 4, and the PC applied it at 15:14:06.867. The event says "Schedule exception approved for 2026-12-01 … via the Policy Server". The exception was on the server and on the PC. |
| 8.2 Approval, server down | 15:16:40–15:17:55 | PASS. The server container was stopped. Request 2 (02.12.) at 15:17:45. The approval in Telegram at 15:17:55 gave "Schedule change 2 not applied: ServerUnreachable". The bot sent "Der Server ist nicht erreichbar. Die Änderung gilt nicht." The log has no send error. Request 2 stayed PENDING. The exceptions and revision 4 did not change. The container started again at 15:18:40. |
| Break Rule change during a Break | 15:18:55–15:24:08 | PASS. Break Rule 10/5 from the server (revision 5, applied at 15:19:23, 43 s after the server start). The Break started at 15:23:43 until 15:28, and the session locked at 15:23:48. The change to 20/10 (revision 6, applied at 15:24:08) left the Break and its end at 15:28:43 unchanged. |
| `end_break` | 15:24:25 | PASS. Delivered and done within 30 ms ("Break of Kid ended (parent)"). `Kid` signed in at 15:25:06, and the session stayed unlocked. |
| `lock` 15 s | 15:25:35–15:25:49 | PASS. The dialog with the message of the server was on the screen 2 to 4 s after the send. The session locked at 15:25:49.58, 15.1 s after the run on the PC. State "done". |
| Offline 15 minutes | 15:27:00–15:42:02 | PASS. `qm set 103 --net0 …,link_down=1`, then the same line without `link_down`. Games usage was set to 42 before. The usage counted while offline (Games 42 → 57). A `lock` sent at 15:27:15 never ran on the PC (no row in `server_commands`) and showed "expired". The 5-minute Break warning came at 15:41:48, offline. The PC was back on the server 48 s after the link. No suspension came in this window: the Category Limit includes the Bonus Minutes (45 + 30 = 75), and 57 is below it. |
| Offline 5 minutes, limit | 15:43:03–15:48:07 | PASS. Games usage set to 74 of 75, then the link went down. The service suspended `TestGame.exe` at 15:43:39 and `Other.exe` at 15:43:50 ("Limit") and minimized their windows. The Break started at 15:46:49 until 15:56 and locked the session. Both processes were alive after the link came back. The PC was back 53 s after the link. |
| Usage summary | 15:42:46 | PASS. The server had the day of `Kid`: 27 minutes, bonus 30, Games 58 (with the offline time), the App Activity per hour, and both requests with their states. It came 44 s after the link came back. |
| Admin app status | 15:50 | PASS. After a refresh, the card showed the last contact 15:50, revision 6 and "Letzter Fehler: keiner" (see #103 for the line under the button). |
| Unpair | 15:51:26–15:52:33 | PASS. "Vom Server trennen" and "Ja". The Admin app showed "Modus: lokal" and "Getrennt. Der PC ist im lokalen Modus und behält die letzte Richtlinie." `server_link` had 0 rows, `CngKey.Exists` gave False. Games 45, Break Rule 20/10 and the exception stayed. The server showed the device as removed. The local web admin signed in again and changed the Games limit to 50; the service then resumed both games ("time available again"). |
| Hard rule | 15:12–15:53 | PASS. `TestGame.exe` and `Other.exe` ran with the same pids for the whole run. The log has no closed or killed program. |

## Findings

- **#100 (product gap, Server Mode).** The policy carries `max_daily_requests`, `alert_intervals` and `language_preset`. In Server Mode the Admin app shows them read-only, and the server web admin has no field for them. The default request limit (1 per day) blocked the second request of 8.2. The run raised the limit to 3 with a database write on the PC.
- **#101 (product bug, Admin app, from upstream).** `UserDiscovery` finds the group "Administrators" by name. On a German Windows the group is "Administratoren", so the dashboard lists `nick` under "Standard Users". The child's PC can have the same problem.
- **#102 (product bug, Request Window).** After a sent schedule-change request, the form shows the old values and a disabled "Plan wird gesendet ..." button again. A second request needs a new open of the window.
- **#103 (product bug, Admin app).** After a refresh, the line under "Vom Server trennen" still says "Revision 1 ist angewendet", but the status block shows revision 6.
- **#85 (comment).** At 9dd1813 the server API gave Indonesian day names in `GET …/schedule`, and the Telegram schedule-change message was Indonesian. #99 (merged during the run, not tested here) changed both to German and closed #85.
- **Stale poll.** As on VM 102, the server answered the open poll with the offline `lock`, so the command list showed it as delivered until it expired.
- **Resume check.** As on VM 102, the service found a suspended game "looks resumed" with no CPU growth and suspended it again. Nobody resumed it.
- **Card refresh.** The card "Policy-Server" shows the values of the time when the page opened. It shows new values only after a click on its refresh button.

## Not run

- `tailscale serve` in front of the server. No auth key was available, and the LXC is unprivileged (no TUN device). The PC used direct HTTPS on the LAN.
- The full offline hour. The run used 15 minutes and then 5 minutes.
- A permanent schedule change (the button "Permanen" at 9dd1813) in Telegram. The run approved only a one-day exception.
- The child's PC. VM 103 is not the child's PC.
